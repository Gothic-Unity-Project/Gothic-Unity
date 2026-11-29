using Gothic.Core.Models.Vm;

namespace Gothic.Core.Extensions
{
    /// <summary>
    /// The hero's movement body states, one list for all who write them - each writer only overwrites these, so the
    /// others' states (swimming, lying, sitting, unconscious, ...) stay:
    /// - VRHeroMovement: BS_STAND / BS_WALK / BS_RUN / BS_SNEAK (IsLocomotion) from the rig's movement.
    /// - HeroFallService: BS_JUMP / BS_FALL (IsAirborne) over the locomotion states, back to BS_STAND at the landing.
    /// - VRSwimDive: BS_SWIM / BS_DIVE over locomotion and airborne states (falling into water swims).
    /// </summary>
    public static class BodyStateExtension
    {
        /// <summary>
        /// Standing, walking, running or sneaking on the ground - also with a weapon drawn (Gothic keeps these then).
        /// </summary>
        public static bool IsLocomotion(this VmGothicEnums.BodyState bodyState)
        {
            return bodyState is VmGothicEnums.BodyState.BsStand or VmGothicEnums.BodyState.BsWalk
                or VmGothicEnums.BodyState.BsRun or VmGothicEnums.BodyState.BsSneak;
        }

        /// <summary>
        /// Jumping or falling (HeroFallService).
        /// </summary>
        public static bool IsAirborne(this VmGothicEnums.BodyState bodyState)
        {
            return bodyState is VmGothicEnums.BodyState.BsJump or VmGothicEnums.BodyState.BsFall;
        }
    }
}
