using Gothic.Core.Domain.Npc;
using Gothic.Core.Models.Movement;
using UnityEngine;

namespace Gothic.Core.Domain.Movement
{
    /// <summary>
    /// The hero's airborne phases from per-frame measurements (HeroBodySample): jump, fall, fall flat, landing, and
    /// the drop of each landing - from the highest point of the phase down to the landing point (like OpenGothic, which
    /// derives it from the impact speed: a jump on flat ground adds only its own small height). Pure rules, no Unity
    /// objects - worker of HeroFallService, which decides what is ignored (water, climbing, teleports) and what a
    /// landing costs. Platform-neutral: VR feeds it from the rig port, Flat can feed it from its controller.
    /// - The phase and the pose are visual/body state only. Damage is never tied to them: a fall flat (S_FALL) from
    ///   3 m lands lying and costs nothing; HeroFallService computes the damage once, at the landing, from the height.
    /// - Falling flat (on his back if he went over the edge moving backwards, against his facing, else on his face)
    ///   and a lying landing: a fall (walked off an edge) deeper than NpcFallDomain.LyingFallHeight (2 m, like NPCs)
    ///   below where it started; a jump only deeper than the guild's FALLDOWN_HEIGHT (5 m human) below its take-off,
    ///   like OpenGothic - the jump's own rise doesn't count, and a jump down a steep slope lands on his feet. A jump
    ///   stays a jump (its pose in the air, the jump's landing) until that deep.
    /// - A jump taken at running speed (HeroBodySample.RunSpeed) is Gothic's running jump (IsRunningJump), the
    ///   platform makes it the leap in the direction of TakeOffVelocity - one measurement for both.
    /// - No fall without real falling: off the ground (beyond the platform's grounded grace) the hero falls only when
    ///   moving down faster than FallSpeed and deeper below the top than the platform's ground snap
    ///   (HeroBodySample.GroundSnapHeight) - stairs, slopes and lifts stay walking.
    /// </summary>
    public class HeroAirborneDomain
    {
        /// <summary>
        /// m/s downwards: an airborne hero this fast falls (S_FALLDN). Slower is a lift or a slope.
        /// </summary>
        public const float FallSpeed = 1f;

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
        // The phase began as the hero's jump: the lying depth counts from the take-off, not from the jump's top.
        private bool _isFromJump;
        // A jump's lying depth: FALLDOWN_HEIGHT (Tick's safeHeight).
        private float _jumpLyingDepth = NpcFallDomain.LyingFallHeight;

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
        /// Falling deeper than NpcFallDomain.LyingFallHeight so far: he falls flat (FallPose.Flight) and will land
        /// lying. Pose only.
        /// </summary>
        public bool IsLyingFall { get; private set; }

        /// <summary>
        /// The fall flat is on his back (FallPose.Back): he moved against his facing when it began.
        /// </summary>
        public bool IsBackwards { get; private set; }

        /// <summary>
        /// The current jump was taken at running speed: Gothic's running jump (T_RUNL_2_JUMP, a leap forward), until
        /// the landing - also when it becomes a fall.
        /// </summary>
        public bool IsRunningJump { get; private set; }

        /// <summary>
        /// The hero's horizontal movement (m/s) when the current jump was taken - what IsRunningJump is decided from,
        /// and the running jump's direction. Zero before a take-off and after the landing, kept when the jump becomes
        /// a fall.
        /// </summary>
        public Vector3 TakeOffVelocity { get; private set; }

        /// <summary>
        /// Where the depth for falling flat is measured from: a jump's take-off, else the fall's start (its top).
        /// The landing's damage height is always from the top (PeakY).
        /// </summary>
        public float LyingReferenceY => _isFromJump ? TakeOffY : PeakY;

        /// <summary>
        /// How deep below LyingReferenceY he falls flat: FALLDOWN_HEIGHT for a jump, LyingFallHeight for a fall.
        /// </summary>
        public float LyingDepth => _isFromJump ? _jumpLyingDepth : NpcFallDomain.LyingFallHeight;

        /// <summary>
        /// One frame. safeHeight: the guild's FALLDOWN_HEIGHT in m - how deep a jump drops below its take-off before
        /// he falls flat (0 or less: LyingFallHeight). Returns what changed; landing is set for HeroAirEvent.Landed
        /// only.
        /// </summary>
        public HeroAirEvent Tick(in HeroBodySample sample, float safeHeight, out HeroLanding landing)
        {
            landing = default;
            _jumpLyingDepth = safeHeight > 0f ? safeHeight : NpcFallDomain.LyingFallHeight;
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
                return TickGrounded(feet.y, sample.Forward, out landing);

            if (Phase == HeroAirPhase.Grounded)
            {
                // The grounded grace hides the first moments of a fall: the take-off is the last ground contact.
                PeakY = _hasLastGrounded ? Mathf.Max(_lastGroundedFeetY, feet.y) : feet.y;
                TakeOffY = PeakY;
                IsLyingFall = false;
                IsBackwards = false;
                IsRunningJump = false;
                TakeOffVelocity = Vector3.zero;
                _isFromJump = false;
                Phase = HeroAirPhase.Airborne;
            }
            PeakY = Mathf.Max(PeakY, feet.y);

            if (Phase == HeroAirPhase.Airborne && sample.IsJumping)
            {
                Phase = HeroAirPhase.Jumping;
                _isFromJump = true;
                TakeOffVelocity = _moveVelocity;
                IsRunningJump = sample.RunSpeed > 0f &&
                                TakeOffVelocity.sqrMagnitude >= sample.RunSpeed * sample.RunSpeed;
                return HeroAirEvent.JumpStarted;
            }

            if (Phase is HeroAirPhase.Airborne or HeroAirPhase.Jumping &&
                IsFalling(feet.y, verticalSpeed, sample.GroundSnapHeight))
            {
                Phase = HeroAirPhase.Falling;
                return HeroAirEvent.FallStarted;
            }

            if (Phase == HeroAirPhase.Falling && !IsLyingFall &&
                LyingReferenceY - feet.y > LyingDepth)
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
            IsRunningJump = false;
            TakeOffVelocity = Vector3.zero;
            _isFromJump = false;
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
            IsRunningJump = false;
            TakeOffVelocity = Vector3.zero;
            _isFromJump = false;
            _moveVelocity = Vector3.zero;
            _hasPrevious = false;
            _hasLastGrounded = false;
        }

        private HeroAirEvent TickGrounded(float feetY, Vector3 forward, out HeroLanding landing)
        {
            landing = default;
            _lastGroundedFeetY = feetY;
            _hasLastGrounded = true;

            var phase = Phase;
            var isLying = IsLyingFall;
            var isBackwards = IsBackwards;
            // The landing checks the lying depth again: a drop past it in one step (a low frame rate, a big step, the
            // frame right after the fall began) never saw the air check, but lands lying all the same.
            if (!isLying && phase is HeroAirPhase.Jumping or HeroAirPhase.Falling &&
                LyingReferenceY - feetY > LyingDepth)
            {
                isLying = true;
                isBackwards = IsMovingBackwards(forward);
            }
            Phase = HeroAirPhase.Grounded;
            IsLyingFall = false;
            IsBackwards = false;
            IsRunningJump = false;
            TakeOffVelocity = Vector3.zero;

            // A step down or a flicker: no jump, no fall - no landing.
            if (phase is HeroAirPhase.Grounded or HeroAirPhase.Airborne)
                return HeroAirEvent.None;

            var height = Mathf.Max(0f, PeakY - feetY);
            // Lying, a jump dropped deeper than its take-off allows: no jump's landing.
            var isJump = phase == HeroAirPhase.Jumping && !isLying;
            landing = new HeroLanding(height, isJump, isLying, isLying && isBackwards);
            return HeroAirEvent.Landed;
        }

        private bool IsFalling(float feetY, float verticalSpeed, float groundSnapHeight)
        {
            if (verticalSpeed >= 0f)
                return false;
            // A jump becomes a fall only once it's deeper than its lying depth (FALLDOWN_HEIGHT) below the take-off.
            if (Phase == HeroAirPhase.Jumping)
                return feetY < TakeOffY - _jumpLyingDepth;
            return verticalSpeed <= -FallSpeed && PeakY - feetY >= groundSnapHeight;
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
