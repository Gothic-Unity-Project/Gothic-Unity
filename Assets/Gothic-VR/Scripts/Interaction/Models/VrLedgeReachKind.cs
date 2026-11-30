namespace Gothic.VR.Interaction.Models
{
    /// <summary>
    /// How far the hands reach ledges right now (VrLedgeReachMode, Docs/ledge-climbing.md).
    /// </summary>
    public enum VrLedgeReachKind
    {
        /// <summary>
        /// On the ground, a step down, or falling with the Immersion option ledgeGrabFalling: a hand grips lips it
        /// touches.
        /// </summary>
        Normal,

        /// <summary>
        /// The hero's jump and shortly after its landing: a hand grips lips further away, the grip pulls the body up.
        /// </summary>
        Jump,

        /// <summary>
        /// Falling: no ledge can be grabbed, like in Gothic.
        /// </summary>
        Blocked
    }
}
