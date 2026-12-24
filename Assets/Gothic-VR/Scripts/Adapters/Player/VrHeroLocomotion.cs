using System.Collections.Generic;
using Gothic.Core.Const;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Services.Npc;
using Gothic.VR.Interaction.Ports;
using Gothic.VR.Models;
using Gothic.VR.Services;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.Player
{
    /// <summary>
    /// Legs and torso of the VR hero body like the hero in Gothic: picks the animation and its playback speed from the
    /// player's velocity, the body state, the body's turn speed, crouching and swimming (VrHeroSwimPose) - idle,
    /// walk/run (played at the real speed - no sliding feet), walking backwards, strafing, turning on the spot,
    /// falling, sneaking, swimming and diving. Worker of VRHeroBody (new().Inject(), Bind per built body).
    /// Publishes the body's walk/run/sneak speeds (its animations at its scale, VRHeroSpeedService.HeroBodySpeeds) -
    /// the rig moves at them (VRHeroMovement), so the feet match the ground.
    /// </summary>
    public class VrHeroLocomotion
    {
        [Inject] private readonly AnimationService _animationService;
        [Inject] private readonly VRHeroSpeedService _heroSpeedService;

        private const float _idleSpeed = 0.15f;
        private const float _turnAnimationSpeed = 60f; // degrees per second
        private const float _backwardsShare = 0.5f;
        private const string _idleAnimation = "S_RUN";
        private const string _walkAnimation = "S_WALKL";
        private const string _runAnimation = "S_RUNL";
        private const string _sneakAnimation = "S_SNEAKL";
        private const string _walkBackAnimation = "S_WALKBL";
        private const string _fallAnimation = "S_FALLDN";

        private VRHeroBodyAnimator _animator;
        private float _lastBodyYaw;
        private float _bodyYawSpeed;

        // Water check, speed and animations while swimming/diving.
        private readonly VrHeroSwimPose _swimPose = new();

        // A missing animation (and the animator's overlay) -> its forward loop played back to front, or null - asked
        // every frame while it's missing (e.g. no S_SNEAKBL). Per built body (Bind).
        private readonly Dictionary<(string, string), string> _missingAnimationFallbacks = new();

        // The speeds were last read for this overlay and scale (-1: read again). The scale follows the head height
        // every frame - only a change by more than this share (5 %) reads them again, so nodding or a physical duck
        // doesn't change the speeds mid-stride.
        private const float _speedsScaleTolerance = 0.05f;
        private string _speedsOverlay;
        private float _speedsScale = -1f;
        private bool _isMissingSpeedLogged;

        /// <summary>
        /// The player moved (walk/run/sneak loop, not idle) in the last Update.
        /// </summary>
        public bool IsMoving { get; private set; }

        /// <summary>
        /// The animator of a newly built body.
        /// </summary>
        public void Bind(VRHeroBodyAnimator animator)
        {
            _animator = animator;
            _missingAnimationFallbacks.Clear();
            _isMissingSpeedLogged = false;
            ForgetSpeeds();
        }

        /// <summary>
        /// No (animated) body anymore: the rig moves at its own speeds until the next Update reads them again.
        /// </summary>
        public void ForgetSpeeds()
        {
            _speedsScale = -1f;
            _heroSpeedService.HeroBodySpeeds = null;
        }

        /// <summary>
        /// Picks and plays this frame's animation and advances the animator. body: the placed body (its yaw and
        /// facing), scale: its scale (the walk/run loops' real speed), kneelPose: the hero kneels at a chest
        /// (VrHeroKneel) - this pose instead of the sneak pose, null = not kneeling.
        /// </summary>
        public void Update(NpcContainer hero, Transform body, IVrRig rig, float scale, bool isCrouching,
            string kneelPose)
        {
            if (_animator == null || !_animator.IsValid)
            {
                IsMoving = false;
                return;
            }
            // The speed potion's overlay (VRHeroMovement): the body runs faster too.
            _animator.OverlayOverride = VRHeroMovement.SpeedOverlay;
            UpdateSpeeds(scale);

            var yaw = body.eulerAngles.y;
            if (Time.deltaTime > 0f)
                _bodyYawSpeed = Mathf.Lerp(_bodyYawSpeed, Mathf.DeltaAngle(_lastBodyYaw, yaw) / Time.deltaTime, 0.3f);
            _lastBodyYaw = yaw;

            var velocity = _swimPose.GetVelocity(rig);
            var horizontal = new Vector3(velocity.x, 0f, velocity.z);
            var speed = horizontal.magnitude;
            var local = body.InverseTransformDirection(horizontal);

            var bodyState = _swimPose.GetBodyState(rig, hero.Props.BodyState);
            var isMoving = speed >= _idleSpeed;
            IsMoving = isMoving;
            var isBackwards = local.z < -_backwardsShare * speed;
            var isTurning = Mathf.Abs(_bodyYawSpeed) >= _turnAnimationSpeed;

            var animation = _swimPose.GetAnimation(_animator, bodyState, speed, isMoving, isBackwards, isTurning,
                    _bodyYawSpeed < 0f)
                ?? GetWalkAnimation(rig, velocity, speed, local, isMoving, isBackwards, isTurning, isCrouching,
                    kneelPose, _heroSpeedService.HeroSpeeds.RunThreshold);

            if (!_animator.HasAnimation(animation))
            {
                animation = GetMissingAnimationFallback(animation);
                animation ??= speed < _idleSpeed ? _idleAnimation : _walkAnimation;
            }

            // Walk/run loops at the real speed, so the feet don't slide. At full stick the rig moves at the loop's
            // speed times VRConstants.Movement.WalkRunFactor (UpdateSpeeds) - they play about 1.4 times as fast
            // (sneaking about 1); slower for a half pushed stick and while speeding up.
            var animationSpeed = _animator.GetMovementSpeed(animation) * scale;
            var playbackSpeed = animationSpeed > 0.1f && speed >= _idleSpeed
                ? Mathf.Clamp(speed / animationSpeed, 0.5f, 2f)
                : 1f;
            // Gothic has no strafe/turn loops, only single steps (t_*) - repeated while moving sideways/turning.
            var isStep = animation.StartsWith("T_", System.StringComparison.OrdinalIgnoreCase);
            _animator.Play(animation, playbackSpeed, isStep);
            _animator.Update(Time.deltaTime);
        }

        /// <summary>
        /// The walk, run and sneak loops' own speeds (root motion, the speed potion's overlay first) times the body's
        /// scale - read again when the overlay or the scale changes. Without a walk or run loop (a mod's MDS) the rig
        /// keeps its own speeds; without a sneak loop the body walks crouched, at walking speed.
        /// </summary>
        private void UpdateSpeeds(float scale)
        {
            var overlay = _animator.MdsOverlay;
            var isNewOverlay = !string.Equals(overlay, _speedsOverlay) || _speedsScale < 0f;
            if (!isNewOverlay && Mathf.Abs(scale - _speedsScale) <= _speedsScale * _speedsScaleTolerance)
                return;
            _speedsOverlay = overlay;
            _speedsScale = scale;

            var walk = _animator.GetMovementSpeed(_walkAnimation);
            var run = _animator.GetMovementSpeed(_runAnimation);
            if (walk <= 0f || run <= 0f)
            {
                _heroSpeedService.HeroBodySpeeds = null;
                if (!_isMissingSpeedLogged)
                {
                    _isMissingSpeedLogged = true;
                    Logger.LogWarning($"[VRHeroBody] No moving {_walkAnimation} ({walk:F2} m/s) or {_runAnimation} " +
                                      $"({run:F2} m/s) in {_animator.MdsBase}/{overlay} - the rig keeps its own " +
                                      "speeds.", LogCat.VR);
                }
                return;
            }
            var sneak = _animator.GetMovementSpeed(_sneakAnimation);
            if (sneak <= 0f)
                sneak = walk;

            var factor = scale * VRConstants.Movement.WalkRunFactor;
            var speeds = new VrHeroSpeeds(walk * factor, run * factor, sneak * scale,
                _animator.IsFromOverlayOverride(_runAnimation));
            _heroSpeedService.HeroBodySpeeds = speeds;
            if (isNewOverlay)
                Logger.Log($"[VRHeroBody] Speeds of {_animator.MdsBase}/{overlay} at scale {scale:F2}: {speeds}" +
                           (speeds.IsSpeedOverlayRun ? " (the overlay's own run)" : ""), LogCat.VR);
        }

        /// <summary>
        /// e.g. no sneaking backwards: the forward loop played back to front (..BL -> ..L reversed), null without one.
        /// Remembered per animation and overlay - no string built every frame.
        /// </summary>
        private string GetMissingAnimationFallback(string animation)
        {
            if (animation == null)
                return null;

            var key = (animation, _animator.MdsOverlay);
            if (_missingAnimationFallbacks.TryGetValue(key, out var fallback))
                return fallback;

            var forwardLoop = animation.EndsWith("BL")
                ? animation.Substring(0, animation.Length - 2) + "L"
                : null;
            fallback = forwardLoop != null && _animator.HasAnimation(forwardLoop)
                ? GetReversedAnimationName(forwardLoop)
                : null;
            _missingAnimationFallbacks[key] = fallback;
            return fallback;
        }

        /// <summary>
        /// On land: falling, sneaking, idle/turning on the spot, walking backwards, strafing, walking/running (from the
        /// same speed on as BS_RUN, VrHeroSpeeds.RunThreshold).
        /// </summary>
        private string GetWalkAnimation(IVrRig rig, Vector3 velocity, float speed, Vector3 local, bool isMoving,
            bool isBackwards, bool isTurning, bool isCrouching, string kneelPose, float runThreshold)
        {
            if (rig != null && !rig.IsGrounded && velocity.y < -1f && !_swimPose.IsInWater &&
                _animator.HasAnimation(_fallAnimation))
                return _fallAnimation;
            // Kneeling holds the pose through a short push of the capsule (VrHeroKneel ends it after longer movement).
            if (isCrouching && (kneelPose != null || !isMoving))
                return kneelPose ?? Constants.Animations.SneakAnimName;
            if (isCrouching)
                return isBackwards ? Constants.Animations.SneakBackAnimName : Constants.Animations.SneakLoopAnimName;
            if (!isMoving)
                return isTurning ? (_bodyYawSpeed < 0f ? "T_RUNTURNL" : "T_RUNTURNR") : _idleAnimation;
            if (isBackwards)
                return _animator.HasAnimation(_walkBackAnimation)
                    ? _walkBackAnimation
                    : GetReversedAnimationName(_walkAnimation);
            if (Mathf.Abs(local.x) > Mathf.Abs(local.z))
                return speed >= runThreshold
                    ? (local.x < 0f ? "T_RUNSTRAFEL" : "T_RUNSTRAFER")
                    : (local.x < 0f ? "T_WALKSTRAFEL" : "T_WALKSTRAFER");
            return speed >= runThreshold ? _runAnimation : _walkAnimation;
        }

        /// <summary>
        /// AnimationService caches the reversed names and tracks - no allocation after the first call.
        /// </summary>
        private string GetReversedAnimationName(string animation)
        {
            return _animationService.GetReversedAnimationName(animation, _animator.MdsBase, _animator.MdsOverlay);
        }
    }
}
