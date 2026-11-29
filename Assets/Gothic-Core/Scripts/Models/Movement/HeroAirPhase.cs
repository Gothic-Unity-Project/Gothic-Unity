namespace Gothic.Core.Models.Movement
{
    /// <summary>
    /// Where the hero is between the ground and the air (HeroFallService). Drives his body state (BS_JUMP, BS_FALL)
    /// and the jump and fall animations of the VR hero body. Visual and body state only - fall damage is decided once,
    /// at the landing, from the measured drop (HeroLanding), never from the phase.
    /// </summary>
    public enum HeroAirPhase
    {
        /// <summary>
        /// On the ground - or not tracked (swimming, climbing, lying, teleported).
        /// </summary>
        Grounded,

        /// <summary>
        /// Off the ground without a jump and not falling yet (a step down, a slope, a lift): nothing changes yet.
        /// </summary>
        Airborne,

        /// <summary>
        /// His own jump, from the take-off until the landing - unless he drops clearly below the take-off.
        /// </summary>
        Jumping,

        /// <summary>
        /// Falling: S_FALLDN, S_FALL once the drop is deeper than FALLDOWN_HEIGHT (HeroAirborneDomain.IsDeepFall).
        /// </summary>
        Falling
    }
}
