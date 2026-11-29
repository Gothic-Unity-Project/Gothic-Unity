namespace Gothic.Core.Models.Movement
{
    /// <summary>
    /// What one measurement changed (HeroAirborneDomain.Tick). At most one per frame.
    /// </summary>
    public enum HeroAirEvent
    {
        None,
        JumpStarted,
        FallStarted,

        /// <summary>
        /// The drop got deeper than NpcFallDomain.LyingFallHeight: he falls flat (S_FALL, S_FALLB backwards) and will
        /// land lying. Only the pose - no damage, that's decided at the landing.
        /// </summary>
        LyingFallStarted,

        /// <summary>
        /// A jump or fall ended on the ground - see HeroLanding. Stepping off a small edge ends without one.
        /// </summary>
        Landed,

        /// <summary>
        /// The feet moved further in one frame than falling or jumping can: a teleport nobody announced. Reset.
        /// </summary>
        TeleportDetected
    }
}
