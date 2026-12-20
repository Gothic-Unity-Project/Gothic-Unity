using System;
using Gothic.Core.Models.Container;

namespace Gothic.Core.Domain.Npc.Actions.AnimationActions
{
    /// <summary>
    /// The NPC's turn in a trialogue comes when the one before it is done (reached its TrialogueHold).
    /// </summary>
    public class TrialogueWait : AbstractAnimationAction
    {
        private readonly TrialogueHold _previous;
        private readonly Func<bool> _isOver;

        public TrialogueWait(NpcContainer npcContainer, TrialogueHold previous, Func<bool> isOver)
            : base(new AnimationAction(), npcContainer)
        {
            _previous = previous;
            _isOver = isOver;
        }

        public override void Start()
        {
        }

        public override bool IsFinished()
        {
            return HasEnded;
        }

        public override bool HasEnded => _previous.IsReached || _isOver();
    }
}
