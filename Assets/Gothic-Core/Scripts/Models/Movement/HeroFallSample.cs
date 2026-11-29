namespace Gothic.Core.Models.Movement
{
    /// <summary>
    /// One frame's measurement of the player's body for HeroFallService.Tick, given by the platform (VR: the rig port
    /// IVrRig, with its grounded grace time). Platform-neutral: the rules don't know where it comes from.
    /// </summary>
    public readonly struct HeroFallSample
    {
        /// <summary>
        /// Height of the feet (world y in m).
        /// </summary>
        public readonly float FeetY;

        /// <summary>
        /// On the ground - with the platform's grace time against one-frame flickers on slopes and stairs.
        /// </summary>
        public readonly bool IsGrounded;

        /// <summary>
        /// The player's own jump runs (take-off until landing).
        /// </summary>
        public readonly bool IsJumping;

        /// <summary>
        /// A hand holds a ladder or a ledge: no fall, the fall measured so far is dropped.
        /// </summary>
        public readonly bool IsClimbing;

        /// <summary>
        /// The hero is transformed into a monster (spell): the transformation plays its own fall, no hero fall.
        /// </summary>
        public readonly bool IsTransformed;

        /// <summary>
        /// m/s^2. 0 = no gravity (swimming, diving): nothing falls.
        /// </summary>
        public readonly float Gravity;

        /// <summary>
        /// Terminal fall speed in m/s - a larger step per frame is a teleport.
        /// </summary>
        public readonly float MaxFallSpeed;

        public readonly float DeltaTime;

        public HeroFallSample(float feetY, bool isGrounded, bool isJumping, bool isClimbing, bool isTransformed,
            float gravity, float maxFallSpeed, float deltaTime)
        {
            FeetY = feetY;
            IsGrounded = isGrounded;
            IsJumping = isJumping;
            IsClimbing = isClimbing;
            IsTransformed = isTransformed;
            Gravity = gravity;
            MaxFallSpeed = maxFallSpeed;
            DeltaTime = deltaTime;
        }
    }
}
