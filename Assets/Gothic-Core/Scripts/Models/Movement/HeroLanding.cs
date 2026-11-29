namespace Gothic.Core.Models.Movement
{
    /// <summary>
    /// The end of a jump or fall of the hero (HeroAirborneDomain): how deep he dropped and how he lands.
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
        /// Deeper than the guild's FALLDOWN_HEIGHT: he lands lying (T_FALL_2_FALLEN) and gets up. Only the landing
        /// animation - the damage is NpcFallDomain.GetFallDamage of Height (0 within FALLDOWN_HEIGHT, PROT_FALL off).
        /// </summary>
        public readonly bool IsDeep;

        public HeroLanding(float height, bool isJump, bool isDeep)
        {
            Height = height;
            IsJump = isJump;
            IsDeep = isDeep;
        }
    }
}
