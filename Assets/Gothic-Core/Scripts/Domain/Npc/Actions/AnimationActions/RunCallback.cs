using System;
using Gothic.Core.Models.Container;

namespace Gothic.Core.Domain.Npc.Actions.AnimationActions
{
    /// <summary>
    /// Runs something once it is its turn in the NPC's queue (LeGo's AI_Function: a script function between two lines).
    /// </summary>
    public class RunCallback : AbstractAnimationAction
    {
        private readonly Action _callback;

        public RunCallback(NpcContainer npcContainer, Action callback) : base(new AnimationAction(), npcContainer)
        {
            _callback = callback;
        }

        public override void Start()
        {
            IsFinishedFlag = true;
            _callback();
        }
    }
}
