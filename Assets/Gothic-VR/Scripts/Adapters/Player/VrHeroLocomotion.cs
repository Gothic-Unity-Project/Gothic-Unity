using System.Collections.Generic;
using Gothic.Core;
using Gothic.Core.Const;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Movement;
using Gothic.Core.Services.Movement;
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
    /// jumping and falling (HeroFallService's phase), sliding down slopes (HeroSlideService: S_SLIDE facing downhill,
    /// S_SLIDEB backwards), sneaking, swimming and diving. Worker of VRHeroBody
    /// (new().Inject(), Bind per built body). A deep landing (lying, getting up) is VrHeroDownPose's.
    /// Publishes the body's walk/run/sneak speeds (its animations at its scale, VRHeroSpeedService.HeroBodySpeeds) -
    /// the rig moves at them (VRHeroMovement), so the feet match the ground.
    /// </summary>
    public class VrHeroLocomotion
    {
        [Inject] private readonly AnimationService _animationService;
        [Inject] private readonly HeroFallService _heroFallService;
        [Inject] private readonly HeroSlideService _heroSlideService;
        [Inject] private readonly VRHeroSpeedService _heroSpeedService;

        private const float _idleSpeed = 0.15f;
        private const float _turnAnimationSpeed = 60f; // degrees per second
        private const float _backwardsShare = 0.5f;
        private const string _idleAnimation = "S_RUN";
        private const string _walkAnimation = "S_WALKL";
        private const string _runAnimation = "S_RUNL";
        private const string _sneakAnimation = "S_SNEAKL";
        private const string _walkBackAnimation = "S_WALKBL";

        // Jumps and falls: take-off -> in the air -> landing, S_FALLDN -> S_FALL / S_FALLB (deeper than 2 m) -> landing
        // Standing and walking the VR jump goes straight up: Gothic's jump-up (G1: T_STAND_2_JUMPUP 0.40 s). Its
        // T_STAND_2_JUMP is the standing forward jump (2.65 m, flailing arms) - only the fallback for a model without.
        private const string _standToJumpUp = "T_STAND_2_JUMPUP";
        private const string _jumpUpAnimation = "S_JUMPUP";
        private const string _standToJump = "T_STAND_2_JUMP";
        // Running (HeroFallService.IsRunningJump, the leap): Gothic's running jump.
        private const string _runToJump = "T_RUNL_2_JUMP";
        private const string _jumpAnimation = "S_JUMP";
        private const string _jumpToStand = "T_JUMP_2_STAND";
        // Not in G1's HUMANS.MDS: landing from a run goes straight on running then.
        private const string _jumpToRun = "T_JUMP_2_RUNL";
        private HeroAirPhase _airPhase;
        // A landing since the last frame (HeroLanded), its animation not picked yet.
        private HeroLanding? _newLanding;
        private bool _isListening;
        // The take-off or landing one-shot running now (null = none), at its own speed - a take-off is cut by the
        // landing, so a jump off a slope lands before it ends.
        private string _airOneShot;
        // The jump's pose in the air after its take-off (S_JUMPUP or S_JUMP).
        private string _jumpLoop = _jumpAnimation;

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
        /// Crouched and standing still: the hero kneels like at a chest in Gothic (G1/G2 HUMANS.MDS). Bodies without
        /// it sneak (S_SNEAK).
        /// </summary>
        public const string KneelAnimation = "S_CHESTSMALL_S0";
        public const string SneakAnimation = "S_SNEAK";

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
            if (_isListening)
                return;
            GlobalEventDispatcher.HeroLanded.AddListener(OnHeroLanded);
            _isListening = true;
        }

        /// <summary>
        /// The body is gone for good (VRHeroBody destroyed): no landings anymore, the rig moves at its own speeds.
        /// </summary>
        public void Unbind()
        {
            GlobalEventDispatcher.HeroLanded.RemoveListener(OnHeroLanded);
            _isListening = false;
            ForgetSpeeds();
        }

        private void OnHeroLanded(HeroLanding landing)
        {
            _newLanding = landing;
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
        /// facing), scale: its scale (the walk/run loops' real speed), isKneeling: crouched and standing still for a
        /// moment (VRHeroBody) - the kneel pose instead of the sneak pose.
        /// </summary>
        public void Update(NpcContainer hero, Transform body, IVrRig rig, float scale, bool isCrouching,
            bool isKneeling)
        {
            if (_animator == null || !_animator.IsValid)
                return;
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

            if (TryPlayAirAnimation(speed, isMoving) || TryPlaySlideAnimation(body.forward))
            {
                _animator.Update(Time.deltaTime);
                return;
            }

            var animation = _swimPose.GetAnimation(_animator, bodyState, speed, isMoving, isBackwards, isTurning,
                    _bodyYawSpeed < 0f)
                ?? GetWalkAnimation(speed, local, isMoving, isBackwards, isTurning, isCrouching, isKneeling,
                    _heroSpeedService.HeroSpeeds.RunThreshold);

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

            // The running jump's leap (VrHeroJumpFall): T_RUNL_2_JUMP's root motion, 0 = the speeds' fallback. As
            // much faster as running (WalkRunFactor), else the leap could be slower than the run.
            var runJump = _animator.GetMovementSpeed(_runToJump);
            var factor = scale * VRConstants.Movement.WalkRunFactor;
            var speeds = new VrHeroSpeeds(walk * factor, run * factor, sneak * scale,
                _animator.IsFromOverlayOverride(_runAnimation), runJump * factor);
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
        /// The jump/fall animations of HeroFallService's phase, and the landing's one-shot - false: none, the normal
        /// animations play. Not in water (the swim pose's). One-shots are played to their end (polled - the animator
        /// has no NextAni), a landing is cut short when the player walks on.
        /// </summary>
        private bool TryPlayAirAnimation(float speed, bool isMoving)
        {
            var previousPhase = _airPhase;
            _airPhase = _heroFallService.Phase;
            var newLanding = _newLanding;
            _newLanding = null;
            if (_swimPose.IsInWater)
            {
                _airOneShot = null;
                return false;
            }

            switch (_airPhase)
            {
                case HeroAirPhase.Jumping:
                    if (previousPhase != HeroAirPhase.Jumping)
                        StartTakeOff();
                    return PlayAirOneShot(false) || _animator.Play(_jumpLoop);
                case HeroAirPhase.Falling:
                    _airOneShot = null;
                    return _animator.Play(GetFallAnimation());
            }

            if (newLanding.HasValue)
                StartLanding(newLanding.Value, speed, isMoving);
            return PlayAirOneShot(isMoving && _airOneShot != _jumpToRun);
        }

        /// <summary>
        /// The running jump (the leap) takes off with T_RUNL_2_JUMP into S_JUMP, the standing and walking jump with
        /// the jump-up T_STAND_2_JUMPUP into S_JUMPUP - T_STAND_2_JUMP / S_JUMP for a model without them.
        /// </summary>
        private void StartTakeOff()
        {
            if (_heroFallService.IsRunningJump && _animator.HasAnimation(_runToJump))
            {
                StartAirOneShot(_runToJump);
                _jumpLoop = _jumpAnimation;
                return;
            }

            var isJumpUp = _animator.HasAnimation(_standToJumpUp);
            StartAirOneShot(isJumpUp ? _standToJumpUp : _standToJump);
            _jumpLoop = isJumpUp && _animator.HasAnimation(_jumpUpAnimation) ? _jumpUpAnimation : _jumpAnimation;
        }

        /// <summary>
        /// S_SLIDE facing where he slides, S_SLIDEB backwards (S_SLIDE without it) - false: not sliding or the model
        /// has no slide animation, the normal animations play. A landing's one-shot ends.
        /// </summary>
        private bool TryPlaySlideAnimation(Vector3 facing)
        {
            if (!_heroSlideService.IsSliding)
                return false;

            var animation = _heroSlideService.GetAnimation(facing, _animator.HasAnimation(DaedalusConst.AniSlideBack),
                _animator.HasAnimation(DaedalusConst.AniSlide));
            if (animation == null)
                return false;

            _airOneShot = null;
            return _animator.Play(animation);
        }

        /// <summary>
        /// S_FALLDN, deeper than NpcFallDomain.LyingFallHeight flat: HeroFallService's pose, S_FALL on his face or
        /// S_FALLB on his back.
        /// </summary>
        private string GetFallAnimation()
        {
            if (!_heroFallService.IsLyingFall)
                return FallPose.FallDown;
            var flight = _heroFallService.LyingFallPose.Flight;
            return _animator.HasAnimation(flight) ? flight : FallPose.FallDown;
        }

        /// <summary>
        /// Standing landings only - a lying one lies down and gets up (VrHeroDownPose). Moving on: straight into the
        /// walk.
        /// </summary>
        private void StartLanding(HeroLanding landing, float speed, bool isMoving)
        {
            _airOneShot = null;
            if (landing.IsLying)
                return;

            var isRunning = speed >= _heroSpeedService.HeroSpeeds.RunThreshold;
            if (landing.IsJump && isRunning && _animator.HasAnimation(_jumpToRun))
                StartAirOneShot(_jumpToRun);
            else if (!isMoving)
                StartAirOneShot(landing.IsJump ? _jumpToStand : FallPose.FallDownToStand);
        }

        /// <summary>
        /// Played at its own speed until it ends, the landing or a fall replaces it.
        /// </summary>
        private void StartAirOneShot(string animation)
        {
            _airOneShot = _animator.HasAnimation(animation) ? animation : null;
        }

        /// <summary>
        /// The running one-shot until its end. isCut: ends it now.
        /// </summary>
        private bool PlayAirOneShot(bool isCut)
        {
            if (_airOneShot == null)
                return false;
            if (isCut || _animator.IsDone(_airOneShot))
            {
                _airOneShot = null;
                return false;
            }

            return _animator.Play(_airOneShot);
        }

        /// <summary>
        /// On land: sneaking, idle/turning on the spot, walking backwards, strafing, walking/running (from the
        /// same speed on as BS_RUN, VrHeroSpeeds.RunThreshold).
        /// </summary>
        private string GetWalkAnimation(float speed, Vector3 local, bool isMoving, bool isBackwards, bool isTurning,
            bool isCrouching, bool isKneeling, float runThreshold)
        {
            // Kneeling holds the pose through a short push (VRHeroBody ends it once the player really moves).
            if (isCrouching && (isKneeling || !isMoving))
                return isKneeling && _animator.HasAnimation(KneelAnimation) ? KneelAnimation : SneakAnimation;
            if (isCrouching)
                return isBackwards ? "S_SNEAKBL" : "S_SNEAKL";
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
