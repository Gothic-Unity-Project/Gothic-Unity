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
    /// Like LeGo's copy, the last speaker goes on being "self" when the script continues in a choice's function.
    /// Whoever says a line is looked at by the others (OnLineStarted).
    ///
    /// Owned by DialogService. A trialogue goes over several choices - it ends with TRIA_Finish or with the dialog.
    /// </summary>
    public class TrialogueDomain
    {
        [Inject] private readonly GameStateService _gameStateService;

        private sealed class Session
        {
            public bool IsOver;
            // The dialog partner and the invited ones.
            public List<NpcContainer> Members;
        }

        private readonly List<NpcContainer> _invited = new();
        // The script is in the middle of it.
        private Session _session;
        // Its lines are being said - longer than _session: TRIA_Finish comes when the last ones are only queued.
        private Session _playing;
        private NpcContainer _partner;
        private NpcContainer _speaker;
        // Who spoke last when the script function ended.
        private NpcContainer _lastSpeaker;

        public bool IsRunning => _session != null;

        /// <summary>
        /// Its lines are being said - also after TRIA_Finish, until the last one is over.
        /// </summary>
        public bool IsPlaying => _playing != null;

        public bool IsMember(NpcContainer npc)
        {
            return _playing != null && _playing.Members.Contains(npc);
        }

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
            var partner = (_gameStateService.GothicVm.GlobalSelf as NpcInstance)?.GetUserData();
            if (IsRunning || partner == null)
            {
                Logger.LogWarning($"[Trialogue] Not started - running: {IsRunning}, partner: {partner != null}",
                    LogCat.Dialog);
                return;
            }

            _partner = partner;
            _speaker = _partner;
            _lastSpeaker = _partner;
            _invited.Remove(_partner);
            _session = new Session { Members = new List<NpcContainer>(_invited) { _partner } };
            _playing = _session;

            // Resolved when used: NpcAiService needs the dialogs itself.
            var npcAi = ReflexProjectInstaller.DIContainer.Resolve<NpcAiService>();
            var hero = (NpcInstance)_gameStateService.GothicVm.GlobalHero;
            var heroHead = hero.GetUserData()?.PrefabProps?.Head;
            if (HasHeadHandler(_partner))
                _partner.PrefabProps.AnimationHeadHandler.StartTrialogueLookAt(heroHead);
            foreach (var npc in _invited)
            {
                npcAi.ExtNpcClearAiQueue(npc.Instance);
                if (HasHeadHandler(npc))
                    npc.PrefabProps.AnimationHeadHandler.StartTrialogueLookAt(isTurning ? heroHead : null);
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
            Enqueue(_partner, new RunCallback(_partner, () => End(session)));
            Reset();
        }

        /// <summary>
        /// The script function is done: the dialog partner's queue goes on (choices, next info) after the last line.
        /// </summary>
        public void ReturnToPartner()
        {
            if (!IsRunning)
                return;

            _lastSpeaker = _speaker;
            PassOn(_partner);
        }

        /// <summary>
        /// The next script function (a choice) starts: whoever spoke last is "self" again - Jorn's goodbye
        /// after "I go with Jorn" has no TRIA_Next of its own.
        /// </summary>
        public void ReturnToLastSpeaker()
        {
            // A dead one never gets to his lines, the dialog would wait for him forever.
            if (IsRunning && _lastSpeaker != _partner && !_lastSpeaker.Props.IsDead)
                Next(_lastSpeaker.Instance);
        }

        /// <summary>
        /// A line starts: the others look at the one who talks. He keeps looking at whom he listened to before, or whom
        /// the script turned him to - to another NPC with his body, too.
        /// </summary>
        public void OnLineStarted(NpcContainer speaker, bool isHeroSpeaking)
        {
            if (_playing == null || !_playing.Members.Contains(speaker))
                return;

            var hero = ((NpcInstance)_gameStateService.GothicVm.GlobalHero).GetUserData();
            var talking = isHeroSpeaking ? hero : speaker;
            foreach (var member in _playing.Members)
            {
                if (member != talking && HasHeadHandler(member))
                    member.PrefabProps.AnimationHeadHandler.ChangeDialogLookAt(talking.PrefabProps?.Head);
            }

            if (!isHeroSpeaking && HasHeadHandler(speaker))
                speaker.PrefabProps.AnimationHeadHandler.TurnBodyInTrialogue(hero.PrefabProps.Head);
        }

        /// <summary>
        /// The dialog was closed in the middle: nobody waits any more.
        /// </summary>
        public void Abort()
        {
            if (_playing == null)
                return;

            Logger.Log("[Trialogue] The dialog ended in the middle of it.", LogCat.Dialog);
            End(_playing);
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
            return _playing?.Members.Find(npc => npc.Props.CurrentAction is Output);
        }

        private void PassOn(NpcContainer next)
        {
            if (next == _speaker)
                return;

            var hold = Hold(_speaker);
            var session = _session;
            Enqueue(next, new TrialogueWait(next, hold, () => session.IsOver));
            _speaker = next;
        }

        /// <summary>
        /// Everything is said: nobody waits any more, and everybody looks where he wants again.
        /// </summary>
        private void End(Session session)
        {
            session.IsOver = true;
            if (_playing != session)
                return;

            foreach (var member in session.Members)
            {
                if (HasHeadHandler(member))
                    member.PrefabProps.AnimationHeadHandler.StopTrialogueLookAt();
            }
            _playing = null;
        }

        /// <summary>
        /// False for a model without one, or if the NPC isn't in the world any more.
        /// </summary>
        private static bool HasHeadHandler(NpcContainer npc)
        {
            return npc.PrefabProps != null && npc.PrefabProps.AnimationHeadHandler != null;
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
            _lastSpeaker = null;
            _invited.Clear();
        }

        private static string GetName(NpcContainer npc)
        {
            return npc.Instance.GetName(NpcNameSlot.Slot0);
        }
    }
}
