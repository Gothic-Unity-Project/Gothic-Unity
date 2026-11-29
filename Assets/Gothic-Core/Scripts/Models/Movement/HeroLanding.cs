namespace Gothic.Core.Models.Movement
{
    /// <summary>
    /// The end of a jump or fall of the hero (HeroAirborneDomain): how deep he dropped and how he lands. The pose
    /// (IsLying, IsBackwards) and the damage are separate: the damage comes from Height alone, at the landing
    /// (NpcFallDomain.GetFallDamage: 0 within FALLDOWN_HEIGHT) - a lying landing from 3 m costs nothing.
    /// </summary>
    public readonly struct HeroLanding
    {
        /// <summary>
        /// Drop in m from the highest point of the airborne phase down to the landing point. A jump on flat ground is
        /// only its own small height. Measured from positions, not from the speed: the rig's terminal velocity would
        /// cap a speed based height at ~20 m.
        /// </summary>
        public readonly float Height;

        /// <summary>
        /// The phase was the hero's own jump and he never dropped clearly below the take-off (T_JUMP_2_STAND).
        /// </summary>
        public readonly bool IsJump;

        /// <summary>
        /// He fell flat (deeper than NpcFallDomain.LyingFallHeight): lands lying (HeroFallPose.Landing), lies a moment
        /// and gets up, walking locked meanwhile. Only the pose, not the damage.
        /// </summary>
        public readonly bool IsLying;

        /// <summary>
        /// Lying on his back (HeroFallPose.Back): he went over the edge backwards. Otherwise on his face.
        /// </summary>
        public readonly bool IsBackwards;

        public HeroLanding(float height, bool isJump, bool isLying, bool isBackwards)
        {
            Height = height;
            IsJump = isJump;
            IsLying = isLying;
            IsBackwards = isBackwards;
        }

        public HeroFallPose Pose => HeroFallPose.Get(IsBackwards);
    }
}
