using UnityEngine;

namespace Gothic.Core.Models.Movement
{
    /// <summary>
    /// One body's slide down a slope (the hero, an NPC), advanced by SlopeSlideDomain.Tick every frame. Not saved: a
    /// loaded game starts standing.
    /// </summary>
    public class SlopeSlideState
    {
        public bool IsSliding { get; set; }

        /// <summary>
        /// World m/s along the slope, downhill. Zero while not sliding.
        /// </summary>
        public Vector3 Velocity { get; set; }

        /// <summary>
        /// The ground under the feet is steeper than SLIDE_ANGLE this frame - no take-off from it (no debounce).
        /// </summary>
        public bool IsSteepGround { get; set; }

        /// <summary>
        /// Angle of the ground under the feet in degrees this frame, 0 without ground (logs).
        /// </summary>
        public float GroundAngle { get; set; }

        /// <summary>
        /// Seconds of steep ground in a row (before a slide), of walkable ground in a row (while sliding), and of
        /// sliding without getting anywhere.
        /// </summary>
        public float SteepSeconds { get; set; }
        public float WalkableSeconds { get; set; }
        public float StuckSeconds { get; set; }

        /// <summary>
        /// Stopped by a block at BlockedFeet: no new slide until he moved away or stands on walkable ground.
        /// </summary>
        public bool IsBlocked { get; set; }
        public Vector3 BlockedFeet { get; set; }

        /// <summary>
        /// Where the slide began (logs: how far he slid).
        /// </summary>
        public Vector3 StartFeet { get; set; }

        public Vector3 PreviousFeet { get; set; }
        public bool HasPreviousFeet { get; set; }
    }
}
