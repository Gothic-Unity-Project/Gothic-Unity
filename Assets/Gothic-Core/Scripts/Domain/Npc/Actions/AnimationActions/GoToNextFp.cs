using Gothic.Core.Models.Container;
using Gothic.Core.Models.Npc;

namespace Gothic.Core.Domain.Npc.Actions.AnimationActions
{
    public class GoToNextFp : GoToFp
    {
        public GoToNextFp(AnimationAction action, NpcContainer npcContainer) : base(action, npcContainer)
        {
        }

        protected override NpcGoToHint GoToHint => NpcGoToHint.NextFp;

        /// <summary>
        /// Like the engine (GT_NextFp, clearGoTo): a blocked walk to the next free point ends - the state picks again.
        /// </summary>
        protected override void OnBlockedByObstacle()
        {
            StopWalk();
            IsFinishedFlag = true;
        }
    }
}
