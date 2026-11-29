using Gothic.Core.Models.Movement;
using UnityEngine;

namespace Gothic.Core.Domain.Movement
{
    /// <summary>
    /// The hero's airborne phases from per-frame measurements (HeroFallSample): jump, fall, deep fall, landing, and
    /// the drop of each landing - from the highest point of the phase down to the landing point (like OpenGothic, which
    /// derives it from the impact speed: a jump on flat ground adds only its own small height). Pure rules, no Unity
    /// objects - worker of HeroFallService, which decides what is ignored (water, climbing, teleports) and what a
    /// landing costs. Platform-neutral: VR feeds it from the rig port, Flat can feed it from its controller.
    /// - The phase is visual/body state only. Damage is never tied to it: a fall that plays S_FALLDN or even S_FALL
    ///   but lands within FALLDOWN_HEIGHT costs nothing; HeroFallService computes the damage once, at the landing.
    /// - No fall without real falling: off the ground (beyond the platform's grounded grace) the hero falls only when
    ///   moving down faster than FallSpeed and below MinFallDrop - stairs, slopes and lifts stay walking.
    /// </summary>
    public class HeroAirborneDomain
    {
        /// <summary>
        /// m/s downwards: an airborne hero this fast falls (S_FALLDN). Slower is a lift or a slope.
        /// </summary>
        public const float FallSpeed = 1f;

        /// <summary>
        /// m below the highest point before a fall counts - the rig's ground snap (0.3 m) covers smaller steps.
        /// </summary>
        public const float MinFallDrop = 0.3f;

        // A jump that drops this far below its take-off (off a ledge) becomes a fall: S_FALLDN, the fall's landing.
        private const float _jumpFallBelowTakeOff = 0.5f;

        // One frame's step beyond what falling (terminal speed) or jumping can do: a teleport nobody announced.
        private const float _teleportTolerance = 1f;
        private const float _teleportRise = 2f;

        private float _previousFeetY;
        private bool _hasPrevious;
        private float _lastGroundedFeetY;
        private bool _hasLastGrounded;

        public HeroAirPhase Phase { get; private set; }

        /// <summary>
        /// Highest feet height of the current airborne phase.
        /// </summary>
        public float PeakY { get; private set; }

        /// <summary>
        /// Feet height where the current airborne phase left the ground.
        /// </summary>
        public float TakeOffY { get; private set; }

        /// <summary>
        /// Falling deeper than FALLDOWN_HEIGHT so far: S_FALL instead of S_FALLDN. Visual only.
        /// </summary>
        public bool IsDeepFall { get; private set; }

        /// <summary>
        /// One frame. safeHeight: the guild's FALLDOWN_HEIGHT in m (0 = none: no deep falls). Returns what changed;
        /// landing is set for HeroAirEvent.Landed only.
        /// </summary>
        public HeroAirEvent Tick(in HeroFallSample sample, float safeHeight, out HeroLanding landing)
        {
            landing = default;
            var feetY = sample.FeetY;
            var deltaTime = sample.DeltaTime;

            var verticalSpeed = 0f;
            if (_hasPrevious && deltaTime > 0f)
            {
                var step = feetY - _previousFeetY;
                var maxDrop = Mathf.Max(sample.MaxFallSpeed, 0f) * deltaTime + _teleportTolerance;
                if (step > _teleportRise || step < -maxDrop)
                {
                    var wasAirborne = Phase != HeroAirPhase.Grounded;
                    Hold(feetY);
                    return wasAirborne ? HeroAirEvent.TeleportDetected : HeroAirEvent.None;
                }
                verticalSpeed = step / deltaTime;
            }
            _previousFeetY = feetY;
            _hasPrevious = true;

            if (sample.IsGrounded && !sample.IsJumping)
                return TickGrounded(feetY, safeHeight, out landing);

            if (Phase == HeroAirPhase.Grounded)
            {
                // The grounded grace hides the first moments of a fall: the take-off is the last ground contact.
                PeakY = _hasLastGrounded ? Mathf.Max(_lastGroundedFeetY, feetY) : feetY;
                TakeOffY = PeakY;
                IsDeepFall = false;
                Phase = HeroAirPhase.Airborne;
            }
            PeakY = Mathf.Max(PeakY, feetY);

            if (Phase == HeroAirPhase.Airborne && sample.IsJumping)
            {
                Phase = HeroAirPhase.Jumping;
                return HeroAirEvent.JumpStarted;
            }

            if (Phase is HeroAirPhase.Airborne or HeroAirPhase.Jumping && IsFalling(feetY, verticalSpeed))
            {
                Phase = HeroAirPhase.Falling;
                return HeroAirEvent.FallStarted;
            }

            if (Phase == HeroAirPhase.Falling && !IsDeepFall && safeHeight > 0f && PeakY - feetY > safeHeight)
            {
                IsDeepFall = true;
                return HeroAirEvent.DeepFallStarted;
            }

            return HeroAirEvent.None;
        }

        /// <summary>
        /// Not tracked right now (climbing, swimming, teleported, lying...): no phase, a later fall starts from here.
        /// </summary>
        public void Hold(float feetY)
        {
            Phase = HeroAirPhase.Grounded;
            IsDeepFall = false;
            _previousFeetY = feetY;
            _hasPrevious = true;
            _lastGroundedFeetY = feetY;
            _hasLastGrounded = true;
        }

        /// <summary>
        /// Forget everything (a new world or a loaded game).
        /// </summary>
        public void Reset()
        {
            Phase = HeroAirPhase.Grounded;
            IsDeepFall = false;
            _hasPrevious = false;
            _hasLastGrounded = false;
        }

        private HeroAirEvent TickGrounded(float feetY, float safeHeight, out HeroLanding landing)
        {
            landing = default;
            _lastGroundedFeetY = feetY;
            _hasLastGrounded = true;

            var phase = Phase;
            Phase = HeroAirPhase.Grounded;
            IsDeepFall = false;

            // A step down or a flicker: no jump, no fall - no landing.
            if (phase is HeroAirPhase.Grounded or HeroAirPhase.Airborne)
                return HeroAirEvent.None;

            var height = Mathf.Max(0f, PeakY - feetY);
            landing = new HeroLanding(height, phase == HeroAirPhase.Jumping, safeHeight > 0f && height > safeHeight);
            return HeroAirEvent.Landed;
        }

        private bool IsFalling(float feetY, float verticalSpeed)
        {
            if (verticalSpeed >= 0f)
                return false;
            if (Phase == HeroAirPhase.Jumping)
                return feetY < TakeOffY - _jumpFallBelowTakeOff;
            return verticalSpeed <= -FallSpeed && PeakY - feetY >= MinFallDrop;
        }
    }
}
