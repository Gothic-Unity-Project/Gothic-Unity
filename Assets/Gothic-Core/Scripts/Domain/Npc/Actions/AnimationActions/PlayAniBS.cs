using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;

namespace Gothic.Core.Domain.Npc.Actions.AnimationActions
{
    public class PlayAniBs : PlayAni
    {
        private VmGothicEnums.BodyState _bodyState => (VmGothicEnums.BodyState)Action.Int0;


        public PlayAniBs(AnimationAction action, NpcContainer npcContainer) : base(action, npcContainer)
        {
        }

        public override void Start()
        {
            base.Start();
            Props.BodyState = _bodyState;
            Props.SeatedPoseAnimation = _bodyState == VmGothicEnums.BodyState.BsSit ? GetPose() : null;
        }

        /// <summary>
        /// T_STAND_2_LEAN goes on with S_LEAN, a loop is its own pose.
        /// </summary>
        private string GetPose()
        {
            var next = AnimationService.GetTrack(Action.String0, Props.MdsNameBase, Props.MdsNameOverlay)?.NextAni;
            return string.IsNullOrEmpty(next) ? Action.String0 : next;
        }
    }
}
