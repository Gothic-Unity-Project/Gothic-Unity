using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Gothic.Core.Const;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;
using Gothic.Core.Creator;
using Gothic.Core.Services;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Vm;
using JetBrains.Annotations;
using Reflex.Attributes;
using ZenKit.Daedalus;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.SaveGames
{
    /// <summary>
    /// Moves NPC runtime data between NpcInstance (Daedalus' runtime truth) and the oCNpc VOB (what a save game
    /// stores), and works around ZenKit write/read asymmetries for NPC VOBs.
    /// </summary>
    public class SaveGameNpcDomain
    {
        // Original Gothic stores a fixed amount of AiVars: G1=50, G2=100.
        private const int _aiVarCountG1 = 50;
        private const int _aiVarCountG2 = 100;

        // States which don't continue after loading (upper case).
        private static readonly HashSet<string> _notContinuedStates = new() { "ZS_TALK" };

        // Overlays Gothic applies itself for a talent skill (OpenGothic: Npc::invalidateTalentOverlays). The talent is
        // the state, we derive the combat overlay from it when a weapon is drawn: they're written into saves only.
        private static readonly Regex _talentOverlayPattern =
            new("_(1HST[12]|2HST[12]|BOWT[12]|CBOWT[12]|ACROBATIC)\\.MDS$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Talent skill -> overlay suffix of the scheme (HUMANS_1HST1.MDS). Skill 1 and 2, acrobatics only 1.
        private static readonly (VmGothicEnums.Talent Talent, string Suffix, int MaxSkill)[] _talentOverlays =
        {
            (VmGothicEnums.Talent._1H, "_1HST", 2),
            (VmGothicEnums.Talent._2H, "_2HST", 2),
            (VmGothicEnums.Talent.Bow, "_BOWT", 2),
            (VmGothicEnums.Talent.Crossbow, "_CBOWT", 2),
            (VmGothicEnums.Talent.Acrobat, "_ACROBATIC", 1)
        };

        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly ContextGameVersionService _contextGameVersionService;
        [Inject] private readonly VmCacheService _vmCacheService;
        [Inject] private readonly VmService _vmService;
        [Inject] private readonly ResourceCacheService _resourceCacheService;
        [Inject] private readonly WayNetService _wayNetService;

        private readonly SaveGameInventoryDomain _inventoryDomain = new SaveGameInventoryDomain().Inject();

        private int AiVarCount => _contextGameVersionService.IsGothic1() ? _aiVarCountG1 : _aiVarCountG2;

        // Whether an overlay exists in the installation (e.g. no ORC_1HST1.MDS): Gothic only writes existing ones.
        private readonly Dictionary<string, bool> _isOverlayExisting = new(StringComparer.OrdinalIgnoreCase);


        /// <summary>
        /// Copy everything Daedalus changes at runtime into the VOB, which is written into the save game. The
        /// inventory follows in Gothic's layout (equipped items as item objects): saveScope undoes it after saving,
        /// without one (we leave the world) it stays until the next visit.
        /// </summary>
        public void FlushInstanceToVob(NpcContainer npc, [CanBeNull] GothicSaveLayoutScope saveScope)
        {
            if (npc.Instance == null || npc.Vob == null)
                return;

            npc.Vob.CopyStatsFromInstance(npc.Instance);
            FlushAiVars(npc);
            FlushScriptWaypoint(npc);

            if (saveScope != null)
            {
                saveScope.ConvertNpc(npc);
            }
            else
            {
                _inventoryDomain.ToGothicLayout(npc);
                AddTalentOverlays(npc);
            }
        }

        /// <summary>
        /// Gothic keeps the waypoint of the routine in every NPC (far ones too, they're placed there when loading).
        /// AiHandler sets it when a routine starts: NPCs which never ran their AI get the current routine's one.
        /// A monster without routine keeps its spot from Wld_InsertNpc, like in Gothic's saves (SPAWN_MOLERAT02_SPAWN01).
        /// </summary>
        private static void FlushScriptWaypoint(NpcContainer npc)
        {
            if (npc.Vob.Player || !string.IsNullOrEmpty(npc.Vob.ScriptWaypoint))
                return;

            var waypoint = npc.Props?.RoutineCurrent?.Waypoint;
            if (string.IsNullOrEmpty(waypoint))
                waypoint = npc.Instance.Wp;
            if (string.IsNullOrEmpty(waypoint))
                waypoint = npc.Props?.CurrentWayPoint?.Name ?? npc.Props?.CurrentFreePoint?.Name;
            if (!string.IsNullOrEmpty(waypoint))
                npc.Vob.ScriptWaypoint = waypoint;
        }

        /// <summary>
        /// G1's overlay list holds the overlays of the talent skills too (HUMANS_1HST1.MDS), before the script ones
        /// (SaveCompare dumps; their order among each other follows the scripts' Npc_SetTalentSkill calls, we write
        /// them by talent). G2 writes none (its skeletons apply them by script). We add them for the save. Returns the
        /// undo step.
        /// </summary>
        public Action AddTalentOverlays(NpcContainer npc)
        {
            var vob = npc.Vob;
            var scheme = GetSkeletonScheme(npc.Props?.MdsNameBase);
            if (vob == null || scheme == null || !_contextGameVersionService.SavesTalentOverlays)
                return () => { };

            var before = vob.Overlays;
            var scriptOverlays = before.Where(i => !_talentOverlayPattern.IsMatch(i)).ToList();
            var overlays = new List<string>();
            foreach (var (talent, suffix, maxSkill) in _talentOverlays)
            {
                if ((int)talent >= vob.TalentCount)
                    continue;

                var skill = Math.Min(vob.GetTalent((int)talent)?.Skill ?? 0, maxSkill);
                if (skill <= 0)
                    continue;

                var overlay = maxSkill == 1 ? $"{scheme}{suffix}.MDS" : $"{scheme}{suffix}{skill}.MDS";
                if (IsOverlayExisting(overlay))
                    overlays.Add(overlay);
            }

            overlays.AddRange(scriptOverlays);
            vob.Overlays = overlays;
            return () => vob.Overlays = before;
        }

        /// <summary>
        /// HUMANS.MDS -> HUMANS (OpenGothic: visualSkeletonScheme).
        /// </summary>
        [CanBeNull]
        private static string GetSkeletonScheme([CanBeNull] string mdsName)
        {
            if (string.IsNullOrEmpty(mdsName))
                return null;

            var dot = mdsName.LastIndexOf('.');
            return (dot < 0 ? mdsName : mdsName[..dot]).ToUpperInvariant();
        }

        private bool IsOverlayExisting(string overlay)
        {
            if (_isOverlayExisting.TryGetValue(overlay, out var isExisting))
                return isExisting;

            isExisting = _resourceCacheService.TryGetModelScript(overlay, false) != null;
            _isOverlayExisting[overlay] = isExisting;
            return isExisting;
        }

        /// <summary>
        /// A far NPC which was never inserted into the world around the hero (Gothic's spawn manager) is written
        /// without a position: loading places it at its routine's waypoint, like Gothic does. For us, that's an NPC
        /// whose body was never built. One we couldn't place when loading (or a corpse) keeps its position, it would
        /// be lost otherwise. One which has none is written like the others, with or without a waypoint (e.g. a
        /// skeleton in Gothic's own OLDWORLD saves).
        /// Like Gothic's never inserted NPCs (SaveCompare dumps, G1 and G2): no AI object, no current state, the next
        /// state (routine or start state) valid. Returns the undo step, null if nothing changed.
        /// </summary>
        [CanBeNull]
        public Action ToNeverInsertedLayout(NpcContainer npc)
        {
            var vob = npc.Vob;
            if (npc.Go != null || npc.Props == null || npc.Props.IsDead)
                return null;

            if (vob.Position != System.Numerics.Vector3.Zero && !HasSpawnPoint(npc))
                return null;

            var position = vob.Position;
            var ai = vob.Ai;
            var currentStateValid = vob.CurrentStateValid;
            var currentStateName = vob.CurrentStateName;
            var currentStateIndex = vob.CurrentStateIndex;
            var currentStateIsRoutine = vob.CurrentStateIsRoutine;
            var lastAiState = vob.LastAiState;
            var nextStateValid = vob.NextStateValid;
            var nextStateName = vob.NextStateName;
            var nextStateIsRoutine = vob.NextStateIsRoutine;

            vob.Position = System.Numerics.Vector3.Zero;
            vob.Ai = null;
            vob.CurrentStateValid = false;
            vob.CurrentStateName = string.Empty;
            vob.CurrentStateIndex = -1;
            vob.CurrentStateIsRoutine = false;
            vob.LastAiState = 0;
            SetNextStateOfNeverInserted(npc);

            return () =>
            {
                vob.Position = position;
                vob.Ai = ai;
                vob.CurrentStateValid = currentStateValid;
                vob.CurrentStateName = currentStateName;
                vob.CurrentStateIndex = currentStateIndex;
                vob.CurrentStateIsRoutine = currentStateIsRoutine;
                vob.LastAiState = lastAiState;
                vob.NextStateValid = nextStateValid;
                vob.NextStateName = nextStateName;
                vob.NextStateIsRoutine = nextStateIsRoutine;
            };
        }

        /// <summary>
        /// Whether loading finds a spot for an NPC without position: like NpcInitializerDomain.GetSpawnPoint(), the
        /// current routine's waypoint (misspelled ones: the previous routine's), without routine ScriptWaypoint.
        /// </summary>
        private bool HasSpawnPoint(NpcContainer npc)
        {
            var props = npc.Props;
            if (props.RoutineCurrent != null)
                return _wayNetService.GetWayNetPoint(props.RoutineCurrent.Waypoint) != null ||
                       _wayNetService.GetWayNetPoint(props.RoutinePrevious?.Waypoint) != null;

            var waypoint = npc.Vob.ScriptWaypoint;
            return !string.IsNullOrEmpty(waypoint) && _wayNetService.GetWayNetPoint(waypoint) != null;
        }

        /// <summary>
        /// Gothic's never inserted NPCs start with their routine's state (ZS_BOSS, a routine state) or, without
        /// routine, with their start state (ZS_MM_RTN_ROAM). A state read from a save is kept.
        /// </summary>
        private void SetNextStateOfNeverInserted(NpcContainer npc)
        {
            var vob = npc.Vob;
            vob.NextStateValid = true;
            if (!string.IsNullOrEmpty(vob.NextStateName))
                return;

            var routine = npc.Props.RoutineCurrent;
            var stateName = routine != null
                ? _gameStateService.GothicVm.GetSymbolByIndex(routine.Action)?.Name
                : vob.StartAiState;
            if (string.IsNullOrEmpty(stateName))
                return;

            vob.NextStateName = stateName;
            vob.NextStateIsRoutine = routine != null;
        }

        /// <summary>
        /// Like Gothic's save: attitudes as the value towards the hero (none set = the guild table), NPCs around the
        /// hero (near) or in the NPC list (far) with Gothic's visual/sleep/routine flags. Returns the undo step.
        /// Far NPCs come in two kinds (SaveCompare dumps, G1 and G2): never inserted (position 0, see
        /// ToNeverInsertedLayout) and removed again by the spawn manager (their last position).
        /// </summary>
        public Action ToGothicLayout(INpc vob, bool isNear, [CanBeNull] INpc hero)
        {
            var attitude = vob.Attitude;
            var attitudeTemp = vob.AttitudeTemp;
            var showVisual = vob.ShowVisual;
            var sleepMode = vob.SleepMode;
            var startNewRoutine = vob.StartNewRoutine;

            var effectiveAttitude = GetEffectiveAttitude(vob, hero);
            vob.Attitude = effectiveAttitude;
            vob.AttitudeTemp = attitudeTemp != (int)VmGothicEnums.Attitude.Null ? attitudeTemp : effectiveAttitude;

            // Values of Gothic's saves (SaveCompare dumps, G1 and G2):
            // near: visual false, sleep 1, new routine false; far never inserted: true, 0, true; far removed: false, 0,
            // false.
            var isNeverInserted = !isNear && vob.Position == System.Numerics.Vector3.Zero;
            vob.ShowVisual = isNeverInserted;
            vob.SleepMode = (byte)(isNear ? 1 : 0);
            vob.StartNewRoutine = isNeverInserted;

            return () =>
            {
                vob.Attitude = attitude;
                vob.AttitudeTemp = attitudeTemp;
                vob.ShowVisual = showVisual;
                vob.SleepMode = sleepMode;
                vob.StartNewRoutine = startNewRoutine;
            };
        }

        /// <summary>
        /// NpcHelperService.GetPermanentAttitude() towards the hero. The hero itself gets Gothic's neutral default.
        /// </summary>
        private int GetEffectiveAttitude(INpc vob, [CanBeNull] INpc hero)
        {
            if (vob.Attitude != (int)VmGothicEnums.Attitude.Null)
                return vob.Attitude;

            if (vob.Player || hero == null || !_gameStateService.HasGuildAttitudes(vob.Guild) ||
                !_gameStateService.HasGuildAttitudes(hero.Guild))
                return (int)VmGothicEnums.Attitude.Neutral;

            return _gameStateService.GetGuildAttitude(vob.Guild, hero.Guild);
        }

        /// <summary>
        /// NPCs from a save game still need their instance constructor (name, voice, visuals, damage aren't saved).
        /// The constructor also writes into the VOB (CreateInvItems, Npc_SetTalent*, attributes, the armor's
        /// protection), which would double inventories and reset progress. We keep the saved VOB values and copy them
        /// into the instance afterward.
        /// </summary>
        public void InitInstanceFromSave(NpcContainer npc, Action initInstance)
        {
            var vob = npc.Vob;
            var equippedNames = _inventoryDomain.ToRuntimeLayout(vob);

            var packed = vob.Packed.ToArray();
            var talents = ReadTalentsByType(vob);
            var attributes = vob.Attributes.ToArray();
            var protection = vob.Protection.ToArray();
            var level = vob.Level;
            var xp = vob.Xp;
            var xpNextLevel = vob.XpNextLevel;
            var lp = vob.Lp;
            // G1: the talent overlays in the list are derived from the talents again. G2's list has script ones only.
            var overlays = vob.Overlays
                .Where(i => !_contextGameVersionService.SavesTalentOverlays || !_talentOverlayPattern.IsMatch(i))
                .ToList();

            initInstance();
            npc.IsInstanceInitialized = true;

            for (var i = 0; i < packed.Length; i++)
                vob.SetPacked(i, packed[i]);
            ReleaseLootedFistModeWeapon(npc);
            vob.SetTalentsByType(talents);
            for (var i = 0; i < attributes.Length; i++)
                vob.SetAttribute(i, attributes[i]);
            for (var i = 0; i < protection.Length; i++)
                vob.SetProtection(i, protection[i]);
            vob.Level = level;
            vob.Xp = xp;
            vob.XpNextLevel = xpNextLevel;
            vob.Lp = lp;
            RestoreOverlays(npc, overlays);

            vob.CopyStatsToInstance(npc.Instance);
            RestoreAiVars(npc);

            // The constructor equipped its default items (EquipItem).
            RestoreEquipment(npc, equippedNames);

            // Npc_IsDead() checks the body state, which isn't part of a save game.
            if (npc.Instance.GetAttribute(NpcAttribute.HitPoints) <= 0)
                npc.Props.BodyState = VmGothicEnums.BodyState.BsDead;
            else
                ContinueSavedState(npc);
        }

        /// <summary>
        /// Original saves store unset talents as empty objects which keep their positions. Depending on the ZenKit
        /// version, they are skipped (the list shrinks) or come back as Type 0. We put every talent at index == type,
        /// like a new NPC has them (NpcProxy). Gaps are null.
        /// </summary>
        private ITalent[] ReadTalentsByType(INpc vob)
        {
            var saved = new List<ITalent>();
            for (var i = 0; i < vob.TalentCount; i++)
            {
                // Null for an empty talent with newer ZenKit versions (not annotated as nullable in all of them).
                var talent = vob.GetTalent(i);
                if (talent != null && talent.Type > 0)
                    saved.Add(new Talent { Type = talent.Type, Value = talent.Value, Skill = talent.Skill });
            }

            var count = Math.Max(_vmService.TalentsMax, vob.TalentCount);
            if (saved.Count > 0)
                count = Math.Max(count, saved.Max(i => i.Type) + 1);

            var talents = new ITalent[count];
            var hasDuplicate = false;
            foreach (var talent in saved)
            {
                hasDuplicate |= talents[talent.Type] != null;
                talents[talent.Type] = talent;
            }

            if (hasDuplicate)
                Logger.LogWarning($"[SaveGame] {vob.Name} has a talent type more than once. Keeping the last one.",
                    LogCat.Loading);

            return talents;
        }

        /// <summary>
        /// Like Gothic, an NPC continues a state started by AI_StartState (attacking, fleeing, unconscious, ...): it
        /// becomes the next state, which AiHandler starts first (from its start function). Afterward, the routine
        /// continues. Routine states aren't touched, the routine starts them anyway. A saved next state wins.
        /// </summary>
        private void ContinueSavedState(NpcContainer npc)
        {
            var vob = npc.Vob;
            if (vob.Player || vob.NextStateValid || !IsContinuedState(vob))
                return;

            // Symbol indices differ between installations (and script updates), names don't.
            var stateName = vob.CurrentStateName;
            var state = _gameStateService.GothicVm.GetSymbolByName(stateName);
            if (state == null)
            {
                Logger.LogWarning($"[SaveGame] State {stateName} of {vob.Name} doesn't exist in scripts. Starting " +
                                  "the routine instead.", LogCat.Loading);
                return;
            }

            vob.NextStateIndex = state.Index;
            vob.NextStateName = state.Name;
            vob.NextStateValid = true;
            vob.NextStateIsRoutine = false;
        }

        /// <summary>
        /// The current state was started by AI_StartState and continues after loading. Dialogs end with loading.
        /// </summary>
        private static bool IsContinuedState(INpc vob)
        {
            var stateName = vob.CurrentStateName;
            return vob.CurrentStateValid && !vob.CurrentStateIsRoutine && !string.IsNullOrEmpty(stateName) &&
                   !_notContinuedStates.Contains(stateName.ToUpperInvariant());
        }

        /// <summary>
        /// Once all NPCs of a restored world exist: the saved enemy (oCNpc enemy, see SaveGameWorldDomain) is a
        /// reference to the VOB of another NPC or the hero. ZenKit hands out another object for it than for the NPC
        /// lists, we therefore find the NPC by name and position. It's the target (Npc_GetTarget), and the enemy of
        /// a continued state (AI_Attack of e.g. ZS_MM_Attack needs it). A routine NPC finds its enemies itself.
        /// </summary>
        public void RestoreTargets(IReadOnlyCollection<NpcContainer> npcs)
        {
            // Never inserted NPCs (far, position 0) aren't in any fight and would share their key.
            var npcByVob = new Dictionary<(string, System.Numerics.Vector3), NpcContainer>();
            foreach (var npc in npcs)
            {
                if (npc.Vob != null && npc.Vob.Position != System.Numerics.Vector3.Zero)
                    npcByVob[(npc.Vob.Name, npc.Vob.Position)] = npc;
            }

            foreach (var npc in npcs)
            {
                var enemy = npc.Vob is { IsRestored: true } ? npc.Vob.Enemy : null;
                if (enemy == null || enemy.Position == System.Numerics.Vector3.Zero ||
                    !npcByVob.TryGetValue((enemy.Name, enemy.Position), out var target))
                    continue;

                npc.Props.TargetNpc = target.Instance;
                if (IsContinuedState(npc.Vob))
                    npc.Props.EnemyNpc = target.Instance;
            }
        }

        private void FlushAiVars(NpcContainer npc)
        {
            var aiVars = new int[AiVarCount];
            for (var i = 0; i < aiVars.Length; i++)
                aiVars[i] = npc.Instance.GetAiVar(i);

            npc.Vob.AiVars = aiVars;
        }

        private void RestoreAiVars(NpcContainer npc)
        {
            var aiVars = npc.Vob.AiVars;
            var count = Math.Min(aiVars.Length, AiVarCount);
            for (var i = 0; i < count; i++)
                npc.Instance.SetAiVar(i, aiVars[i]);
        }

        /// <summary>
        /// The constructor applied its overlays again (Mdl_ApplyOverlayMds). The saved list wins, without the talent
        /// overlays (derived from the talents). The animation system plays the last one.
        /// </summary>
        private static void RestoreOverlays(NpcContainer npc, List<string> overlays)
        {
            npc.Vob.Overlays = overlays;
            if (npc.Props == null)
                return;

            // We play one overlay: a script's talent overlay (G2 skeletons: HUMANS_SKELETON.MDS, HUMANS_1HST1.MDS, ...)
            // isn't the NPC's look.
            npc.Props.MdsNameOverlay = overlays.LastOrDefault(i => !_talentOverlayPattern.IsMatch(i)) ??
                                       overlays.LastOrDefault();
            npc.Props.MdsNameRoutineOverlay = npc.Props.MdsNameOverlay;
        }

        /// <summary>
        /// The constructor put a goblin's weapon into its hand again, but the saved inventory doesn't have it anymore.
        /// </summary>
        private void ReleaseLootedFistModeWeapon(NpcContainer npc)
        {
            if (!npc.HasFistModeWeapon())
                return;

            var slot = npc.Vob.FindSlot(Constants.SlotRightHand);
            var itemName = slot.Item.Instance;
            if (npc.Vob.Packed.Any(i => i.UnpackItems().Any(j => j.Name.EqualsIgnoreCase(itemName))))
                return;

            slot.Release();
            npc.Props.CurrentItem = -1;
        }

        private void RestoreEquipment(NpcContainer npc, List<string> equippedNames)
        {
            npc.Props.EquippedItems.Clear();
            foreach (var itemName in equippedNames)
            {
                var itemData = _vmCacheService.TryGetItemData(itemName);
                if (itemData == null)
                {
                    Logger.LogWarning($"[SaveGame] Equipped item {itemName} of {npc.Vob.Name} doesn't exist in " +
                                      "scripts. Skipping.", LogCat.Loading);
                    continue;
                }

                // A goblin only holds its weapon (Npc_SetToFightMode ran in the constructor). Gothic 1 marks it as
                // active too, our older saves had it equipped.
                if (npc.HasFistModeWeapon() && npc.Props.CurrentItem == itemData.Index)
                    continue;

                npc.Props.EquippedItems.Add(itemData);
            }
        }

        /// <summary>
        /// G1 (packed mode) writes the PhysicsEnabled bit, but the rigid body only if one exists. When reading, ZenKit
        /// expects a rigid body whenever the bit is set and reads garbage for every following field - a world save is
        /// unreadable then. new ZenKit.Vobs.Npc() has PhysicsEnabled=true, all VOBs from a .zen have false.
        /// We don't use the flag, therefore we always clear it.
        /// </summary>
        public void ClearPhysicsFlag(IEnumerable<IVirtualObject> vobs)
        {
            foreach (var vob in vobs)
            {
                if (vob == null)
                    continue;

                vob.PhysicsEnabled = false;
                ClearPhysicsFlag(vob.Children);
            }
        }
    }
}
