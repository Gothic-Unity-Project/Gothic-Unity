using System;
using Gothic.Core.Models.Container;

namespace Gothic.Core.Domain.Npc.Actions.AnimationActions
{
    /// <summary>
    /// The NPC has said its part of a trialogue and stands there until it is spoken to again (something is queued) or the
    /// trialogue is over - its daily routine would walk it out of the scene.
    /// </summary>
    public class TrialogueHold : AbstractAnimationAction
    {
        private readonly Func<bool> _isOver;

        /// <summary>
        /// Everything the NPC had to do before is done: the next one may talk.
        /// </summary>
        public bool IsReached { get; private set; }

        public TrialogueHold(NpcContainer npcContainer, Func<bool> isOver) : base(new AnimationAction(), npcContainer)
        {
            _isOver = isOver;
        }

        public override void Start()
        {
            IsReached = true;
        }

        public override bool IsFinished()
        {
            return HasEnded;
        }

        public override bool HasEnded => IsReached && (Props.AnimationQueue.Count > 0 || _isOver());
    }
}
