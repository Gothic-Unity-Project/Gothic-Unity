using System.Collections.Generic;
using Gothic.Core.Domain.Npc.Actions.AnimationActions;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Services;
using Gothic.Core.Services.Npc;
using Reflex.Attributes;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Npc
{
    /// <summary>
    /// LeGo's trialogues: a dialog in which more than one NPC talks to the hero (TRIA_Invite, TRIA_Start, TRIA_Next,
    /// TRIA_Finish). LeGo turns the dialog partner into the next speaker by copying the other NPC's memory over it. Here
    /// "self" is the next speaker while the script queues its lines, and the NPCs wait for each other: the one who is done
    /// holds (TrialogueHold), the next one starts when it got there (TrialogueWait).
    ///
    /// Owned by DialogService. A trialogue goes over several choices - it ends with TRIA_Finish or with the dialog.
    /// </summary>
    public class TrialogueDomain
    {
        [Inject] private readonly GameStateService _gameStateService;

        private sealed class Session
        {
            public bool IsOver;
        }

        private readonly List<NpcContainer> _invited = new();
        private Session _session;
        private NpcContainer _partner;
        private NpcContainer _speaker;

        public bool IsRunning => _session != null;

        public void Invite(NpcInstance npc)
        {
            var container = npc?.GetUserData();
            if (IsRunning || container == null || container.Instance.IsHero(_gameStateService.GothicVm) ||
                _invited.Contains(container))
                return;
            _invited.Add(container);
        }

        /// <param name="isTurning">The invited NPCs turn to the hero.</param>
        public void Start(bool isTurning)
        {
            _partner = (_gameStateService.GothicVm.GlobalSelf as NpcInstance)?.GetUserData();
            if (IsRunning || _partner == null)
            {
                Logger.LogWarning($"[Trialogue] Not started - running: {IsRunning}, partner: {_partner != null}",
                    LogCat.Dialog);
                return;
            }

            _session = new Session();
            _speaker = _partner;
            _invited.Remove(_partner);

            // Resolved when used: NpcAiService needs the dialogs itself.
            var npcAi = ReflexProjectInstaller.DIContainer.Resolve<NpcAiService>();
            var hero = (NpcInstance)_gameStateService.GothicVm.GlobalHero;
            foreach (var npc in _invited)
            {
                npcAi.ExtNpcClearAiQueue(npc.Instance);
                npcAi.ExtAiStandUp(npc.Instance);
                if (npc.Vob.FightMode != 0)
                    npcAi.ExtAiUndrawWeapon(npc.Instance);
                if (isTurning)
                    npcAi.ExtAiTurnToNpc(npc.Instance, hero);
                Hold(npc);
            }
            Logger.Log($"[Trialogue] {GetName(_partner)} and {_invited.Count} more talk to the hero.", LogCat.Dialog);
        }

        /// <summary>
        /// This NPC says the next lines.
        /// </summary>
        public void Next(NpcInstance npc)
        {
            var container = npc?.GetUserData();
            if (!IsRunning || container == null)
            {
                Logger.LogWarning($"[Trialogue] TRIA_Next without a running trialogue or NPC ({IsRunning}).",
                    LogCat.Dialog);
                return;
            }

            PassOn(container);
            _gameStateService.GothicVm.GlobalSelf = container.Instance;
        }

        /// <summary>
        /// The last lines are queued: the dialog partner is "self" again, the others go back to their routines once
        /// everything is said.
        /// </summary>
        public void Finish()
        {
            if (!IsRunning)
                return;

            PassOn(_partner);
            _gameStateService.GothicVm.GlobalSelf = _partner.Instance;

            var session = _session;
            Enqueue(_partner, new RunCallback(_partner, () => session.IsOver = true));
            Reset();
        }

        /// <summary>
        /// The script function is done: the dialog partner's queue goes on (choices, next info) after the last line.
        /// </summary>
        public void ReturnToPartner()
        {
            if (IsRunning)
                PassOn(_partner);
        }

        /// <summary>
        /// The dialog was closed in the middle: nobody waits any more.
        /// </summary>
        public void Abort()
        {
            if (!IsRunning)
                return;

            Logger.Log("[Trialogue] The dialog ended in the middle of it.", LogCat.Dialog);
            _session.IsOver = true;
            Reset();
        }

        /// <summary>
        /// Something that has to happen between two lines (the camera), whoever talks.
        /// </summary>
        public void RunAfterLastLine(System.Action callback)
        {
            if (IsRunning)
                Enqueue(_speaker, new RunCallback(_speaker, callback));
        }

        /// <summary>
        /// The one talking right now. Null if there is none.
        /// </summary>
        public NpcContainer GetTalking()
        {
            if (!IsRunning)
                return null;
            if (_partner.Props.CurrentAction is Output)
                return _partner;
            return _invited.Find(npc => npc.Props.CurrentAction is Output);
        }

        private void PassOn(NpcContainer next)
        {
            if (next == _speaker)
                return;

            // The dialog partner looks at whom he hands over to, also when he answers him - not at the hero all the time.
            if (_speaker == _partner)
                Enqueue(_partner, new RunCallback(_partner, () => LookAt(_partner, next)));

            var hold = Hold(_speaker);
            var session = _session;
            Enqueue(next, new TrialogueWait(next, hold, () => session.IsOver));
            _speaker = next;
        }

        private static void LookAt(NpcContainer npc, NpcContainer target)
        {
            if (npc?.PrefabProps?.AnimationHeadHandler != null && target.PrefabProps?.Head != null)
                npc.PrefabProps.AnimationHeadHandler.ChangeDialogLookAt(target.PrefabProps.Head);
        }

        private TrialogueHold Hold(NpcContainer npc)
        {
            var session = _session;
            var hold = new TrialogueHold(npc, () => session.IsOver);
            Enqueue(npc, hold);
            return hold;
        }

        private static void Enqueue(NpcContainer npc, AbstractAnimationAction action)
        {
            npc.Props.AnimationQueue.Enqueue(action);
        }

        private void Reset()
        {
            _session = null;
            _partner = null;
            _speaker = null;
            _invited.Clear();
        }

        private static string GetName(NpcContainer npc)
        {
            return npc.Instance.GetName(NpcNameSlot.Slot0);
        }
    }
}
