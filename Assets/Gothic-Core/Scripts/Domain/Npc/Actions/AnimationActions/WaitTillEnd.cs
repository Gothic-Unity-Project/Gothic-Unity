using System.Linq;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Npc.Actions.AnimationActions
{
    /// <summary>
    /// AI_WaitTillEnd(self, other): self waits until other has done everything it was given up to now - its running
    /// action and the ones queued behind it. What other gets later doesn't count.
    ///
    /// "Up to now" is when the script calls it, not when self gets to the wait: by then other's queue holds the rest
    /// of the scene too, its own waits for self among them - both waited for each other (The Chronicles of Myrtana
    /// 2.0's Q108 meeting of Kurt and Jorn stood after the first line). Taken at the call, a wait only points at
    /// something queued before it, so waits can't go round in a circle, and lines with waits between them are said one
    /// after the other, as the script lists them.
    ///
    /// The VR hero's queue is only played while DialogService runs it (a mob's dialog): outside of that, what a scene
    /// queues on him (turns, waits, his lines to himself) is never done, and a wait for him or for one who waits for him
    /// stood 30 s. Then there is nothing of him to wait for - the player moves him.
    ///
    /// A line the hero says to himself is in no queue (HeroMonologueDomain): who waits for the hero waits for that line
    /// too, when it was said before the call (the Q108 meeting starts with the hero's line, Jorn answers it).
    /// </summary>
    public class WaitTillEnd : AbstractAnimationAction
    {
        // Other's AI can stand still (out of reach, culled) - the waiting NPC must not hang in it forever.
        private const float _maxWaitSeconds = 30f;

        [Inject] private readonly DialogService _dialogService;

        private readonly NpcContainer _other;
        private readonly AbstractAnimationAction _lastOfOther;
        private readonly bool _isOtherHero;
        private readonly bool _isAfterHeroLine;
        private float _waitedSeconds;

        /// <summary>
        /// Created when the script calls AI_WaitTillEnd: what other was given up to now is noted here.
        /// </summary>
        public WaitTillEnd(AnimationAction action, NpcContainer npcContainer, NpcContainer other)
            : base(action, npcContainer)
        {
            _other = other;
            var otherProps = other.Props;
            _lastOfOther = otherProps?.AnimationQueue.LastOrDefault() ?? otherProps?.CurrentAction;
            _isOtherHero = other.Instance.IsHero(GameStateService.GothicVm);
            _isAfterHeroLine = _isOtherHero && _dialogService.IsHeroInMonologue;
        }

        public override void Start()
        {
        }

        public override bool IsFinished()
        {
            // Nothing runs on other (the VR hero outside a run of his queue; an NPC whose AI hasn't started): nothing
            // to wait for. DoM's Diego waited for the hero forever.
            var otherProps = _other.Props;
            var isHeroQueueIdle = _isOtherHero && !_dialogService.IsHeroQueueRunning;
            var isHeroTalking = _isAfterHeroLine && _dialogService.IsHeroInMonologue;
            if (!isHeroTalking && (isHeroQueueIdle || otherProps?.CurrentAction == null || _lastOfOther == null))
            {
                IsFinishedFlag = true;
                return true;
            }

            _waitedSeconds += Time.deltaTime;
            if (_waitedSeconds > _maxWaitSeconds)
            {
                Logger.LogWarning($"[NpcAi] AI_WaitTillEnd: {NpcInstance.GetName(NpcNameSlot.Slot0)} waited " +
                                  $"{_maxWaitSeconds} s for {_other.Instance.GetName(NpcNameSlot.Slot0)} - goes on.",
                    LogCat.Ai);
                IsFinishedFlag = true;
                return true;
            }

            if (isHeroTalking || otherProps.AnimationQueue.Contains(_lastOfOther))
                return false;

            // Kept, so an NPC waiting for this one (trialogues chain them) sees the end too.
            IsFinishedFlag = otherProps.CurrentAction != _lastOfOther || _lastOfOther.HasEnded;
            return IsFinishedFlag;
        }
    }
}
