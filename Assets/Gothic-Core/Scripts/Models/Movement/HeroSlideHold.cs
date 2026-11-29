namespace Gothic.Core.Models.Movement
{
    /// <summary>
    /// Why HeroSlideService doesn't check the hero for a slide right now (no slide, the jump allowed). An enum, not a
    /// string: it's decided every frame.
    /// </summary>
    public enum HeroSlideHold
    {
        /// <summary>
        /// Checked.
        /// </summary>
        None,

        /// <summary>
        /// A hand holds a ladder or a ledge.
        /// </summary>
        Climbing,

        /// <summary>
        /// Transformed into a monster: the puppet stands on any slope.
        /// </summary>
        Transformed,

        /// <summary>
        /// Swimming or diving.
        /// </summary>
        NoGravity,

        /// <summary>
        /// His own jump runs.
        /// </summary>
        Jumping,

        /// <summary>
        /// In the air without his own jump (HeroFallService's phase isn't Grounded): the fall lands first.
        /// </summary>
        Airborne,

        /// <summary>
        /// Lying after a fall flat until he stood up.
        /// </summary>
        LyingAfterFall,

        /// <summary>
        /// Wading or deeper in water.
        /// </summary>
        InWater,

        /// <summary>
        /// A body state other than stand, walk, run or sneak (fighting, sitting, a mob, casting...).
        /// </summary>
        Busy,

        /// <summary>
        /// Teleported this frame.
        /// </summary>
        Teleported,

        /// <summary>
        /// No hero (or his properties) right now - a slide running ends.
        /// </summary>
        NoHero
    }
}
