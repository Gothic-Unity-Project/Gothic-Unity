namespace Gothic.Core.Models.Movement
{
    /// <summary>
    /// What changed in a body's slide this frame (SlopeSlideDomain.Tick).
    /// </summary>
    public enum SlopeSlideEvent
    {
        None,

        /// <summary>
        /// Steeper than SLIDE_ANGLE long enough: the slide begins (S_SLIDE / S_SLIDEB).
        /// </summary>
        Started,

        /// <summary>
        /// Walkable ground again: he stands (OpenGothic: back to Run, the speed is dropped).
        /// </summary>
        Stopped,

        /// <summary>
        /// No ground under the feet anymore (off an edge): a normal fall takes over.
        /// </summary>
        LostGround,

        /// <summary>
        /// Held at the slope (a wall, a rock, a crevice): he stands where he is, no new slide until he moved away.
        /// </summary>
        Blocked
    }
}
