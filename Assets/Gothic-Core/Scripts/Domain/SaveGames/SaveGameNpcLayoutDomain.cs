using System;
using Gothic.Core.Creator;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services;
using JetBrains.Annotations;
using Reflex.Attributes;
using ZenKit.Vobs;

namespace Gothic.Core.Domain.SaveGames
{
    /// <summary>
    /// Gothic's save layout of NPCs around the hero (near) and in the NPC list (far): attitudes, visual, sleep and
    /// routine flags, and no position for NPCs which were never inserted. Every conversion returns its undo step.
    /// </summary>
    public class SaveGameNpcLayoutDomain
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly WayNetService _wayNetService;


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
        public Action ToGothicLayout(INpc vob, bool isNear, int? heroGuild)
        {
            var attitude = vob.Attitude;
            var attitudeTemp = vob.AttitudeTemp;
            var showVisual = vob.ShowVisual;
            var sleepMode = vob.SleepMode;
            var startNewRoutine = vob.StartNewRoutine;

            var effectiveAttitude = GetEffectiveAttitude(vob, heroGuild);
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
        private int GetEffectiveAttitude(INpc vob, int? heroGuild)
        {
            if (vob.Attitude != (int)VmGothicEnums.Attitude.Null)
                return vob.Attitude;

            if (vob.Player || heroGuild == null || !_gameStateService.HasGuildAttitudes(vob.Guild) ||
                !_gameStateService.HasGuildAttitudes(heroGuild.Value))
                return (int)VmGothicEnums.Attitude.Neutral;

            return _gameStateService.GetGuildAttitude(vob.Guild, heroGuild.Value);
        }
    }
}
