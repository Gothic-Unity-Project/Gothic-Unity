using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Gothic.Core.Adapters.Npc;
using Gothic.Core.Const;
using Gothic.Core.Creator;
using Gothic.Core.Domain.Culling;
using Gothic.Core.Domain.Npc;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Config;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Npc;
using Gothic.Core.Models.Proxy;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Culling;
using Gothic.Core.Services.Player;
using Gothic.Core.Services.Vm;
using Gothic.Core.Services.Vobs;
using Gothic.Core.Services.World;
using Gothic.Core.Extensions;
using MyBox;
using Reflex.Attributes;
using UnityEngine;
using ZenKit;
using ZenKit.Daedalus;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;
using Object = UnityEngine.Object;

namespace Gothic.Core.Services.Npc
{
    /// <summary>
    /// Manage all NPC related calls a(Ext* engine calls and e.g. load Npcs at WorldSceneManager time)
    /// </summary>
    public class NpcService : ILazyInitQueue
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly VmService _vmService;
        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly UnityMonoService _unityMonoService;
        [Inject] private readonly FrameSkipperService _frameSkipperService;
        [Inject] private readonly MultiTypeCacheService _multiTypeCacheService;
        [Inject] private readonly VmCacheService _vmCacheService;
        [Inject] private readonly SaveGameService _saveGameService;
        [Inject] private readonly PlayerService _playerService;
        [Inject] private readonly WayNetService _wayNetService;
        [Inject] private readonly NpcMeshCullingService _npcMeshCullingService;
        [Inject] private readonly VobService _vobService;
        [Inject] private readonly NpcInventoryService _npcInventoryService;
        [Inject] private readonly NpcLookService _npcLookService;
        [Inject] private readonly NpcRoutineService _npcRoutineService;
        [Inject] private readonly NpcHelperService _npcHelperService;
        [Inject] private readonly MobAnimationService _mobAnimationService;
        [Inject] private readonly AnimationService _animationService;

        
        // Supporter class where the whole Init() logic is outsourced for better readability.
        private readonly NpcInitializerDomain _initializerDomain = new NpcInitializerDomain().Inject();
        private readonly HeroTransformDomain _heroTransformDomain = new HeroTransformDomain().Inject();


        private readonly NearestFirstQueue<NpcLoader> _objectsToInitQueue = new();
        private Queue<NpcContainer> _objectToReEnableQueue = new();
        // NPCs to start over after the hero slept - culled ones when they show up again.
        private readonly HashSet<NpcContainer> _timeSkipResets = new();

        private DaedalusVm _vm => _gameStateService.GothicVm;

        private const float _fpLookupDistance = 7f; // meter

        
        public void Init()
        {
            _unityMonoService.StartCoroutine(InitNpcCoroutine());
            _unityMonoService.StartCoroutine(ReEnableNpcCoroutine());
            
            GlobalEventDispatcher.LoadGameStart.AddListener(() =>
            {
                ClearQueues();
                // The new game's VM has its own dialogs (BootstrapDomain).
                _ambientInfoByPrefix = null;
            });
            
            GlobalEventDispatcher.NpcMeshCullingChanged.AddListener(EventNpcMeshCullingChanged);
            GlobalEventDispatcher.CreateNpc.AddListener(CreateVobNpc);
            // An armor change of an already built NPC swaps its body mesh (G2 Greg in the farmer clothes).
            GlobalEventDispatcher.NpcVisualBodyChanged.AddListener(_initializerDomain.RebuildBody);
            GlobalEventDispatcher.GameTimeSkipped.AddListener(ResetNpcsAfterTimeSkip);
        }

        public void ClearQueues()
        {
            _objectsToInitQueue.Clear();
            _objectToReEnableQueue.Clear();
            _timeSkipResets.Clear();
        }

        public int CountQueuedWithin(Vector3 center, float radius)
        {
            return _objectsToInitQueue.CountWithin(center, radius);
        }

        public void SetInitFocus(Vector3 center, float radius)
        {
            _objectsToInitQueue.SetFocus(center, radius);
        }

        public void ClearInitFocus()
        {
            _objectsToInitQueue.ClearFocus();
        }

        /// <summary>
        /// Initializes queued NPCs nearest to the camera first, until this frame's share is used up.
        /// </summary>
        private IEnumerator InitNpcCoroutine()
        {
            while (true)
            {
                _objectsToInitQueue.UpdateOrderAroundCamera();

                while (_objectsToInitQueue.TryDequeue(out var npcElement))
                {
                    // Destroyed in the meantime (e.g. world change).
                    if (npcElement == null)
                        continue;

                    var hasScriptId = npcElement.Npc.HasScriptId();
                    var monsterId = npcElement.Npc.GetAiVar(_vmService.AIVMMRealId);

                    // Do not load NPCs we don't want to have via Debug flags.
                    if (hasScriptId && _configService.Dev.SpawnNpcInstances.Value.Any() &&
                        !_configService.Dev.SpawnNpcInstances.Value.Contains(npcElement.Npc.Id))
                    {
                        continue;
                    }

                    // Do not load Monsters we don't want to have via Debug flags.
                    if (!hasScriptId && monsterId != 0 && _configService.Dev.SpawnMonsterInstances.Value.Any() &&
                        !_configService.Dev.SpawnMonsterInstances.Value.Contains(
                            (DeveloperConfigEnums.MonsterId)monsterId))
                    {
                        continue;
                    }

                    try
                    {
                        _initializerDomain.InitNpc(npcElement.Npc, npcElement.gameObject);
                    }
                    catch (Exception e)
                    {
                        Logger.LogError($"Failed to init NPC {npcElement.name}: {e}", LogCat.Npc);
                    }

                    if (_frameSkipperService.IsFrameBudgetUsed)
                        break;
                }

                yield return null;
            }
        }

        /// <summary>
        /// Reset one-by-one. Otherwise NPCs will spawn over another if starting from the same WayPoint.
        /// </summary>
        private IEnumerator ReEnableNpcCoroutine()
        {
            while (true)
            {
                if (_objectToReEnableQueue.IsEmpty())
                {
                    yield return null;
                }
                else
                {
                    var npcData = _objectToReEnableQueue.Dequeue();
                    // If we walked to an NPC in our game, the NPC will be re-enabled and Routines get reset.
                    if (_timeSkipResets.Remove(npcData))
                        npcData.PrefabProps?.AiHandler?.ResetAfterTimeSkip();
                    else
                        npcData.PrefabProps?.AiHandler?.ReEnableNpc();
                    yield return _frameSkipperService.TrySkipToNextFrameCoroutine();
                }
            }
        }

        public void SetRootGo(GameObject rootGo)
        {
            _initializerDomain.RootGo = rootGo;
        }

        public Vector3 GetFreeAreaAtSpawnPoint(Vector3 positionToScan, GameObject ownNpc = null)
        {
            return _initializerDomain.GetFreeAreaAtSpawnPoint(positionToScan, ownNpc);
        }

        /// <summary>
        /// Spawns the NPC instance with the given Daedalus symbol name during gameplay.
        /// </summary>
        public bool SpawnNpcByName(string symbolName, Vector3 position, Quaternion rotation)
        {
            var symbol = _gameStateService.GothicVm.GetSymbolByName(symbolName);
            if (symbol == null || symbol.Type != DaedalusDataType.Instance)
            {
                Logger.LogWarning($"[NpcService] SpawnNpcByName: '{symbolName}' is no Daedalus instance", LogCat.Npc);
                return false;
            }

            _initializerDomain.SpawnNpcRuntime(symbol.Index, position, rotation);
            return true;
        }

        public async Task CreateWorldNpcs(LoadingService loading)
        {
            // STARTUP_* runs only the first time a world is entered (new game or a world not inside the save yet).
            // Otherwise, the NPCs are restored from the save game / the state stored when we left the world.
            if (_saveGameService.IsWorldEnteredFirstTime)
                await _initializerDomain.InitNpcsNewGame(loading);
            else
                await _initializerDomain.InitNpcsSaveGame(loading);
        }

        /// <summary>
        /// World Vobs from a SaveGame contains NPCs if they're close to our hero during save time.
        /// We will create them here as a "normal" lazy loaded NPC.
        /// </summary>
        public void CreateVobNpc(INpc vobNpc)
        {
            // Mods can use another hero instance than PC_HERO (Gothic.ini/mod ini: player=).
            if (vobNpc.Player || vobNpc.NpcInstance.EqualsIgnoreCase(_configService.GothicMod.Player))
            {
                _playerService.HeroSpawnPosition = vobNpc.Position.ToUnityVector();
                _playerService.HeroSpawnRotation = vobNpc.Rotation.ToUnityQuaternion();
                return;
            }

            // Initialize NPC and set its data from SaveGame (VOB entry).
            _initializerDomain.InitNpcVobSaveGame(vobNpc);
        }

        public void ExtWldInsertNpc(int npcInstanceIndex, string spawnPoint)
        {
            _initializerDomain.ExtWldInsertNpc(npcInstanceIndex, spawnPoint);
        }

        // FIXME - I think they are overwritten when an NPC is loaded from a SaveGame, as we Initialize them again...
        public GameObject SpawnNpcRuntime(int npcIndex, Vector3 position, Quaternion rotation, NpcInstance summonedBy = null)
        {
            return _initializerDomain.SpawnNpcRuntime(npcIndex, position, rotation, summonedBy);
        }

        public void ExtNpcSetTalentValue(NpcInstance npc, VmGothicEnums.Talent talent, int level)
        {
            var vob = npc.GetUserData()!.Vob;
            var existing = vob.GetTalent((int)talent);
            vob.SetTalent((int)talent, new Talent
            {
                Type  = (int)talent,
                Skill = existing?.Skill ?? 0,
                Value = level
            });
        }

        /// <summary>
        /// Like the engine, the fight talents' skill levels come with their overlays (HUMANS_1HST1.MDS, ...).
        /// </summary>
        public void ExtNpcSetTalentSkill(NpcInstance npc, VmGothicEnums.Talent talent, int skillValue)
        {
            var container = npc.GetUserData()!;
            var vob = container.Vob;
            var existing = vob.GetTalent((int)talent);
            vob.SetTalent((int)talent, new Talent
            {
                Type  = (int)talent,
                Skill = skillValue,
                Value = existing?.Value ?? 0
            });
            _animationService.UpdateTalentOverlay(container, talent, skillValue);
        }

        public void ExtMdlSetVisual(NpcInstance npc, string visual)
        {
            var container = npc.GetUserData();
            var props = container.Props;
            var oldVisual = props.MdsNameBase;
            props.MdsNameBase = visual;
            // Talents set before the visual (or for another model) get the overlays of this one.
            _animationService.ChangeTalentOverlaysModel(container, oldVisual);
        }

        public void ExtSetVisualBody(ExtSetVisualBodyData data)
        {
            var props = data.Npc.GetUserData().Props;

            props.BodyData = data;

            if (data.Armor >= 0)
            {
                var armorData = _vmCacheService.TryGetItemData(data.Armor);

                // Mdl_SetVisualBody(..., armorInstance) equips the armor in the engine - incl. its protection.
                // Most NPCs get their armor this way, not via EquipItem(). Same armor again (re-dressing): the slot
                // conflict unequips + re-equips it, so nothing is doubled. An armor that isn't an item leaves the NPC in
                // its body - a null armor threw here and stopped the whole world's NPC creation.
                if (armorData == null)
                {
                    Logger.LogWarning($"[Mdl_SetVisualBody] {data.Npc.GetName(NpcNameSlot.Slot0)}: armor " +
                                      $"'{_gameStateService.GothicVm.GetSymbolByIndex(data.Armor)?.Name}' ({data.Armor}) " +
                                      "isn't an item - no armor.", LogCat.Npc);
                    props.MdmName = data.Body;
                    return;
                }

                _npcInventoryService.EquipItemWithEffects(data.Npc, armorData, deferItemFunctions: true);
                // A hood or helmet given as the armor changes no body (Dolina Zombie's executioner zombies never appeared).
                props.MdmName = string.IsNullOrEmpty(armorData.VisualChange) || armorData.IsHelmet()
                    ? data.Body
                    : armorData.VisualChange;
            }
            else
            {
                // No armor (NO_ARMOR) = don't put one on - like the engine, the one he wears stays. New Balance sets the
                // hero's head this way after the intro: he wore his rags, but stood there naked.
                var wornArmor = props.EquippedItems.FirstOrDefault(i => i.IsArmor() && !i.IsHelmet());
                data.Armor = wornArmor?.Index ?? data.Armor;
                props.MdmName = string.IsNullOrEmpty(wornArmor?.VisualChange) ? data.Body : wornArmor.VisualChange;
            }

            GlobalEventDispatcher.NpcVisualBodyChanged.Invoke(data.Npc.GetUserData());
        }

        /// <summary>
        /// Wld_RemoveNpc: the NPC leaves the world (cache, culling, scene). Other NPCs' targets aren't cleared yet.
        /// </summary>
        public void ExtWldRemoveNpc(int instanceId)
        {
            if (_gameStateService.GothicVm.GlobalHero is NpcInstance hero && hero.Index == instanceId)
            {
                Logger.LogWarning("[Wld_RemoveNpc] The hero can't be removed - skipped", LogCat.Npc);
                return;
            }

            var removed = _multiTypeCacheService.NpcCache.Where(i => i.Instance.Index == instanceId).ToList();
            foreach (var npc in removed)
                RemoveFromWorld(npc);

            if (removed.Count == 0)
                Logger.LogWarning($"[Wld_RemoveNpc] instance={instanceId} isn't in the world", LogCat.Npc);
            else
                Logger.Log($"[Wld_RemoveNpc] instance={instanceId} - removed {removed.Count} NPC(s)", LogCat.Npc);
        }

        /// <summary>
        /// An NPC spawned at runtime (SpawnNpcRuntime) leaves the world again: cache, culling and scene - also if it
        /// was never built or already detached (DetachFromWorldNpcs).
        /// </summary>
        public void DespawnRuntimeNpc(NpcContainer npc)
        {
            if (npc?.Instance == null)
                return;
            if (npc == GetHeroContainer())
            {
                Logger.LogWarning("[DespawnRuntimeNpc] The hero can't be despawned - skipped", LogCat.Npc);
                return;
            }

            RemoveFromWorld(npc);
            Logger.Log($"[DespawnRuntimeNpc] '{npc.Instance.GetName(NpcNameSlot.Slot0)}' removed", LogCat.Npc);
        }

        /// <summary>
        /// The NPC stays in the scene (culling still builds and shows it), but the world doesn't know it any more: no
        /// perception, focus, fight target or saving. Remove it later with DespawnRuntimeNpc.
        /// </summary>
        public void DetachFromWorldNpcs(NpcContainer npc)
        {
            _multiTypeCacheService.NpcCache.Remove(npc);
        }

        /// <summary>
        /// The closest active, living NPC (not the hero) in a horizontal cone in front of origin. Null if there's none.
        /// isSecondChoice: such NPCs only when there's no other (FightService.GetHeroMeleeTarget: enemies first).
        /// </summary>
        public NpcContainer GetClosestNpcInFront(Vector3 origin, Vector3 forward, float maxDistance, float maxAngle,
            System.Predicate<NpcContainer> isSecondChoice = null)
        {
            var hero = GetHeroContainer();
            NpcContainer best = null;
            NpcContainer bestSecond = null;
            var bestDistance = maxDistance;
            var bestSecondDistance = maxDistance;
            foreach (var npc in _multiTypeCacheService.NpcCache)
            {
                if (npc == hero || npc?.Go == null || !npc.Go.activeInHierarchy)
                    continue;
                if (npc.Props.BodyState is VmGothicEnums.BodyState.BsDead)
                    continue;

                var toNpc = npc.Go.transform.position - origin;
                toNpc.y = 0f;
                var distance = toNpc.magnitude;
                if ((distance > bestDistance && distance > bestSecondDistance) ||
                    Vector3.Angle(forward, toNpc) > maxAngle)
                    continue;
                if (isSecondChoice != null && isSecondChoice(npc))
                {
                    if (distance <= bestSecondDistance)
                    {
                        bestSecondDistance = distance;
                        bestSecond = npc;
                    }
                    continue;
                }
                if (distance > bestDistance)
                    continue;
                bestDistance = distance;
                best = npc;
            }
            return best ?? bestSecond;
        }

        private void RemoveFromWorld(NpcContainer npc)
        {
            var lazyLoadRoot = _npcMeshCullingService.RemoveCullingEntry(npc.Instance);
            _multiTypeCacheService.NpcCache.Remove(npc);
            // The NPC's GameObject normally lives under its lazy-load root - destroy it too if it doesn't.
            if (npc.Go != null && (lazyLoadRoot == null || !npc.Go.transform.IsChildOf(lazyLoadRoot.transform)))
                Object.Destroy(npc.Go);
            if (lazyLoadRoot != null)
                Object.Destroy(lazyLoadRoot);
        }

        public NpcInstance ExtHlpGetNpc(int instanceId)
        {
            var npc = _multiTypeCacheService.NpcCache
                .FirstOrDefault(i => i.Instance.Index == instanceId)?
                .Instance;
            if (npc != null)
                return npc;

            // Like the engine, a variable (SELF, OTHER, ...) gives the NPC it points to: Hlp_GetNpc(self) in
            // B_KillNpc(self) was null (found on BoroBongo's branch).
            var symbol = _gameStateService.GothicVm.GetSymbolByIndex(instanceId);
            var variableNpc = symbol is { Type: DaedalusDataType.Instance } ? symbol.GetInstance() as NpcInstance : null;
            return variableNpc?.GetUserData()?.Vob != null ? variableNpc : null;
        }

        public void ExtNpcChangeAttribute(NpcInstance npc, int attributeId, int value)
        {
            // A script passing no NPC (Hlp_GetNpc found none) mustn't break the calling function.
            if (npc?.GetUserData()?.Vob == null)
            {
                Logger.LogWarning($"[NpcService] Npc_ChangeAttribute({attributeId}, {value}) without an NPC - skipped",
                    LogCat.Npc);
                return;
            }

            var container = npc.GetUserData();

            // Like the engine a script taking the last hit points kills (G1 B_KillNpc, summons losing 1 HP every few
            // seconds in ZS_MM_SummonedByPC_Loop).
            if (attributeId == (int)NpcAttribute.HitPoints && value < 0)
            {
                // Like the engine (OpenGothic Npc::changeAttribute: "immortals are not considered even for script
                // damage"), no script takes hit points from an immortal NPC or a god-mode hero: The Chronicles'
                // burning (after a Firestorm) killed an immortal hero between hits.
                if (npc.IsImmortal() || (npc.IsHero(_gameStateService.GothicVm) && _playerService.IsGodMode))
                {
                    Logger.LogEditor($"[NpcService] Npc_ChangeAttribute(hit points, {value}) on immortal " +
                                     $"{npc.GetName(NpcNameSlot.Slot0)} - skipped", LogCat.Npc);
                    return;
                }

                ReduceHitPoints(container, -value);
                return;
            }

            var vob = container.Vob;
            var newValue = vob.GetAttribute(attributeId) + value;

            // Clamp paired attributes (HP/HP_MAX, Mana/Mana_MAX): max is at attributeId+1 by G1 convention.
            // Only those two! Strength (4) is followed by Dexterity (5), which isn't its max - clamping it there made
            // e.g. an amulet's +10 strength do nothing while the -10 on unequip still applied.
            var isPairedWithMax = attributeId == (int)NpcAttribute.HitPoints || attributeId == (int)NpcAttribute.Mana;
            if (isPairedWithMax && attributeId + 1 < vob.Attributes.Count)
            {
                var max = vob.GetAttribute(attributeId + 1);
                if (max > 0)
                    newValue = Mathf.Clamp(newValue, 0, max);
            }

            SetAttribute(container, (NpcAttribute)attributeId, newValue);
        }

        /// <summary>
        /// The one place where an NPC loses hit points outside of a hit (a script, drowning, a damage zone): at 0 it
        /// goes down - FightService decides how (HitPointsDepleted: death, ZS_Dead, experience). A script hook during a
        /// hit goes through TakeOverScriptWrites. Never below 0, never above the NPC's maximum.
        /// </summary>
        public void ReduceHitPoints(NpcContainer npc, int amount)
        {
            var hitPoints = npc.Vob.GetAttribute((int)NpcAttribute.HitPoints) - amount;
            var max = npc.Vob.GetAttribute((int)NpcAttribute.HitPointsMax);
            if (max > 0)
                hitPoints = Mathf.Min(hitPoints, max);
            hitPoints = Mathf.Max(hitPoints, 0);

            SetAttribute(npc, NpcAttribute.HitPoints, hitPoints);
            if (hitPoints == 0)
                RaiseHitPointsDepleted(npc);
        }

        /// <summary>
        /// The NPC's hit points are gone outside of a hit's own damage: FightService decides how it goes down. The one
        /// raiser of HitPointsDepleted.
        /// </summary>
        private static void RaiseHitPointsDepleted(NpcContainer npc)
        {
            GlobalEventDispatcher.HitPointsDepleted.Invoke(npc);
        }

        /// <summary>
        /// Scripts wrote into these NPCs' instances themselves, not through an external (a LeGo engine hook during a
        /// hit: life steal heals the hero, a buff raises protection, a boss heals): what they changed since the
        /// snapshot is copied to the vobs, which our damage and health bars read. Only that - other values may differ
        /// on purpose. An NPC whose last hit points the scripts took goes down (HitPointsDepleted), not the hit's
        /// victim: its hit decides (FightService.GoDown).
        /// </summary>
        public void TakeOverScriptWrites(IReadOnlyList<NpcStatsSnapshot> before, NpcContainer hitVictim)
        {
            foreach (var snapshot in before)
            {
                var npc = snapshot.Npc;
                var hadHitPoints = npc.Vob.GetAttribute((int)NpcAttribute.HitPoints) > 0;
                for (var i = 0; i < snapshot.Attributes.Length; i++)
                {
                    var value = npc.Instance.GetAttribute((NpcAttribute)i);
                    if (value != snapshot.Attributes[i])
                        SetAttribute(npc, (NpcAttribute)i, value);
                }
                for (var i = 0; i < snapshot.Protections.Length; i++)
                {
                    var value = npc.Instance.GetProtection((DamageType)i);
                    if (value != snapshot.Protections[i])
                        npc.Vob.SetProtection(i, value);
                }

                if (npc == hitVictim || !hadHitPoints || npc.Vob.GetAttribute((int)NpcAttribute.HitPoints) > 0)
                    continue;
                Logger.Log($"[NpcService] A script hook took the last hit points of " +
                           $"{npc.Instance.GetName(NpcNameSlot.Slot0)}", LogCat.Fight);
                RaiseHitPointsDepleted(npc);
            }
        }

        /// <summary>
        /// The engine keeps these values in one place (oCNpc), we have two: scripts read the instance, C# the vob.
        /// Every C# write goes through these setters, so both stay equal.
        /// </summary>
        /// <param name="cause">Why it changed - carried by NpcAttributeAmountChanged, listeners filter on it.</param>
        public void SetAttribute(NpcContainer npc, NpcAttribute attribute, int value,
            AttributeChangeCause cause = AttributeChangeCause.Default)
        {
            var amount = value - npc.Vob.GetAttribute((int)attribute);
            npc.Vob.SetAttribute((int)attribute, value);
            npc.Instance.SetAttribute(attribute, value);
            GlobalEventDispatcher.NpcAttributeChanged.Invoke(npc, attribute);
            if (amount != 0)
                GlobalEventDispatcher.NpcAttributeAmountChanged.Invoke(npc, attribute, amount, cause);
        }

        public void SetLevel(NpcContainer npc, int level)
        {
            npc.Vob.Level = level;
            npc.Instance.Level = level;
        }

        public void SetLp(NpcContainer npc, int lp)
        {
            npc.Vob.Lp = lp;
            npc.Instance.Lp = lp;
        }

        /// <summary>
        /// Transformation scroll: scripts see the hero as the monster (its guild). The body is the platform's.
        /// </summary>
        public void TransformHero(NpcContainer monster)
        {
            _heroTransformDomain.Transform(GetHeroContainer(), monster);
        }

        public void TransformHeroBack()
        {
            _heroTransformDomain.TransformBack(GetHeroContainer());
        }

        public NpcContainer GetHeroContainer()
        {
            // Hero doesn't exist yet in menus / during boot (e.g. the player's health bar asks for it there).
            return _gameStateService.GothicVm.GetHeroContainer();
        }

        /// <summary>
        /// Daedalus writes hero values directly on the instance (hero.lp, hero.attribute[] at teachers, permanent
        /// potions). Copies them to the vob - safe because C# writes both stores (SetAttribute/SetLevel/SetLp).
        /// </summary>
        public void SyncHeroInstanceToVob()
        {
            var hero = GetHeroContainer();
            if (hero == null)
                return;

            var strengthBefore = hero.Vob.GetAttribute((int)NpcAttribute.Strength);
            var dexterityBefore = hero.Vob.GetAttribute((int)NpcAttribute.Dexterity);
            hero.Vob.CopyStatsFromInstance(hero.Instance);

            GlobalEventDispatcher.NpcAttributeChanged.Invoke(hero, NpcAttribute.HitPoints);
            GlobalEventDispatcher.NpcAttributeChanged.Invoke(hero, NpcAttribute.HitPointsMax);
            // Only a real change: the sync also runs on kills and when the status menu opens.
            if (hero.Vob.GetAttribute((int)NpcAttribute.Strength) != strengthBefore)
                GlobalEventDispatcher.NpcAttributeChanged.Invoke(hero, NpcAttribute.Strength);
            if (hero.Vob.GetAttribute((int)NpcAttribute.Dexterity) != dexterityBefore)
                GlobalEventDispatcher.NpcAttributeChanged.Invoke(hero, NpcAttribute.Dexterity);
        }

        public GameObject GetHeroGameObject()
        {
            return ((NpcInstance)_gameStateService.GothicVm.GlobalHero).GetUserData().Go;
        }

        /// <summary>
        /// We need to first Alloc() hero data space and put the instance to the cache.
        /// Then we initialize it. (During Init, PC_HERO:Npc_Default->Prototype:Npc_Default will call SetTalentValue where we need the lookup to fetch the NpcInstance).
        ///
        /// This method will get called every time we spawn into another world. We therefore need to check if initialize the first time or we only need to set the lookup cache.
        /// </summary>
        public void CacheHero()
        {
            if (_gameStateService.GothicVm.GlobalHero != null)
            {
                // We assume that this call is only made when the cache got cleared before as we loaded another world.
                // Therefore, we re-add it now.
                var heroContainer = ((NpcInstance)_gameStateService.GothicVm.GlobalHero).GetUserData();
                _multiTypeCacheService.NpcCache.Add(heroContainer);

                return;
            }

            // Initial setup
            var playerGo = GameObject.FindWithTag(Constants.PlayerTag);

            // Flat player
            if (playerGo == null)
            {
                playerGo = GameObject.FindWithTag(Constants.MainCameraTag);
            }

            var heroInstance = _gameStateService.GothicVm.AllocInstance<NpcInstance>(_configService.GothicMod.Player);
            var heroDaedalusInstance = _gameStateService.GothicVm.GetSymbolByName(_configService.GothicMod.Player)!;

            // A loaded save game brings its own hero (attributes, inventory, talents, ...).
            var vobNpc = _saveGameService.GetSavedHero() ?? new NpcProxy(heroDaedalusInstance.Index)
            {
                Player = true
            };

            var npcData = new NpcContainer
            {
                Instance = heroInstance,
                Vob = vobNpc,
                Go = playerGo,
                Props = new(),
                // We need to set it now, as the normal "init" logic of the Awake function in this Comp won't work.
                PrefabProps = playerGo.GetComponentInChildren<NpcPrefabProperties>()
            };

            npcData.PrefabProps.Head = Camera.main!.transform;
            npcData.PrefabProps.NpcSubtitles = playerGo.GetComponentInChildren<INpcSubtitles>(true);

            heroInstance.UserData = npcData;

            _playerService.SetHero(npcData);
            _multiTypeCacheService.NpcCache.Add(npcData);
            if (vobNpc.IsRestored)
            {
                _saveGameService.InitNpcInstanceFromSave(npcData, () => _vm.InitInstance(heroInstance));

                // Saved while a sleep/freeze spell held the hero: nothing ends that state after loading, casters
                // would see him asleep forever (HeroSpellStateDomain). The hero runs no states.
                if (HeroSpellStateDomain.IsSpellState(vobNpc.CurrentStateName))
                {
                    Logger.Log($"[NpcService] Hero loaded in {vobNpc.CurrentStateName} - state cleared", LogCat.Npc);
                    vobNpc.CurrentStateIndex = 0;
                    vobNpc.CurrentStateName = string.Empty;
                }
            }
            else
            {
                _vm.InitInstance(heroInstance);
                vobNpc.CopyFromInstanceData(heroInstance);
                // ZenKit initialises FightMode to 6 (its None enum), which we would otherwise
                // misinterpret as WeaponState.Mage. Hero in VR never uses the AI draw-weapon flow,
                // so force NoWeapon (0) so C_NpcIsInFightMode and AssessFighter checks are correct.
                vobNpc.FightMode = (int)VmGothicEnums.WeaponState.NoWeapon;
            }

            if (!vobNpc.IsRestored && _configService.Dev.PlayerInventoryAddition.NotNullOrEmpty())
            {
                var items = _configService.Dev.PlayerInventoryAddition.UnpackItems();
                foreach (var item in items)
                {
                    _playerService.AddItem(item.Name, item.Amount);
                }
            }

            _vm.GlobalHero = heroInstance;
        }

        public void ExtMdlSetModelScale(NpcInstance npc, System.Numerics.Vector3 scale)
        {
            var container = npc.GetUserData();
            container.Vob.ModelScale = scale;
            _initializerDomain.ApplyModelScale(container);
        }

        public void ExtSetModelFatness(NpcInstance npc, float fatness)
        {
            var container = npc.GetUserData();
            if (container == null)
            {
                Logger.LogWarning($"[NpcService] Mdl_SetModelFatness: NPC {npc.Index} has no container - " +
                    $"fatness {fatness} ignored.", LogCat.Npc);
                return;
            }

            _npcLookService.SetFatness(container, fatness);
        }

        /// <summary>
        /// The overlay becomes the newest: its animations win over all others (also the fight talents').
        /// </summary>
        public void ExtApplyOverlayMds(NpcInstance npc, string overlayName)
        {
            var container = npc?.GetUserData();
            if (container?.Props == null)
                return;

            container.Props.MdsOverlays.Apply(overlayName);
            LogOverlays(npc, container, $"{overlayName} applied");
        }

        /// <summary>
        /// The overlay applied before it - or the model's own animations - are used again.
        /// </summary>
        public void ExtRemoveOverlayMds(NpcInstance npc, string overlayName)
        {
            var container = npc?.GetUserData();
            // Scripts remove overlays just in case (New Balance: every weapon on equip).
            if (container?.Props == null || !container.Props.MdsOverlays.Remove(overlayName))
                return;

            LogOverlays(npc, container, $"{overlayName} removed");
        }

        /// <summary>
        /// NPCs change them all the time (on spawn, weapon skills) - of interest is how the player moves.
        /// </summary>
        private void LogOverlays(NpcInstance npc, NpcContainer container, string change)
        {
            var message = $"[NpcService] {container.Vob?.Name}: overlay {change}, now {container.Props.MdsOverlays}";
            if (npc.IsHero(_gameStateService.GothicVm))
                Logger.Log(message, LogCat.Npc);
            else
                Logger.LogEditor(message, LogCat.Npc);
        }

        public void ExtNpcSetToFistMode(NpcInstance npc)
        {
            npc.GetUserData()!.Vob.FightMode = (int)VmGothicEnums.WeaponState.Fist;

            // if npc has item in hand remove it and set weapon to fist
            DestroyUsedItemMesh(npc.GetUserData());
        }
        
        /// <summary>
        /// Method is called, when a NPCInstance from Daedalus is initialized.
        /// As it's before any mesh is created, we do not spawn the item now.
        /// </summary>
        public void ExtNpcSetToFightMode(NpcInstance npc, int itemIndex)
        {
            var item = _vmCacheService.TryGetItemData(itemIndex);
            var container = npc.GetUserData();
            // VR hero never draws weapons via Gothic's fight-mode system — physical VR hands handle combat.
            // Only update FightMode for non-hero NPCs so Daedalus fmode stays 0 for the hero.
            if (container?.PrefabProps?.IsHero() != true)
                container!.Vob.FightMode = (int)VmGothicEnums.WeaponState.W1H;
            container!.Props.CurrentItem = itemIndex;
            
            // Also add item into Inventory (G1; e.g., Gobbo NailMace).
            // TODO - Check if it's the same in G2.
            _npcInventoryService.ExtCreateInvItems(npc, item.Index, 1);
        }

        public void ExtTaMin(NpcInstance npc, int startH, int startM, int stopH, int stopM, int action, string waypoint)
        {
            var props = npc.GetUserData().Props;

            RoutineData routine = new()
            {
                StartH = startH,
                StartM = startM,
                NormalizedStart = startH % 24 * 60 + startM,
                StopH = stopH,
                StopM = stopM,
                NormalizedEnd = stopH % 24 * 60 + stopM,
                Action = action,
                Waypoint = waypoint
            };

            props.Routines.Add(routine);
        }

        public bool InitNpc(GameObject go, bool initImmediately = false)
        {
            go.TryGetComponent(out NpcLoader loaderComp);

            if (loaderComp == null || loaderComp.IsLoaded)
            {
                return false;
            }

            // Do not put element into queue a second time.
            loaderComp.IsLoaded = true;

            if (initImmediately)
            {
                _initializerDomain.InitNpc(loaderComp.Npc, loaderComp.gameObject);
            }
            else
            {
                _objectsToInitQueue.Enqueue(loaderComp, loaderComp.transform.position);
            }

            return true;
        }
        
        /// <summary>
        /// After sleeping only the time jumped: NPCs kept sleeping, chasing the hero or standing where they were. Now
        /// every living NPC starts over like after culling: routines are recalculated for the new time, visible NPCs
        /// reset one per frame (no spawning into each other), culled ones when they show up again. Dead and knocked
        /// out NPCs, the hero's followers and summons and his dialog partner stay as they are.
        /// A jump while the world loads (G2's STARTUP_* scripts call Wld_SetTime) doesn't come here: GameTimeService
        /// doesn't raise GameTimeSkipped then (every NPC starts fresh anyway, and the marks would never be used up).
        /// </summary>
        private void ResetNpcsAfterTimeSkip()
        {
            // The reset below owns the visible NPCs: the routine change doesn't end their states as well (it would
            // start an _End that the reset cuts off a few frames later).
            _npcRoutineService.RecalculateAllNpcRoutines(endRoutineStates: false);

            var visibleCount = 0;
            var culledCount = 0;
            var keptCount = 0;
            foreach (var npc in _multiTypeCacheService.NpcCache)
            {
                if (npc?.Props == null || npc.Vob == null || npc.Vob.Player)
                    continue;
                // Dead or knocked out (a magically frozen NPC isn't down: it starts over too).
                if (npc.IsDown())
                    continue;
                // Never built: it starts fresh at its routine when it shows up (InitNpc).
                if (npc.Go == null)
                    continue;
                // Followers, guides and summons stay with the hero: the reset would teleport them to a waypoint. The
                // NPC talking to the hero (Marvin's "set time" during a dialog) keeps its dialog.
                if (_npcHelperService.IsHeroCompanion(npc.Instance) || _gameStateService.Dialogs.IsTalkingTo(npc))
                {
                    _timeSkipResets.Remove(npc);
                    keptCount++;
                    continue;
                }

                _timeSkipResets.Add(npc);

                if (npc.Go.activeInHierarchy)
                {
                    // Marked again by a second jump, or coming into view right now: queued once is enough.
                    if (!_objectToReEnableQueue.Contains(npc))
                        _objectToReEnableQueue.Enqueue(npc);
                    visibleCount++;
                }
                else
                {
                    culledCount++;
                }
            }

            Logger.Log($"[TimeSkipReset] Time skipped - resetting {visibleCount} visible NPC(s), " +
                       $"{culledCount} culled ones when they show up, keeping {keptCount} with the hero.", LogCat.Ai);
        }

        public void ReEnableNpc(NpcContainer npcData)
        {
            _objectToReEnableQueue.Enqueue(npcData);
        }

        /// <summary>
        /// An NPC lost below the world goes back to its waypoint and starts over, like a culled one shows up again
        /// (ReEnableNpc). The point is the engine's (OpenGothic Npc::currentTaPoint): the routine's waypoint, without
        /// a routine self.wp - then the last waynet point it reached (a monster: its spawn point), else the one nearest
        /// to lostAt. Placed at once, so it doesn't hang below the world until the re-enable queue reaches it (which
        /// places a routine NPC at the same waypoint again). A body lying there keeps its loot reachable. Followers,
        /// guides and summons come back next to the hero and keep following, like at a time skip.
        /// </summary>
        public void ReturnLostNpcToWayPoint(NpcContainer npc, Vector3 lostAt, string reason)
        {
            if (npc.Go == null || npc.Vob.Player)
                return;

            var name = npc.Instance.GetName(NpcNameSlot.Slot0);
            if (_npcHelperService.IsHeroCompanion(npc.Instance))
            {
                var heroGo = ((NpcInstance)_gameStateService.GothicVm.GlobalHero)?.GetUserData()?.Go;
                if (heroGo != null)
                {
                    npc.Go.transform.position = GetFreeAreaAtSpawnPoint(heroGo.transform.position, npc.Go);
                    Logger.Log($"[NpcLost] {name} {reason} - back next to the hero.", LogCat.Ai);
                    return;
                }
            }

            var point = _npcRoutineService.GetRoutineWayPoint(npc);
            if (point == null && npc.Instance.Wp.NotNullOrEmpty())
                point = _wayNetService.GetWayNetPoint(npc.Instance.Wp);
            point ??= npc.Props.CurrentWayPoint;
            point ??= npc.Props.CurrentFreePoint;
            point ??= _wayNetService.FindNearestWayPoint(lostAt);
            if (point == null)
            {
                Logger.LogWarning($"[NpcLost] {name} {reason} - no waypoint to return to, stays.", LogCat.Ai);
                return;
            }

            npc.Go.transform.position = GetFreeAreaAtSpawnPoint(point.Position, npc.Go);
            ReEnableNpc(npc);
            Logger.Log($"[NpcLost] {name} {reason} - back at {point.Name}.", LogCat.Ai);
        }

        public string ExtNpcGetNextWp(NpcInstance npc)
        {
            var pos = npc.GetUserData().Go.transform.position;

            return _wayNetService.FindNearestWayPoint(pos, true)?.Name ?? "";
        }

        public bool ExtWldIsFpAvailable(NpcInstance npc, string fpNamePart)
        {
            var props = npc.GetUserData().Props;
            var npcGo = npc.GetUserData().Go;
            var freePoints =
                _wayNetService.FindFreePointsWithName(npcGo.transform.position, fpNamePart, _fpLookupDistance);

            foreach (var fp in freePoints)
            {
                // Kind of: If we're already standing on a FreePoint, then there is one available.
                if (props.CurrentFreePoint == fp)
                {
                    return true;
                }

                // Alternatively, we found a free one within range.
                if (!fp.IsLocked)
                {
                    return true;
                }
            }

            return false;
        }

        public string ExtGetNearestWayPoint(NpcInstance npc)
        {
            var pos = npc.GetUserData().Go.transform.position;

            return _wayNetService.FindNearestWayPoint(pos)?.Name ?? "";
        }

        public bool ExtIsNextFpAvailable(NpcInstance npc, string fpNamePart)
        {
            var props = npc.GetUserData().Props;
            var pos = npc.GetUserData().Go.transform.position;
            var fp = _wayNetService.FindNearestFreePoint(pos, fpNamePart, null);

            if (fp == null)
            {
                return false;
            }
            // Ignore if we're already on this FP.

            if (fp == props.CurrentFreePoint)
            {
                return false;
            }

            if (fp.IsLocked)
            {
                return false;
            }

            return true;
        }

        public void SetDialogs(NpcContainer npcContainer)
        {
            var npcIndex = npcContainer.Instance.Index;
            // A mod's hero can be another instance (Mroczne Tajemnice: PC_Rockefeller) - the mob dialogs (bed, shrine)
            // are still C_INFOs with npc = PC_Hero.
            var heroAliasIndex = npcIndex == (_vm.GlobalHero as NpcInstance)?.Index
                ? _vm.GetSymbolByName("PC_HERO")?.Index ?? npcIndex
                : npcIndex;
            npcContainer.Props.Dialogs = _gameStateService.Dialogs.Instances
                .Where(dialog => dialog.Npc == npcIndex || dialog.Npc == heroAliasIndex)
                .OrderByDescending(dialog => dialog.Important)
                .ToList();

            if (!npcContainer.Props.Dialogs.Any())
                TryAssignAmbientDialogs(npcContainer);
        }

        // ZenKit bug: Daedalus member assignment like `Info_Grd_6_EXIT.npc = X` inside
        // function bodies fails with "C_INFO.NPC without an instance set". B_AssignAmbientInfos
        // relies on this to link ambient C_INFO instances to NPCs at runtime. We replicate
        // the assignment here by matching symbol name patterns (INFO_<GUILD>_<VOICE>_*)
        // and setting InfoInstance.Npc directly via the ZenKitCS setter.
        private void TryAssignAmbientDialogs(NpcContainer npcContainer)
        {
            var guildAbbr = GetAmbientGuildAbbreviation(npcContainer.Instance.Guild);
            if (guildAbbr == null)
                return;

            _ambientInfoByPrefix ??= BuildAmbientInfoPrefixLookup();

            var voice = npcContainer.Instance.Voice;
            if (!_ambientInfoByPrefix.TryGetValue($"INFO_{guildAbbr}_{voice}", out var ambientDialogs) &&
                !_ambientInfoByPrefix.TryGetValue($"INFO_MINE_{guildAbbr}_{voice}", out ambientDialogs))
                return;

            var npcIndex = npcContainer.Instance.Index;
            foreach (var dialog in ambientDialogs)
                dialog.Npc = npcIndex;

            npcContainer.Props.Dialogs = ambientDialogs.OrderByDescending(d => d.Important).ToList();
        }

        // Cached lookup: "INFO_GRD_6" → list of ambient C_INFO instances with that guild+voice prefix.
        // Built lazily from symbol names to avoid repeated GetSymbolByIndex calls per frame.
        private Dictionary<string, List<InfoInstance>> _ambientInfoByPrefix;

        private Dictionary<string, List<InfoInstance>> BuildAmbientInfoPrefixLookup()
        {
            var lookup = new Dictionary<string, List<InfoInstance>>(StringComparer.OrdinalIgnoreCase);
            foreach (var info in _gameStateService.Dialogs.Instances)
            {
                var name = _vm.GetSymbolByIndex(info.Index)?.Name;
                if (name == null) continue;

                var parts = name.Split('_');
                if (parts.Length < 4 || !parts[0].Equals("INFO", StringComparison.OrdinalIgnoreCase))
                    continue;

                string key;
                if (parts[1].Equals("MINE", StringComparison.OrdinalIgnoreCase) && parts.Length >= 5 && int.TryParse(parts[3], out var mineVoice) && mineVoice <= 15)
                    key = $"INFO_MINE_{parts[2]}_{parts[3]}";
                else if (int.TryParse(parts[2], out var campVoice) && campVoice <= 15)
                    key = $"INFO_{parts[1]}_{parts[2]}";
                else
                    continue;

                if (!lookup.TryGetValue(key, out var list))
                {
                    list = new List<InfoInstance>();
                    lookup[key] = list;
                }
                list.Add(info);
            }
            return lookup;
        }

        private static string GetAmbientGuildAbbreviation(int guild) => guild switch
        {
            (int)VmGothicEnums.Guild.GIL_GRD => "GRD",
            (int)VmGothicEnums.Guild.GIL_STT => "STT",
            (int)VmGothicEnums.Guild.GIL_VLK => "VLK",
            (int)VmGothicEnums.Guild.GIL_SLD => "SLD",
            (int)VmGothicEnums.Guild.GIL_ORG => "ORG",
            (int)VmGothicEnums.Guild.GIL_BAU => "BAU",
            (int)VmGothicEnums.Guild.GIL_SFB => "SFB",
            (int)VmGothicEnums.Guild.GIL_NOV => "NOV",
            (int)VmGothicEnums.Guild.GIL_TPL => "TPL",
            _ => null
        };

        private void EventNpcMeshCullingChanged(NpcContainer npcContainer, NpcLoader npcLoader, bool isInVisibleRange, bool wasOutOfDistance)
        {
            // Alter position tracking of NPC
            if (isInVisibleRange)
            {
                var initializedNow = InitNpc(npcLoader.gameObject);

                // Built for the first time: it starts at its routine for the time right now anyway.
                if (initializedNow)
                    _timeSkipResets.Remove(npcContainer);

                // If the NPC !wasOutOfDistance (==wasInDistanceAlready), then we spawned our VRPlayer next to the NPC
                // (e.g. from a save game) and we need to go on with the current routine instead of "resetting" the routine.
                // (Which would respawn NPC at a waypoint, which is wrong.)
                if (wasOutOfDistance && !initializedNow)
                {
                    ReEnableNpc(npcContainer);
                }

                // An NPC built before keeps its body while culled, but loses a ghost's see-through look.
                if (!initializedNow)
                    _npcLookService.Apply(npcContainer);
            }
        }
        
        /// <summary>
        /// The NPC is no longer the user of its mob: no mob, no slot, the not-in-use state (-1), standing, and the
        /// mob's own animation stops (MobAnimationService). The one place where a mob usage ends - after the last back
        /// transition of AI_UseMob(-1), at AI_StandUp(Quick), at death, when knocked out and when the NPC starts over
        /// (culled, re-enabled: AiHandler). A world change or load drops the NPCs and mobs together, so nothing is
        /// released there. The last user who was in one of the mob's states leaves it at -1 (Wld_GetMobState
        /// reads 0, a save doesn't keep it) - a smith killed at the anvil frees it. A door or chest keeps the state of
        /// its leaf. An NPC only walking there doesn't touch it (a lever the hero switched keeps its state).
        /// </summary>
        public void ReleaseMob(NpcContainer npc)
        {
            var prefabProps = npc?.PrefabProps;
            if (prefabProps == null)
                return;

            var mob = prefabProps.CurrentInteractable;
            _mobAnimationService.Stop(mob, npc);

            // A door or chest lid stays where its leaf is (an NPC leaves a door it opened open, like the engine).
            if (mob != null && npc.Props.CurrentInteractableStateId >= 0 && !mob.Vob.IsHingeMob() &&
                !_vobService.GetOtherMobUsers(mob, npc).Any())
                mob.MobState = -1;

            prefabProps.CurrentInteractable = null;
            prefabProps.CurrentInteractableSlot = null;
            npc.Props.CurrentInteractableStateId = -1;
            npc.Props.BodyState = VmGothicEnums.BodyState.BsStand;
        }

        /// <summary>
        /// An item the NPC holds from AI_UseItemToState (food, a torch, ...) is put away: its mesh in the slot goes,
        /// the item state resets. Like the engine's clearState/AI_StandUp - an NPC interrupted while eating (aggro)
        /// kept the apple, and the next AI_UseItemToState put a second one into its hand.
        /// The items a model script created go like with DEF_DESTROY_ITEM, out of the inventory too - a smith
        /// interrupted at the anvil would collect a hammer each time.
        /// </summary>
        public void RemoveUsedItemFromHand(NpcContainer npcContainer)
        {
            var props = npcContainer?.Props;
            if (props == null)
                return;
            if (props.UsedItemGo == null && props.CreatedItems.Count == 0 && !props.HasItemEquipped &&
                props.ItemAnimationState < 0)
                return;

            var slotName = props.UsedItemGo != null && props.UsedItemGo.transform.parent != null
                ? props.UsedItemGo.transform.parent.name
                : string.Empty;
            Logger.Log($"[NpcService] {npcContainer.Instance.GetName(NpcNameSlot.Slot0)} puts away the item in " +
                       $"'{slotName}' (state {props.ItemAnimationState})", LogCat.Npc);

            DestroyUsedItemMesh(npcContainer);
            props.ItemAnimationState = -1;

            // CurrentItem is also the drawn weapon - only reset it when it is the used item.
            if (props.HasItemEquipped)
            {
                props.HasItemEquipped = false;
                props.CurrentItem = -1;
            }
        }

        /// <summary>
        /// Only the used item's mesh goes (an ItemRemove/ItemDestroy animation event), and the items a model script
        /// created (the smith's hammer); the item state stays. Only these objects - a drawn weapon in the same slot
        /// stays. Like the engine's clearSlot, the created items also leave the NPC's inventory (DEF_DESTROY_ITEM,
        /// put away) unless isInventoryKept (DEF_REMOVE_ITEM). The used item's inventory never changes here.
        /// Returns whether a mesh was destroyed.
        /// </summary>
        public bool DestroyUsedItemMesh(NpcContainer npcContainer, bool isInventoryKept = false)
        {
            var props = npcContainer?.Props;
            if (props == null)
                return false;

            var destroyed = DestroyItemGo(props.UsedItemGo);
            props.UsedItemGo = null;

            foreach (var createdItem in props.CreatedItems)
            {
                destroyed |= DestroyItemGo(createdItem.Go);
                if (!isInventoryKept)
                    RemoveCreatedItemFromInventory(npcContainer, createdItem.ItemIndex);
            }
            props.CreatedItems.Clear();

            return destroyed;
        }

        /// <summary>
        /// A slot holds one item, like the engine's slots: the used and created item meshes in it go. Other children
        /// of the slot (a drawn weapon) stay. A created item also leaves the inventory (the engine's clearSlot with
        /// remove) - an item replaced by the next DEF_CREATE_ITEM too, else a replayed animation piles them up.
        /// Returns whether a mesh was destroyed.
        /// </summary>
        private bool DestroyItemsInSlot(NpcContainer npcContainer, GameObject slotGo)
        {
            var props = npcContainer.Props;
            var destroyed = false;
            if (props.UsedItemGo != null && props.UsedItemGo.transform.parent == slotGo.transform)
            {
                destroyed = DestroyItemGo(props.UsedItemGo);
                props.UsedItemGo = null;
            }

            for (var i = props.CreatedItems.Count - 1; i >= 0; i--)
            {
                var createdItem = props.CreatedItems[i];
                // Items in other slots stay. One already gone (the NPC's body was destroyed) is forgotten as well.
                if (createdItem.Go != null && createdItem.Go.transform.parent != slotGo.transform)
                    continue;

                destroyed |= DestroyItemGo(createdItem.Go);
                RemoveCreatedItemFromInventory(npcContainer, createdItem.ItemIndex);
                props.CreatedItems.RemoveAt(i);
            }

            return destroyed;
        }

        /// <summary>
        /// Like the engine (OpenGothic Npc::tickTimedEvt: addItem, then putToSlot), an item a model script puts into
        /// the hand is in the NPC's inventory while he holds it - the trade screen and pickpocketing see it (buying
        /// Harad's hot blade, an original exploit). Through the NPC's packed inventory (NpcInventoryService), like
        /// CreateInvItems. A save taken mid-animation keeps the item in the inventory, like the original.
        /// Returns the added item's index, -1 when nothing was added.
        /// </summary>
        private int AddCreatedItemToInventory(NpcContainer npcContainer, string itemName, string eventName)
        {
            var npc = npcContainer.Instance;
            var npcName = npc.GetName(NpcNameSlot.Slot0);
            var item = _vmCacheService.TryGetItemData(itemName);
            if (item == null)
            {
                Logger.LogWarning($"[NpcService] {npcName}: {eventName} '{itemName}' is no item - not added to the " +
                                  "inventory.", LogCat.Npc);
                return -1;
            }

            var countBefore = _npcInventoryService.ExtNpcHasItems(npc, item.Index);
            _npcInventoryService.ExtCreateInvItems(npc, item.Index, 1);
            var countAfter = _npcInventoryService.ExtNpcHasItems(npc, item.Index);
            if (countAfter != countBefore + 1)
            {
                Logger.LogWarning($"[NpcService] {npcName}: {eventName} '{itemName}' wasn't added to the inventory " +
                                  $"({countBefore} -> {countAfter}) - only its mesh is in the hand.", LogCat.Npc);
                return -1;
            }

            Logger.LogEditor($"[NpcService] {npcName}: {eventName} '{itemName}' added to the inventory " +
                             $"({countAfter} now).", LogCat.Npc);
            return item.Index;
        }

        /// <summary>
        /// A created item leaves the hand for good: the one added for it leaves the inventory, once. If it is no longer
        /// there (sold or stolen while in the hand), nothing goes - the original's "infinite steel" from Harad stays.
        /// </summary>
        private void RemoveCreatedItemFromInventory(NpcContainer npcContainer, int itemIndex)
        {
            if (itemIndex < 0)
                return;

            var npc = npcContainer.Instance;
            var npcName = npc.GetName(NpcNameSlot.Slot0);
            var itemName = _vm.GetSymbolByIndex(itemIndex)?.Name ?? itemIndex.ToString();
            var countBefore = _npcInventoryService.ExtNpcHasItems(npc, itemIndex);
            if (countBefore <= 0)
            {
                Logger.Log($"[NpcService] {npcName}: the created '{itemName}' isn't in the inventory any " +
                             "more (sold or stolen from the hand) - nothing removed.", LogCat.Npc);
                return;
            }

            _npcInventoryService.ExtRemoveInvItems(npc, itemIndex, 1);
            var countAfter = _npcInventoryService.ExtNpcHasItems(npc, itemIndex);
            if (countAfter != countBefore - 1)
            {
                Logger.LogWarning($"[NpcService] {npcName}: the created '{itemName}' wasn't removed from the " +
                                  $"inventory ({countBefore} -> {countAfter}).", LogCat.Npc);
                return;
            }

            Logger.LogEditor($"[NpcService] {npcName}: the created '{itemName}' removed from the inventory " +
                             $"({countAfter} left).", LogCat.Npc);
        }

        private static bool DestroyItemGo(GameObject itemGo)
        {
            if (itemGo == null)
                return false;

            Object.Destroy(itemGo);
            return true;
        }

        /// <summary>
        /// DEF_CREATE_ITEM (animation event ItemCreate): the model script puts a new item into a slot, e.g.
        /// T_BSANVIL_S0_2_S1 the hammer ITMW_1H_MACE_L_04 into the smith's right hand (the hot blade comes from the
        /// mob, ItemInsert), T_PAUKE_STAND_2_S0 a drumstick into each hand. Like the engine, the item is added to the
        /// NPC's inventory (+1) while in the hand. DEF_DESTROY_ITEM or putting it away removes the mesh and the item,
        /// DEF_REMOVE_ITEM only the mesh.
        /// </summary>
        public void CreateItem(NpcContainer npcContainer, string slot, string itemName)
        {
            PutItemIntoSlot(npcContainer, slot, itemName, false);
        }

        /// <summary>
        /// DEF_EXCHANGE_ITEM (animation event ItemExchange): the item in the slot becomes the given one, e.g.
        /// T_BSFIRE_S0_2_S1 turns the smith's blade into the glowing ITMISWORDRAWHOT, T_PAN_S1_2_S0 puts the fried
        /// ITFOMUTTON into the left hand. Like OpenGothic: the slot's item goes; is the slot empty (its cooking
        /// fallback), the used item's mesh goes instead. A created item in the slot leaves the inventory (the
        /// engine's clearSlot with remove; the used item's inventory doesn't change), the new item is added (+1) and
        /// counts as created, like DEF_CREATE_ITEM.
        /// </summary>
        public void ExchangeItem(NpcContainer npcContainer, string slot, string itemName)
        {
            PutItemIntoSlot(npcContainer, slot, itemName, true);
        }

        private void PutItemIntoSlot(NpcContainer npcContainer, string slot, string itemName, bool isExchange)
        {
            var npcName = npcContainer.Instance.GetName(NpcNameSlot.Slot0);
            var eventName = isExchange ? "DEF_EXCHANGE_ITEM" : "DEF_CREATE_ITEM";
            var slotGo = FindSlot(npcContainer, slot);
            if (slotGo == null)
            {
                Logger.LogWarning($"[NpcService] {npcName}: no slot '{slot}' for {eventName} '{itemName}'.",
                    LogCat.Npc);
                return;
            }

            var props = npcContainer.Props;
            var isSlotCleared = DestroyItemsInSlot(npcContainer, slotGo);
            if (isExchange && !isSlotCleared && DestroyItemGo(props.UsedItemGo))
            {
                props.UsedItemGo = null;
                Logger.Log($"[NpcService] {npcName}: {eventName} '{itemName}' - nothing in '{slot}', the used item " +
                           "goes instead.", LogCat.Npc);
            }

            // An exchange to nothing (empty item name) is a plain clear.
            if (isExchange && string.IsNullOrEmpty(itemName))
            {
                Logger.Log($"[NpcService] {npcName}: {eventName} to nothing - '{slot}' cleared.", LogCat.Npc);
                return;
            }

            var itemGo = _vobService.CreateItemMesh(itemName, slotGo);
            if (itemGo == null)
            {
                Logger.LogWarning($"[NpcService] {npcName}: no mesh for {eventName} '{itemName}' in '{slot}' - " +
                                  "nothing created.", LogCat.Npc);
                return;
            }

            // Only an item with a mesh is added: the hand shows what the trade screen and pickpocketing offer.
            var itemIndex = AddCreatedItemToInventory(npcContainer, itemName, eventName);
            props.CreatedItems.Add((itemGo, itemIndex));
        }

        public void InsertItem(NpcContainer npcContainer, string slot1, string slot2 = "")
        {
            if (slot2.Any())
            {
                throw new Exception("Slot 2 is set but not yet handled by InsertItem as AnimationEvent.");
            }

            // The NPC holds one used item, like the engine's state item - a new one replaces, never adds.
            var props = npcContainer.Props;
            var isReplaced = DestroyItemGo(props.UsedItemGo);
            props.UsedItemGo = null;
            if (isReplaced)
                Logger.LogWarning($"[NpcService] {npcContainer.Instance.GetName(NpcNameSlot.Slot0)}: an item was " +
                                  $"still in the hand - replaced by the new one in '{slot1}'", LogCat.Npc);

            var slotGo = FindSlot(npcContainer, slot1);
            if (slotGo == null)
            {
                Logger.LogWarning($"[NpcService] {npcContainer.Instance.GetName(NpcNameSlot.Slot0)}: no slot " +
                                  $"'{slot1}' for DEF_INSERT_ITEM - nothing inserted.", LogCat.Npc);
                return;
            }

            props.UsedItemGo = _vobService.CreateItemMesh(props.CurrentItem, slotGo);
        }

        private static GameObject FindSlot(NpcContainer npcContainer, string slot)
        {
            var bip01 = npcContainer.PrefabProps?.Bip01;
            if (bip01 == null || string.IsNullOrEmpty(slot))
                return null;

            return bip01.gameObject.FindChildRecursively(slot);
        }
    }
}
