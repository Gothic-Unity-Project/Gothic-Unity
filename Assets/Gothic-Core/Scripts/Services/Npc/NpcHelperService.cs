using System;
using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Adapters.Properties;
using Gothic.Core.Adapters.Properties.Vobs;
using Gothic.Core.Creator;
using Gothic.Core.Domain.Vm;
using Gothic.Core.Const;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Vobs;
using Gothic.Core.Extensions;
using JetBrains.Annotations;
using Reflex.Attributes;
using UnityEngine;
using UnityEngine.Rendering;
using ZenKit.Daedalus;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Services.Npc
{
    public class NpcHelperService
    {
        /// <summary>
        /// Ranges are in meter.
        /// FIXME - We should use PERC_ASSESSTALK range to leverage the VR grab hover and remote grab distance!
        /// </summary>
        public readonly Dictionary<VmGothicEnums.PerceptionType, int> PerceptionRanges = new ();
        
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly MultiTypeCacheService _multiTypeCacheService;
        [Inject] private readonly VmCacheService _vmCacheService;
        [Inject] private readonly WayNetService _wayNetService;
        [Inject] private readonly VobService _vobService;
        [Inject] private readonly ContextGameVersionService _contextGameVersionService;
        [Inject] private readonly AnimationService _animationService;

        private const float _fpLookupDistance = 7f; // meter
        private static readonly int _raycastLayersToUse = 1 << Constants.DefaultLayer;
        // A sight line looks through at most this many see-through polygons of one collider, a step past each.
        private const int _maxSeeThroughSteps = 8;
        private const float _seeThroughStep = 0.01f;
        // The engine forgets the mob an NPC ran into once it moved away (10 cm); ours also stops its walk over a few
        // frames before the scripts' AI_UseMob starts.
        private const float _detectedMobKeepDistance = 0.5f;

        // Sight lines (CanSeeNpc): their hits, per collider the materials drawn on its mesh (null: none to look
        // through) and per material whether sight passes it. Both caches hold one world's objects.
        private readonly RaycastHit[] _sightHits = new RaycastHit[16];
        private readonly Dictionary<Collider, Material[]> _sightMaterials = new();
        private readonly Dictionary<Material, bool> _seeThroughMaterials = new();

        public NpcHelperService()
        {
            GlobalEventDispatcher.LoadingSceneLoaded.AddListener(OnLoadingSceneLoaded);
            // An item of the old VM must not survive a load.
            GlobalEventDispatcher.UnloadGameStart.AddListener(() => HeroReadiedMeleeWeapon = null);
        }

        private void OnLoadingSceneLoaded()
        {
            _sightMaterials.Clear();
            _seeThroughMaterials.Clear();
        }

        public void Init()
        {
            // Perceptions
            var percInitSymbol = _gameStateService.GothicVm.GetSymbolByName("InitPerceptions");
            if (percInitSymbol == null)
            {
                Logger.LogError("InitPerceptions symbol not found.", LogCat.Npc);
            }
            else
            {
                _gameStateService.GothicVm.Call(percInitSymbol.Index);
            }
        }

        public void ExtPErcSetRange(int perceptionId, int rangeInCm)
        {
            PerceptionRanges[(VmGothicEnums.PerceptionType)perceptionId] = rangeInCm / 100;
        }

        public bool ExtIsMobAvailable(NpcInstance npcInstance, string vobName)
        {
            var npc = GetNpc(npcInstance);
            var container = _vobService.GetFreeInteractableWithin10M(npc.transform.position, vobName);
            if (container == null)
                return false;

            // Without a spot, AI_UseMob gave up at once and routine loops (e.g. ZS_Repair_Hut_Loop) asked again
            // every frame.
            return _vobService.IsMobUsableFrom(container, npc.transform.position);
        }

        /// <summary>
        /// The engine's detectedMob - the one reader for the Npc_*DetectedMob* externals, AI_UseMob and
        /// Wld_GetMobState. The state is NpcProperties.DetectedMob for everyone: the hero's is the mob he grabbed or
        /// tried to pick last (HeroPerceptionService.OnHeroUsesMob), kept until he uses another one. An NPC's is the
        /// mob it uses, else the one it ran into (a closed door, PERC_MOVEMOB) while it still stands there.
        /// </summary>
        [CanBeNull]
        public VobContainer GetDetectedMob([CanBeNull] NpcContainer npc)
        {
            if (npc?.Props == null)
                return null;
            if (IsHero(npc))
                return npc.Props.DetectedMob;
            if (npc.IsUsingMob())
                return npc.PrefabProps.CurrentInteractable;

            var mob = npc.Props.DetectedMob;
            if (mob == null || npc.Go == null)
                return null;

            var moved = npc.Go.transform.position - npc.Props.DetectedMobPosition;
            return moved.sqrMagnitude <= _detectedMobKeepDistance * _detectedMobKeepDistance ? mob : null;
        }

        /// <summary>
        /// GetDetectedMob if it has this scheme (DOOR), else null.
        /// </summary>
        [CanBeNull]
        public VobContainer GetDetectedMob([CanBeNull] NpcContainer npc, string scheme)
        {
            var mob = GetDetectedMob(npc);
            return mob != null && mob.Vob.GetVisualScheme().EqualsIgnoreCase(scheme) ? mob : null;
        }

        /// <summary>
        /// The mob's state as Wld_GetMobState reads it (set while an NPC uses the mob): the NPC's mob, the one it ran
        /// into (B_MoveMob asks for its door), else the nearest of the scheme (engine availableMob).
        /// </summary>
        public int ExtWldGetMobState(NpcInstance npcInstance, string scheme)
        {
            var npcGo = GetNpc(npcInstance);

            var npcContainer = npcInstance.GetUserData();
            var prefabProps = npcContainer.PrefabProps;

            var mob = prefabProps.CurrentInteractable ??
                      GetDetectedMob(npcContainer, scheme) ??
                      _vobService.GetFreeInteractableWithin10M(npcGo.transform.position, scheme);

            if (mob?.Props is not InteractiveProperties)
                return -1;

            return Math.Max(0, mob.MobState);
        }

        /// <summary>
        /// The melee weapon the VR hero holds in a hand right now, or the one his body drew in a cutscene - his
        /// "readied" weapon for Npc_GetReadiedWeapon (e.g. orcs tolerate a hero holding the Ulu-Mulu,
        /// C_OtherIsToleratedEnemy). Written by SetHeroReadiedMeleeWeapon only, forgotten when a game is unloaded.
        /// </summary>
        public ItemInstance HeroReadiedMeleeWeapon { get; private set; }

        /// <summary>
        /// The one writer of HeroReadiedMeleeWeapon: VRWeaponService.UpdateHeroWeaponState, which owns the VR hero's
        /// weapon state (hands and a script's draw) and sets his fight mode next to it.
        /// </summary>
        public void SetHeroReadiedMeleeWeapon(ItemInstance item)
        {
            HeroReadiedMeleeWeapon = item;
        }

        /// <summary>
        /// The equipped melee weapon as the scripts see it (Npc_GetEquippedMeleeWeapon / Npc_HasEquippedMeleeWeapon).
        /// For the VR hero: the one in his hand, else the one he equipped (favorites ring, inventory, scripts) - KM's
        /// dialogs, weapon buffs and amulets ask it, G2 only in dialogs (Alrik, the bandit at the pass). Guards react
        /// to a drawn weapon (fight mode), not to this. Fight code asks GetFightEquippedMeleeWeapon (null for him).
        /// </summary>
        public ItemInstance GetScriptEquippedMeleeWeapon(NpcInstance npc)
        {
            if (!IsHero(npc))
                return GetFightEquippedMeleeWeapon(npc);

            return HeroReadiedMeleeWeapon ?? GetProperties(npc)?.EquippedItems.GetEquippedMeleeWeapon();
        }

        /// <summary>
        /// The equipped ranged weapon as the scripts see it (Npc_GetEquippedRangedWeapon /
        /// Npc_HasEquippedRangedWeapon) - for the VR hero the bow or crossbow he equipped.
        /// </summary>
        public ItemInstance GetScriptEquippedRangedWeapon(NpcInstance npc)
        {
            return IsHero(npc)
                ? GetProperties(npc)?.EquippedItems.GetEquippedRangedWeapon()
                : GetFightEquippedRangedWeapon(npc);
        }

        private bool IsHero(NpcInstance npc)
        {
            return npc != null && npc.Index == _gameStateService.GothicVm.GlobalHero?.Index;
        }

        /// <summary>
        /// The melee weapon an NPC fights with when he has one drawn (hit damage and effects, block sounds, the
        /// weapon dropped when knocked out). Null for the VR hero on purpose: he fights with what his VR hands hold
        /// (the hit carries its weapon), not with his equipped one - an equipped sword in the backpack must not hit,
        /// block or fall out of his hand. Scripts ask GetScriptEquippedMeleeWeapon.
        /// </summary>
        public ItemInstance GetFightEquippedMeleeWeapon(NpcInstance npc)
        {
            if (IsHero(npc))
                return null;

            return GetProperties(npc)?.EquippedItems.GetEquippedMeleeWeapon();
        }

        /// <summary>
        /// The bow or crossbow an NPC shoots with (arrows, ammo, the ranged fallback). Null for the VR hero, like
        /// GetFightEquippedMeleeWeapon: his VR bow shoots itself. Scripts ask GetScriptEquippedRangedWeapon.
        /// </summary>
        public ItemInstance GetFightEquippedRangedWeapon(NpcInstance npc)
        {
            if (IsHero(npc))
                return null;

            return GetProperties(npc)?.EquippedItems.GetEquippedRangedWeapon();
        }

        public bool HasFightEquippedRangedWeapon(NpcInstance npc)
        {
            return GetFightEquippedRangedWeapon(npc) != null;
        }

        public bool ExtIsNpcOnFp(NpcInstance npc, string vobNamePart)
        {
            var freePoint = GetProperties(npc).CurrentFreePoint;

            if (freePoint == null)
            {
                return false;
            }

            return freePoint.Name.ContainsIgnoreCase(vobNamePart);
        }

        /// <summary>
        /// Returns true and sets VM.other, if NPC was found.
        ///
        /// Hint:
        /// As WldDetectNpc and WldDetectNpc seem to be the same logic except one parameter, we implement both in this
        /// function.
        /// </summary>
        public bool ExtWldDetectNpcEx(NpcInstance npcInstance, int specificNpcIndex, int aiState, int guild,
            bool detectPlayer)
        {
            var npcPos = npcInstance.GetUserData().Go.transform.position;

            var sensesRangeMeters = npcInstance.SensesRange / 100f;
            var sensesRangeSqr = sensesRangeMeters * sensesRangeMeters;

            // NpcService.CacheHero() calls Vm.InitInstance(heroInstance) BEFORE assigning Vm.GlobalHero.
            // A (mod) script calling this during that window finds no hero yet.
            var globalHeroIndex = _gameStateService.GothicVm.GlobalHero?.Index;

            var foundNpc = _multiTypeCacheService.NpcCache
                .Where(i => i.Props != null) // ignore empty (safe check)
                .Where(i => i.Go != null) // ignore empty (safe check)
                .Where(i => i.Instance.Index != npcInstance.Index) // ignore self
                // Engine (OpenGothic wld_detectnpcex): never the dead - a berzerk guard picked a corpse every frame.
                .Where(i => !i.Props.IsDead)
                .Where(i => detectPlayer ||
                            globalHeroIndex == null ||
                            i.Instance.Index != globalHeroIndex) // if we don't detect player, then skip it
                .Where(i => specificNpcIndex < 0 ||
                            specificNpcIndex == i.Instance.Index) // Specific NPC is found right now?
                .Where(i => aiState < 0 || aiState == i.Vob.CurrentStateIndex)
                .Where(i => guild < 0 || i.Instance.Guild == guild) // check guild
                // detect only within senses range
                .Where(i => (i.Go.transform.position - npcPos).sqrMagnitude <= sensesRangeSqr)
                .OrderBy(i => (i.Go.transform.position - npcPos).sqrMagnitude) // get nearest
                .FirstOrDefault();

            // Diagnostics (berzerk picks a victim without the player): rare call, logged.
            if (!detectPlayer)
                Logger.Log($"[Wld_DetectNpcEx] {npcInstance.GetName(NpcNameSlot.Slot0)} (no player, state {aiState}, " +
                           $"guild {guild}, range {sensesRangeMeters:F0} m): " +
                           $"{foundNpc?.Instance.GetName(NpcNameSlot.Slot0) ?? "nobody"}", LogCat.Ai);

            // without this Dialog box stops and breaks the entire NPC logic
            if (foundNpc == null)
            {
                return false;
            }

            // We need to set it, as there are calls where we immediately need _other_. e.g.:
            // if (Wld_DetectNpc(self, ...) && (Npc_GetDistToNpc(self, other)<HAI_DIST_SMALLTALK)
            if (foundNpc.Instance != null)
            {
                _gameStateService.GothicVm.GlobalOther = foundNpc.Instance;
            }

            return foundNpc.Instance != null;
        }

        public int ExtNpcGetDistToWp(NpcInstance npc, string waypointName)
        {
            var npcGo = GetNpc(npc);

            if (npcGo == null)
            {
                // Once each: mods ask every frame (Dolina Zombie's main loop).
                Logger.LogWarningOnce($"DistToWp.Npc.{waypointName}", "ExtNpcGetDistToWp: npcGo is null for " +
                    $"npc={npc?.GetName(NpcNameSlot.Slot0)} waypoint={waypointName}", LogCat.Npc);
                return int.MaxValue;
            }

            var waypoint = _wayNetService.GetWayNetPoint(waypointName);

            if (waypoint == null)
            {
                Logger.LogWarningOnce($"DistToWp.Point.{waypointName}", "ExtNpcGetDistToWp: waypoint " +
                    $"'{waypointName}' not found for npc={npc?.GetName(NpcNameSlot.Slot0)}", LogCat.Npc);
                return int.MaxValue;
            }

            // *100 as Gothic metrics are in cm, not m.
            return (int)(Vector3.Distance(npcGo.transform.position, waypoint.Position) * 100);
        }

        /// <summary>
        /// The world item behind 'item' (e.g. for AI_GotoItem/Npc_GetDistToItem after Wld_DetectItem): its own
        /// container, or the one this NPC detected last if it is that item.
        /// </summary>
        public VobContainer GetWorldItemContainer(NpcInstance npc, ItemInstance item)
        {
            if (item == null)
                return null;
            if (item.UserData is VobContainer own && own.Go != null)
                return own;
            var detected = npc?.GetUserData()?.Props?.DetectedItem;
            if (detected?.Go == null)
                return null;

            return detected.GetItemInstance()?.Index == item.Index ? detected : null;
        }

        public bool ExtWldDetectItem(NpcInstance npc, int flags)
        {
            var npcGo = npc.GetUserData()?.Go;
            if (npcGo == null) return false;

            var npcPos = npcGo.transform.position;

            ItemInstance nearestData = null;
            VobContainer nearestContainer = null;
            var nearestDist = float.MaxValue;

            // Not by a kinematic rigidbody: in VR every item lying still is kinematic.
            foreach (var container in _multiTypeCacheService.VobCache)
            {
                if (container.Vob is not IItem vobItem) continue;
                // Skip items whose GO was destroyed (player already picked them up via loot menu) or that are hidden
                // (inside a closed VR chest or backpack).
                if (container.Go == null || !container.Go.activeInHierarchy) continue;

                // The player's item - NPCs must not detect (and later AI_TakeItem) it out of his hand or holster.
                if (container.IsOwnedByPlayer) continue;

                // Use actual GO position (physics may have moved it)
                var dist = Vector3.Distance(container.Go.transform.position, npcPos);
                if (dist > AiConst.DetectItemRadiusMeters || dist >= nearestDist) continue;

                if (string.IsNullOrEmpty(vobItem.Instance) && string.IsNullOrEmpty(vobItem.Name)) continue;
                var itemData = container.GetItemInstance();
                if (itemData == null) continue;
                if (flags != 0 && (itemData.MainFlag & flags) == 0) continue;

                nearestDist = dist;
                nearestData = itemData;
                nearestContainer = container;
            }

            if (nearestData == null)
            {
                Logger.LogEditor($"[Wld_DetectItem] {npc.GetName(NpcNameSlot.Slot0)}: no item with flags={flags} " +
                    $"nearby", LogCat.Npc);
                return false;
            }

            _gameStateService.GothicVm.GlobalItem = nearestData;
            npc.GetUserData().Props.DetectedItem = nearestContainer;
            Logger.LogEditor($"[Wld_DetectItem] {npc.GetName(NpcNameSlot.Slot0)} found '{nearestData.Name}' " +
                $"flags={flags} dist={nearestDist:F1}m", LogCat.Npc);
            return true;
        }

        public int ExtNpcGetTalentSkill(NpcInstance npc, int skillId)
        {
            // Same storage as Npc_SetTalentSkill.
            // FIXME - skill levels should also drive the fight overlays (like OpenGothic does).
            return GetTalentInRange(npc, skillId)?.Skill ?? 0;
        }

        public int ExtNpcGetTalentValue(NpcInstance npc, int skillId)
        {
            return GetTalentInRange(npc, skillId)?.Value ?? 0;
        }

        /// <summary>
        /// Like the engine, the fight talents' skill levels come with their overlays (HUMANS_1HST1.MDS, ...).
        /// </summary>
        public void ExtNpcSetTalentSkill(NpcInstance npc, VmGothicEnums.Talent talent, int skillValue)
        {
            var userData = npc.GetUserData();
            if (userData == null)
            {
                Logger.LogWarning($"[NpcHelperService] ExtNpcSetTalentSkill: NPC {npc.Index} has no user data.", LogCat.Npc);
                return;
            }

            var vob = userData.Vob;
            var existing = vob.GetTalent((int)talent);
            vob.SetTalent((int)talent, new Talent
            {
                Type  = (int)talent,
                Skill = skillValue,
                Value = existing?.Value ?? 0
            });
            _animationService.UpdateTalentOverlay(userData, talent, skillValue);
        }

        public void ExtNpcSetTalentValue(NpcInstance npc, VmGothicEnums.Talent talent, int level)
        {
            var userData = npc.GetUserData();
            if (userData == null)
            {
                Logger.LogWarning($"[NpcHelperService] ExtNpcSetTalentValue: NPC {npc.Index} has no user data.", LogCat.Npc);
                return;
            }

            var vob = userData.Vob;
            var existing = vob.GetTalent((int)talent);
            vob.SetTalent((int)talent, new Talent
            {
                Type  = (int)talent,
                Skill = existing?.Skill ?? 0,
                Value = level
            });
        }

        // A talent the vob doesn't have (yet) is 0 - ZenKit errors out of range.
        private ITalent GetTalentInRange(NpcInstance npc, int skillId)
        {
            var vob = GetContainer(npc)?.Vob;
            return vob != null && skillId >= 0 && skillId < vob.TalentCount ? vob.GetTalent(skillId) : null;
        }

        /// <summary>
        /// Percentage shown in the status menu. G2 keeps the weapon talents' percentages in C_NPC.hitchance[]
        /// (B_AddFightSkill), G1 in the talent value (Npc_SetTalentValue).
        /// </summary>
        public int GetTalentPercent(NpcContainer npc, int talentIndex)
        {
            if (_contextGameVersionService.IsGothic2() && talentIndex <= (int)NpcTalent.Crossbow)
                return npc.Instance.GetHitChance((NpcTalent)talentIndex);

            return npc.Vob.GetTalent(talentIndex).Value;
        }

        /// <summary>
        /// Whether the scripts have a helper that adds fight skill (G2's B_AddFightSkill: hit chance and skill tier).
        /// G1 has none: its B_GiveSkill sets a weapon talent's skill tier and value apart.
        /// </summary>
        public bool HasFightSkillHelper()
        {
            return _gameStateService.GothicVm.GetSymbolByName(DaedalusConst.BAddFightSkill) != null;
        }

        /// <summary>
        /// Sets the percentage GetTalentPercent shows. For the weapon talents a script helper that adds fight skill
        /// (G2's B_AddFightSkill: hitchance and the skill level that goes with it) gets the difference, so the scripts'
        /// rule applies - mods included. Without one (G1) the talent value is the percentage.
        /// </summary>
        public void SetTalentPercent(NpcContainer npc, VmGothicEnums.Talent talent, int percent)
        {
            var difference = percent - GetTalentPercent(npc, (int)talent);
            if (difference == 0)
                return;

            var name = npc.Instance.GetName(NpcNameSlot.Slot0);
            var vm = _gameStateService.GothicVm;
            var addFightSkill = talent <= VmGothicEnums.Talent.Crossbow
                ? vm.GetSymbolByName(DaedalusConst.BAddFightSkill)
                : null;
            if (addFightSkill == null)
            {
                ExtNpcSetTalentValue(npc.Instance, talent, percent);
                Logger.Log($"[NpcHelperService] {name}: talent {talent} {percent}% (talent value)", LogCat.Npc);
                return;
            }

            // The NPC is a parameter, but the helper and what it calls (Npc_SetTalentSkill, PrintScreen) may read self.
            try
            {
                using var _ = new VmGlobalsScope(vm, npc.Instance, vm.GlobalOther, vm.GlobalVictim);
                vm.Call(addFightSkill.Index, npc.Instance, (int)talent, difference);
                Logger.Log($"[NpcHelperService] {name}: talent {talent} {percent}% ({DaedalusConst.BAddFightSkill})",
                    LogCat.Npc);
            }
            catch (Exception e)
            {
                // A mod's helper that fails must not break the dev panel slider calling this.
                Logger.LogError($"[NpcHelperService] {DaedalusConst.BAddFightSkill} failed for {name}, talent " +
                                $"{talent} {difference:+#;-#}: {e}", LogCat.Npc);
            }
        }

        public VmGothicEnums.Attitude GetPersonAttitude(NpcContainer self, NpcContainer other)
        {
            // A summon and its master are always friendly to each other — in BOTH directions and above
            // every other rule: the summon's ZS_MM_Summoned sets Npc_SetAttitude(HOSTILE) (it fights
            // everyone on its master's behalf), and the guild attitude table only covers human guilds,
            // so monster-vs-monster falls back to hostile — a SkeletonMage (GIL_DEMON) would otherwise
            // pick its own fresh GIL_SKELETON summons (spawned 2-5m away, closer than any real enemy)
            // as targets, and the summons would then fight back. Vanilla gets this peace from
            // engine-internal target filtering we don't replicate; SummonedBy is our equivalent, and every
            // targeting path (GetNextTarget, UpdateEnemyNpc) already respects Friendly.
            if (self.SummonedBy != null && other.Instance != null && self.SummonedBy.Index == other.Instance.Index)
                return VmGothicEnums.Attitude.Friendly;
            if (other.SummonedBy != null && self.Instance != null && other.SummonedBy.Index == self.Instance.Index)
                return VmGothicEnums.Attitude.Friendly;

            const int attNull = (int)VmGothicEnums.Attitude.Null;

            // Like the engine (OpenGothic personAttitude), an NPC's own
            // attitude (Npc_SetAttitude/Npc_SetTempAttitude) is its attitude towards the hero - between two NPCs only
            // the guild table counts. Baal Parvez (friendly to the hero as a guide) was friendly to every lurker and
            // scavenger too and never attacked them.
            if (!IsHero(self) && !IsHero(other))
                return GetGuildAttitude(self.Vob.Guild, other.Vob.Guild);

            var npc = IsHero(self) ? other : self;
            if (npc.Vob.AttitudeTemp != attNull)
                return (VmGothicEnums.Attitude)npc.Vob.AttitudeTemp;
            return GetPermanentAttitude(self, other);
        }

        /// <summary>
        /// Npc_GetPermAttitude: the permanent attitude only, never the temporary one (ZS_Attack_End's hostile check).
        /// Like the engine it is the NPC's attitude towards the hero; none set (Null, most G1 NPCs) or between two
        /// NPCs: the guild table.
        /// </summary>
        public VmGothicEnums.Attitude GetPermanentAttitude(NpcContainer self, NpcContainer other)
        {
            if (!IsHero(self) && !IsHero(other))
                return GetGuildAttitude(self.Vob.Guild, other.Vob.Guild);

            var npc = IsHero(self) ? other : self;
            return npc.Vob.Attitude != (int)VmGothicEnums.Attitude.Null
                ? (VmGothicEnums.Attitude)npc.Vob.Attitude
                : GetGuildAttitude(self.Vob.Guild, other.Vob.Guild);
        }

        private VmGothicEnums.Attitude GetGuildAttitude(int selfGuild, int otherGuild)
        {
            return (VmGothicEnums.Attitude)_gameStateService.GuildAttitudes[
                selfGuild * _gameStateService.GuildCount + otherGuild];
        }

        private static bool IsHero(NpcContainer npc)
        {
            return npc.PrefabProps != null && npc.PrefabProps.IsHero();
        }

        [CanBeNull]
        private GameObject GetNpc([CanBeNull] NpcInstance npc)
        {
            // Scripts pass NPCs that aren't spawned (yet), e.g. Xardas' dialog asks for Lester's distance to a WP.
            return npc?.GetUserData()?.Go;
        }

        private NpcContainer GetContainer(NpcInstance npc)
        {
            return npc.GetUserData();
        }

        private NpcProperties GetProperties([CanBeNull] NpcInstance npc)
        {
            return npc?.GetUserData().Props;
        }

        /// <summary>
        /// Senses check based on C_NPC.senses: hearing and smelling only need the range check,
        /// seeing additionally needs a free line of sight (and FOV unless freeLOS is set).
        /// </summary>
        public bool CanSenseNpc(NpcInstance self, NpcInstance other, bool freeLOS,
            float maxRangeMeters = float.MaxValue)
        {
            // An NPC that isn't in the world (culled, not spawned yet) senses nothing and can't be sensed.
            var selfGo = self?.GetUserData()?.Go;
            var otherGo = other?.GetUserData()?.Go;
            if (selfGo == null || otherGo == null)
                return false;

            // daedalus values are in cm, we need them in m
            var senseRangeMeters = Mathf.Min(self.SensesRange / 100f, maxRangeMeters);
            var range = Vector3.Distance(otherGo.transform.position, selfGo.transform.position);

            if (range > senseRangeMeters)
            {
                return false;
            }

            var senses = (VmGothicEnums.NpcSenses)self.Senses;

            // Defensive: an NPC without configured senses keeps the previous distance-only behavior.
            if (senses == 0)
            {
                return true;
            }

            // Sight in front within the full range (or freeLOS). Hearing all around within the full range, like the
            // engine - unless the other one sneaks (BS_SNEAK), so sneaking past works. Smell only close by. Neither
            // hearing nor smell needs a line of sight.
            // Guides/followers keep the engine's senses (smell all around the senses
            // range) - ZS_GuidePC sets SENSE_SMELL with HAI_DIST_ASSESS_MONSTER so B_AssessEnemy spots monsters on the
            // way ("another one of these beasts"); with the quiet senses Baal Parvez only reacted once bitten.
            if (!(IsInEscortState(self)))
                return CanSenseNpcQuietly(self, other, senses, freeLOS, range, senseRangeMeters);

            if ((senses & (VmGothicEnums.NpcSenses.Hear | VmGothicEnums.NpcSenses.Smell)) != 0)
            {
                // Hearing/smell don't require facing the source (ignore FOV), but sound and scent
                // still don't travel through solid geometry — reuse the sight raycast for that.
                return CanSeeNpc(self, other, true);
            }

            return CanSeeNpc(self, other, freeLOS);
        }

        /// <summary>
        /// Guide/follow states (G1 ZS_GuidePC/ZS_FollowPC, G2 ZS_Guide_Player/ZS_Follow_Player).
        /// </summary>
        public static bool IsInEscortState(NpcInstance npc)
        {
            var state = npc?.GetUserData()?.Vob?.CurrentStateName;
            if (state == null)
                return false;

            foreach (var prefix in DaedalusConst.EscortStatePrefixes)
            {
                if (state.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The hero's company: guides and followers (escort states - the NPC leads the hero or follows him), party
        /// members (AIV_PARTYMEMBER: Mordrag leading the hero) and his summons (AIV_MM_PARTYMEMBER, monsters only like
        /// the scripts' C_NpcIsMonster check: on a G1 human the same aivar is AIV_MOVINGMOB, set while he opens a
        /// door). An AIV_* constant the scripts don't have counts as unset.
        /// </summary>
        public bool IsHeroCompanion(NpcInstance npc)
        {
            if (npc == null)
                return false;
            if (IsInEscortState(npc))
                return true;
            if (IsAiVarSet(npc, DaedalusConst.AivPartyMember))
                return true;
            return _gameStateService.IsMonsterGuild(npc.Guild) && IsAiVarSet(npc, DaedalusConst.AivMmPartyMember);
        }

        /// <summary>
        /// On the hero's side: the hero himself, his summon (SummonedBy, also one the scripts didn't mark) or his
        /// companion (IsHeroCompanion).
        /// </summary>
        public bool IsOnHeroSide(NpcContainer npc)
        {
            var hero = _gameStateService.GothicVm?.GlobalHero;
            if (npc?.Instance == null || hero == null)
                return false;
            if (npc.Instance.Index == hero.Index || (npc.SummonedBy != null && npc.SummonedBy.Index == hero.Index))
                return true;
            return IsHeroCompanion(npc.Instance);
        }

        private bool IsAiVarSet(NpcInstance npc, string aivarName)
        {
            var symbol = _gameStateService.GothicVm.GetSymbolByName(aivarName);
            return symbol != null && npc.GetAiVar(symbol.GetInt(0)) != 0;
        }

        private bool CanSenseNpcQuietly(NpcInstance self, NpcInstance other, VmGothicEnums.NpcSenses senses,
            bool freeLOS, float range, float senseRangeMeters)
        {
            // Not in the world (no container): sensed by nobody. CanSeeNpc would say the same, just later.
            var otherContainer = other.GetUserData();
            if (otherContainer == null)
                return false;

            // Cheap checks first: range and sneak state decide whether sound or scent reach him at all.
            var isAround = (senses & VmGothicEnums.NpcSenses.Smell) != 0 && range <= AiConst.SmellRangeMeters;
            if (!isAround && (senses & VmGothicEnums.NpcSenses.Hear) != 0 && range <= senseRangeMeters)
                isAround = otherContainer.Props.BodyState != VmGothicEnums.BodyState.BsSneak;

            // Sound and scent need no line of sight, like OpenGothic's noise ("no need to be in same room") and smell:
            // with a raycast, Jorn (The Chronicles Of Myrtana) crouching at the ruined house never noticed the hero
            // standing outside its wall, and the quest stopped.
            if (isAround)
                return true;

            return (senses & VmGothicEnums.NpcSenses.See) != 0 && CanSeeNpc(self, other, freeLOS);
        }

        /// <summary>
        /// freeLOS - Free Line Of Sight == ignoreFOV
        /// fov = 50 - OpenGothic assumes 100 fov for NPCs
        /// fov = 30 - We reuse this for Focus angle during AI_Attack()
        /// </summary>
        public bool CanSeeNpc(NpcInstance self, NpcInstance other, bool freeLOS, float fov = 50f)
        {
            var selfContainer = self.GetUserData();
            var otherContainer = other.GetUserData();

            if (selfContainer == null || otherContainer == null)
            {
                return false;
            }

            // Hint: For forward direction check, we can't use HeadMesh as e.g., Molerat's head is rotated to have red
            // axis (right) as forward. OpenGothic is therefore using Body rotation, too.
            var selfRoot = selfContainer.Go.transform;
            var otherRoot = otherContainer.Go.transform;
            var selfHead = selfContainer.PrefabProps.Head ?? selfRoot;
            var otherHead = otherContainer.PrefabProps.Head ?? otherRoot;

            var selfGroundPosition = selfRoot.position;
            var otherGroundPosition = otherRoot.position;
            // Unity places positions of objects at the bottom. We need to lift them up towards the head
            // The VR hero's head is the camera: in room scale it isn't above the rig's origin.
            var selfRealHeadPosition = selfContainer.PrefabProps?.IsHero() == true
                ? selfHead.position
                : new Vector3(selfRoot.position.x, selfHead.position.y, selfRoot.position.z);
            var otherRealHeadPosition = otherContainer.PrefabProps?.IsHero() == true
                ? otherHead.position
                : new Vector3(otherRoot.position.x, otherHead.position.y, otherRoot.position.z);

            var distanceToNpc = Vector3.Distance(selfRealHeadPosition, otherRealHeadPosition);
            var inSightRange = distanceToNpc <= self.SensesRange / 100f; // SensesRange is in cm.

            var hasLineOfSightCollisions = inSightRange &&
                IsSightBlocked(selfRealHeadPosition, otherRealHeadPosition, selfRoot, otherRoot);

            // Calculate horizontal direction only (ignore Y axis for FOV check), basically a Gobbo is only using x+z
            // for FOV and hero standing in front of it will work correctly.
            var directionToTarget = new Vector3(
                otherGroundPosition.x - selfGroundPosition.x,
                0f,
                otherGroundPosition.z - selfGroundPosition.z
            ).normalized;
            var selfForwardHorizontal = GetViewForward(selfContainer, selfRoot);
            var angleToTarget = Vector3.Angle(selfForwardHorizontal, directionToTarget);
            var inFov = angleToTarget <= fov;

            return inSightRange && !hasLineOfSightCollisions && (freeLOS || inFov);
        }

        /// <summary>
        /// The horizontal direction an NPC looks. UseMob aligns the root with the mob slot, but a sit-down can turn the
        /// body against it: a bench's turns it around, a chair's doesn't (Lokvar in The Chronicles of Myrtana, a
        /// Gothic 2 mod, saw the hero behind him and talked with his back to him). Seated, the body decides, like the
        /// engine (OpenGothic: BIP01's direction). (BsSit is already set while walking to the mob.)
        /// </summary>
        private static Vector3 GetViewForward(NpcContainer self, Transform selfRoot)
        {
            var isSeated = self.Props.BodyState == VmGothicEnums.BodyState.BsSit && self.IsUsingMob();
            var animationSystem = self.PrefabProps?.AnimationSystem;
            if (isSeated && animationSystem != null)
                return animationSystem.BodyForward;

            var forward = selfRoot.forward;
            return new Vector3(forward.x, 0f, forward.z).normalized;
        }

        /// <summary>
        /// Nothing solid between from and to - Gothic's sight rule (see IsSightBlocked): leaves, bushes and grates let
        /// sight through, the colliders under selfRoot and otherRoot don't count. No allocations.
        /// </summary>
        public bool HasFreeSight(Vector3 from, Vector3 to, Transform selfRoot, Transform otherRoot)
        {
            return !IsSightBlocked(from, to, selfRoot, otherRoot);
        }

        /// <summary>
        /// Something solid is between the eyes and the target. Like the engine's sight rays (ZenGin
        /// zTRACERAY_POLY_IGNORE_TRANSP), alpha tested polygons - leaves, bushes, grates - let sight through. The two
        /// NPCs' own bodies don't count.
        /// </summary>
        private bool IsSightBlocked(Vector3 from, Vector3 to, Transform selfRoot, Transform otherRoot)
        {
            var direction = to - from;
            var distance = direction.magnitude;
            if (distance < 0.001f)
                return false;

            direction /= distance;
            var count = Physics.RaycastNonAlloc(from, direction, _sightHits, distance, _raycastLayersToUse,
                QueryTriggerInteraction.Ignore);

            // The hits come in no order: with a full buffer, a wall may be among the ones left out.
            if (count == _sightHits.Length)
                return true;

            for (var i = 0; i < count; i++)
            {
                var hit = _sightHits[i];
                var hitTransform = hit.collider.transform;
                if (hitTransform.IsChildOf(selfRoot) || hitTransform.IsChildOf(otherRoot))
                    continue;

                if (IsSolidAlong(hit, direction, distance))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// The collider blocks the line: where the line meets it, or behind see-through polygons further in, it's
        /// solid.
        /// </summary>
        private bool IsSolidAlong(RaycastHit hit, Vector3 direction, float lineLength)
        {
            var collider = hit.collider;
            var travelled = hit.distance;
            for (var step = 0; step < _maxSeeThroughSteps; step++)
            {
                if (!IsSeeThrough(collider, hit.triangleIndex))
                    return true;

                travelled += _seeThroughStep;
                var remaining = lineLength - travelled;
                var ray = new Ray(hit.point + direction * _seeThroughStep, direction);
                if (remaining <= 0f || !collider.Raycast(ray, out hit, remaining))
                    return false;

                travelled += hit.distance;
            }

            return true;
        }

        /// <summary>
        /// The polygon hit belongs to an alpha tested material (render queue AlphaTest, Lit/AlphaToCoverage).
        /// </summary>
        private bool IsSeeThrough(Collider collider, int triangleIndex)
        {
            if (triangleIndex < 0 || collider is not MeshCollider { sharedMesh: { } mesh })
                return false;

            var materials = GetSightMaterials(collider, mesh);
            if (materials == null)
                return false;

            var index = triangleIndex * 3;
            for (var subMesh = 0; subMesh < mesh.subMeshCount && subMesh < materials.Length; subMesh++)
            {
                var descriptor = mesh.GetSubMesh(subMesh);
                if (index >= descriptor.indexStart && index < descriptor.indexStart + descriptor.indexCount)
                    return IsSeeThrough(materials[subMesh]);
            }

            return false;
        }

        /// <summary>
        /// The materials the collider's renderer draws on its mesh, null if it draws another one. Cached: looking them
        /// up allocates, and sight lines run for many NPCs.
        /// </summary>
        private Material[] GetSightMaterials(Collider collider, Mesh mesh)
        {
            if (_sightMaterials.TryGetValue(collider, out var materials))
                return materials;

            var meshFilter = collider.GetComponent<MeshFilter>();
            var meshRenderer = collider.GetComponent<MeshRenderer>();
            materials = meshFilter != null && meshRenderer != null && meshFilter.sharedMesh == mesh
                ? meshRenderer.sharedMaterials
                : null;
            _sightMaterials[collider] = materials;
            return materials;
        }

        private bool IsSeeThrough(Material material)
        {
            if (material == null)
                return false;

            if (!_seeThroughMaterials.TryGetValue(material, out var isSeeThrough))
            {
                var queue = material.renderQueue;
                isSeeThrough = queue >= (int)RenderQueue.AlphaTest && queue < (int)RenderQueue.Transparent;
                _seeThroughMaterials[material] = isSeeThrough;
            }

            return isSeeThrough;
        }

        /// <summary>
        /// Range set via Perc_SetRange() in meters. Unset perceptions are unlimited (senses range still applies).
        /// </summary>
        public float GetPerceptionRange(VmGothicEnums.PerceptionType type)
        {
            return PerceptionRanges.TryGetValue(type, out var range) ? range : float.MaxValue;
        }
    }
}
