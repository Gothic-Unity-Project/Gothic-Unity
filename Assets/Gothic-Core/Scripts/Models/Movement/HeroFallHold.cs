namespace Gothic.Core.Models.Movement
{
    /// <summary>
    /// Why HeroFallService doesn't track the hero's jumps and falls right now (no phase, no damage). Logged when it
    /// changes - compared every frame, so no string per frame.
    /// </summary>
    public enum HeroFallHold
    {
        /// <summary>
        /// Tracked.
        /// </summary>
        None,

        /// <summary>
        /// Just after a world load or a loaded game - objects under the spawn point may still be loading.
        /// </summary>
        WorldLoading,

        /// <summary>
        /// A hand holds a ladder or a ledge.
        /// </summary>
        Climbing,

        /// <summary>
        /// Transformed into a monster (spell) - the transformation falls itself.
        /// </summary>
        Transformed,

        /// <summary>
        /// No gravity (swimming, diving).
        /// </summary>
        NoGravity,

        /// <summary>
        /// The water level isn't normal (wading, swimming, diving).
        /// </summary>
        InWater,

        /// <summary>
        /// The hero's body state is no movement state (BodyStateExtension): mobs, sitting, lying, down, ...
        /// </summary>
        BodyState,

        /// <summary>
        /// The player was teleported - a new fall starts at the target.
        /// </summary>
        Teleported
    }
}
