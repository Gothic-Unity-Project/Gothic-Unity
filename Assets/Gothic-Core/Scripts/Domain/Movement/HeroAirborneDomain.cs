using Gothic.Core.Domain.Npc;
using Gothic.Core.Models.Movement;
using UnityEngine;

namespace Gothic.Core.Domain.Movement
{
    /// <summary>
    /// The hero's airborne phases from per-frame measurements (HeroFallSample): jump, fall, fall flat, landing, and
    /// the drop of each landing - from the highest point of the phase down to the landing point (like OpenGothic, which
    /// derives it from the impact speed: a jump on flat ground adds only its own small height). Pure rules, no Unity
    /// objects - worker of HeroFallService, which decides what is ignored (water, climbing, teleports) and what a
    /// landing costs. Platform-neutral: VR feeds it from the rig port, Flat can feed it from its controller.
    /// - The phase and the pose are visual/body state only. Damage is never tied to them: a fall flat (S_FALL) from
    ///   3 m lands lying and costs nothing; HeroFallService computes the damage once, at the landing, from the height.
    /// - Deeper than NpcFallDomain.LyingFallHeight (2 m, like NPCs) he falls flat - on his back if he went over the edge
    ///   moving backwards (against his facing), else on his face - and lands lying.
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

        // Horizontal movement (m/s) that counts for the direction he goes over the edge, and how much against his
        // facing is backwards (cosine).
        private const float _minMoveSpeed = 0.3f;
        private const float _backwardsDot = -0.3f;

        private Vector3 _previousFeet;
        private bool _hasPrevious;
        private float _lastGroundedFeetY;
        private bool _hasLastGrounded;
        // The last real horizontal movement: kept in the air when the stick lets go, zero once standing still.
        private Vector3 _moveVelocity;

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
        /// Falling deeper than NpcFallDomain.LyingFallHeight so far: he falls flat (HeroFallPose.Flight) and will land
        /// lying. Pose only.
        /// </summary>
        public bool IsLyingFall { get; private set; }

        /// <summary>
        /// The fall flat is on his back (HeroFallPose.Back): he moved against his facing when it began.
        /// </summary>
        public bool IsBackwards { get; private set; }

        /// <summary>
        /// One frame. Returns what changed; landing is set for HeroAirEvent.Landed only.
        /// </summary>
        public HeroAirEvent Tick(in HeroFallSample sample, out HeroLanding landing)
        {
            landing = default;
            var feet = sample.FeetPosition;
            var deltaTime = sample.DeltaTime;

            var verticalSpeed = 0f;
            if (_hasPrevious && deltaTime > 0f)
            {
                var step = feet.y - _previousFeet.y;
                var maxDrop = Mathf.Max(sample.MaxFallSpeed, 0f) * deltaTime + _teleportTolerance;
                if (step > _teleportRise || step < -maxDrop)
                {
                    var wasAirborne = Phase != HeroAirPhase.Grounded;
                    Hold(feet);
                    return wasAirborne ? HeroAirEvent.TeleportDetected : HeroAirEvent.None;
                }
                verticalSpeed = step / deltaTime;
                UpdateMoveVelocity(feet, deltaTime, sample.IsGrounded && !sample.IsJumping);
            }
            _previousFeet = feet;
            _hasPrevious = true;

            if (sample.IsGrounded && !sample.IsJumping)
                return TickGrounded(feet.y, out landing);

            if (Phase == HeroAirPhase.Grounded)
            {
                // The grounded grace hides the first moments of a fall: the take-off is the last ground contact.
                PeakY = _hasLastGrounded ? Mathf.Max(_lastGroundedFeetY, feet.y) : feet.y;
                TakeOffY = PeakY;
                IsLyingFall = false;
                IsBackwards = false;
                Phase = HeroAirPhase.Airborne;
            }
            PeakY = Mathf.Max(PeakY, feet.y);

            if (Phase == HeroAirPhase.Airborne && sample.IsJumping)
            {
                Phase = HeroAirPhase.Jumping;
                return HeroAirEvent.JumpStarted;
            }

            if (Phase is HeroAirPhase.Airborne or HeroAirPhase.Jumping && IsFalling(feet.y, verticalSpeed))
            {
                Phase = HeroAirPhase.Falling;
                return HeroAirEvent.FallStarted;
            }

            if (Phase == HeroAirPhase.Falling && !IsLyingFall && PeakY - feet.y > NpcFallDomain.LyingFallHeight)
            {
                IsLyingFall = true;
                IsBackwards = IsMovingBackwards(sample.Forward);
                return HeroAirEvent.LyingFallStarted;
            }

            return HeroAirEvent.None;
        }

        /// <summary>
        /// Not tracked right now (climbing, swimming, teleported, lying...): no phase, a later fall starts from here.
        /// </summary>
        public void Hold(Vector3 feet)
        {
            Phase = HeroAirPhase.Grounded;
            IsLyingFall = false;
            IsBackwards = false;
            _moveVelocity = Vector3.zero;
            _previousFeet = feet;
            _hasPrevious = true;
            _lastGroundedFeetY = feet.y;
            _hasLastGrounded = true;
        }

        /// <summary>
        /// Forget everything (a new world or a loaded game).
        /// </summary>
        public void Reset()
        {
            Phase = HeroAirPhase.Grounded;
            IsLyingFall = false;
            IsBackwards = false;
            _moveVelocity = Vector3.zero;
            _hasPrevious = false;
            _hasLastGrounded = false;
        }

        private HeroAirEvent TickGrounded(float feetY, out HeroLanding landing)
        {
            landing = default;
            _lastGroundedFeetY = feetY;
            _hasLastGrounded = true;

            var phase = Phase;
            var isLying = IsLyingFall;
            var isBackwards = IsBackwards;
            Phase = HeroAirPhase.Grounded;
            IsLyingFall = false;
            IsBackwards = false;

            // A step down or a flicker: no jump, no fall - no landing.
            if (phase is HeroAirPhase.Grounded or HeroAirPhase.Airborne)
                return HeroAirEvent.None;

            var height = Mathf.Max(0f, PeakY - feetY);
            landing = new HeroLanding(height, phase == HeroAirPhase.Jumping, isLying, isLying && isBackwards);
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

        /// <summary>
        /// On the ground the current movement (zero when standing still), in the air the last real one - letting go of
        /// the stick mid-air doesn't change how he went over the edge.
        /// </summary>
        private void UpdateMoveVelocity(Vector3 feet, float deltaTime, bool isGrounded)
        {
            var velocity = new Vector3(feet.x - _previousFeet.x, 0f, feet.z - _previousFeet.z) / deltaTime;
            if (velocity.sqrMagnitude >= _minMoveSpeed * _minMoveSpeed)
                _moveVelocity = velocity;
            else if (isGrounded)
                _moveVelocity = Vector3.zero;
        }

        private bool IsMovingBackwards(Vector3 forward)
        {
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f || _moveVelocity.sqrMagnitude < _minMoveSpeed * _minMoveSpeed)
                return false;
            return Vector3.Dot(_moveVelocity.normalized, forward.normalized) < _backwardsDot;
        }
    }
}
