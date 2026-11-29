using UnityEngine;

namespace Gothic.Core.Models.Movement
{
    /// <summary>
    /// One frame's measurement of the player's body for HeroBodyService.Tick (his falls and his slides), given by the
    /// platform (VR: the rig port IVrRig, with its grounded grace time). Platform-neutral: the rules don't know where
    /// it comes from.
    /// </summary>
    public readonly struct HeroBodySample
    {
        /// <summary>
        /// Position of the feet (world, m).
        /// </summary>
        public readonly Vector3 FeetPosition;

        /// <summary>
        /// Where the hero's body faces (horizontal). Moving against it over an edge falls on his back.
        /// </summary>
        public readonly Vector3 Forward;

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

        /// <summary>
        /// m the platform pulls the feet down to the ground per frame (VR: the rig's ground snap) - a drop within it is
        /// a step or a slope, no fall.
        /// </summary>
        public readonly float GroundSnapHeight;

        /// <summary>
        /// m/s horizontally from which the hero runs (VR: VrHeroSpeeds.RunThreshold, where BS_RUN starts) - a jump
        /// taken this fast is a running jump. 0: no running jumps.
        /// </summary>
        public readonly float RunSpeed;

        public readonly float DeltaTime;

        /// <summary>
        /// Ground straight under the feet (a ray down, not the body's side contacts) - its normal decides a slide
        /// (HeroSlideService). false: nothing within the platform's reach below. Required: a platform that left it out
        /// would silently never slide and never block a jump from steep ground.
        /// </summary>
        public readonly bool HasGround;

        public readonly Vector3 GroundNormal;

        public float FeetY => FeetPosition.y;

        public HeroBodySample(Vector3 feetPosition, Vector3 forward, bool isGrounded, bool isJumping, bool isClimbing,
            bool isTransformed, float gravity, float maxFallSpeed, float groundSnapHeight, float runSpeed,
            float deltaTime, bool hasGround, Vector3 groundNormal)
        {
            FeetPosition = feetPosition;
            Forward = forward;
            IsGrounded = isGrounded;
            IsJumping = isJumping;
            IsClimbing = isClimbing;
            IsTransformed = isTransformed;
            Gravity = gravity;
            MaxFallSpeed = maxFallSpeed;
            GroundSnapHeight = groundSnapHeight;
            RunSpeed = runSpeed;
            DeltaTime = deltaTime;
            HasGround = hasGround;
            GroundNormal = groundNormal;
        }
    }
}
