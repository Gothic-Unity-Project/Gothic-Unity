using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Movement;
using Gothic.Core.Services.Movement;
using Gothic.VR.Interaction.Ports;
using Gothic.VR.Services;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.Player
{
    /// <summary>
    /// Feeds the hero's jumps and falls (HeroFallService: body state, fall damage, lying landing) and his slides
    /// down slopes (HeroSlideService) from the VR rig port: feet height, grounded (with the rig's grace time), the
    /// ground under the feet, jumping, climbing, gravity, ground snap, the speed he runs from
    /// (VrHeroSpeeds.RunThreshold), teleports - and hands the slide back to the rig (its velocity, no take-off from
    /// steep ground). Measures only - the rules are in Core. Sits next to VRPlayer (added by
    /// VRContextInteractionService).
    /// A running jump (HeroFallService.IsRunningJump, the sprint) is a long leap at T_RUNL_2_JUMP's forward speed
    /// (VrHeroSpeeds.RunJump) in the direction of the run, until he lands, grabs or is teleported
    /// (IVrRig.SetLeapVelocity). The standing and walking jump stays straight up.
    /// </summary>
    public class VrHeroJumpFall : MonoBehaviour
    {
        [Inject] private readonly HeroFallService _heroFallService;
        [Inject] private readonly HeroSlideService _heroSlideService;
        [Inject] private readonly VRSpellTransformService _vrSpellTransformService;
        [Inject] private readonly VRPlayerService _vrPlayerService;

        // The horizontal velocity is smoothed over a few frames - a single frame's step jitters.
        private const float _velocitySmoothing = 0.5f;

        private IVrRig _rig;
        private Vector3 _lastFeet;
        private bool _hasLastFeet;
        private Vector3 _horizontalVelocity;
        private HeroAirPhase _lastPhase;
        private bool _isLeaping;
        // Where and when the running jump started - its length is logged at the end.
        private Vector3 _leapStart;
        private float _leapStartTime;

        private void Awake()
        {
            this.Inject();
            _rig = GetComponentInParent<IVrRig>();
            if (_rig == null)
            {
                Logger.LogWarning("[VrHeroJumpFall] No VR rig above - the hero never jumps or falls.", LogCat.VR);
                enabled = false;
                return;
            }
            _rig.Teleported += OnTeleported;
        }

        private void OnDisable()
        {
            if (_rig is not Object rigObject || rigObject == null)
                return;
            _rig.SlideVelocity = Vector3.zero;
            _rig.IsTakeOffBlocked = false;
        }

        private void OnDestroy()
        {
            if (_rig is Object rigObject && rigObject != null)
                _rig.Teleported -= OnTeleported;
        }

        private void Update()
        {
            var feet = _rig.Root.position;
            UpdateHorizontalVelocity(feet);

            var hasGround = _rig.TryGetGround(out _, out var groundNormal);
            var sample = new HeroBodySample(feet, GetFacing(), _rig.IsGrounded, _rig.IsJumping, _rig.IsClimbing,
                _vrSpellTransformService != null && _vrSpellTransformService.IsTransformed, _rig.Gravity,
                _rig.MaxFallSpeed, _rig.GroundSnapHeight, _vrPlayerService.HeroSpeeds.RunThreshold, Time.deltaTime,
                hasGround, groundNormal);
            // The fall first: a landing on a steep slope is a landing, the slide begins after it.
            _heroFallService.Tick(sample);
            _heroSlideService.Tick(sample);
            _rig.SlideVelocity = _heroSlideService.Velocity;
            _rig.IsTakeOffBlocked = _heroSlideService.IsTakeOffBlocked;
            UpdateLeap();
        }

        private void UpdateHorizontalVelocity(Vector3 feet)
        {
            if (_hasLastFeet && Time.deltaTime > 0f)
            {
                var step = new Vector3(feet.x - _lastFeet.x, 0f, feet.z - _lastFeet.z) / Time.deltaTime;
                _horizontalVelocity = Vector3.Lerp(_horizontalVelocity, step, _velocitySmoothing);
            }
            _lastFeet = feet;
            _hasLastFeet = true;
        }

        /// <summary>
        /// The leap starts with a running jump and lasts while he is in the air (jumping or falling) - landing, water,
        /// a ledge or ladder, a teleport end it (HeroFallService's phase is back on the ground then).
        /// </summary>
        private void UpdateLeap()
        {
            var phase = _heroFallService.Phase;
            var previousPhase = _lastPhase;
            _lastPhase = phase;

            if (phase == HeroAirPhase.Jumping && previousPhase != HeroAirPhase.Jumping)
            {
                if (!_heroFallService.IsRunningJump)
                    return;

                var runJump = _vrPlayerService.HeroSpeeds.RunJump;
                var direction = _horizontalVelocity.sqrMagnitude > 0.0001f
                    ? _horizontalVelocity.normalized
                    : GetFacing().normalized;
                _rig.SetLeapVelocity(direction * runJump);
                _isLeaping = true;
                _leapStart = _rig.Root.position;
                _leapStartTime = Time.time;
                Logger.Log($"[VrHeroJumpFall] Running jump ({_horizontalVelocity.magnitude:F2} m/s) - leap at " +
                           $"{runJump:F2} m/s", LogCat.VR);
                return;
            }

            if (_isLeaping && phase is not (HeroAirPhase.Jumping or HeroAirPhase.Falling))
                EndLeap(phase == HeroAirPhase.Grounded ? "on the ground" : phase.ToString());
        }

        private void EndLeap(string reason)
        {
            if (!_isLeaping)
                return;
            _isLeaping = false;
            _rig.SetLeapVelocity(Vector3.zero);
            var distance = Vector3.ProjectOnPlane(_rig.Root.position - _leapStart, Vector3.up).magnitude;
            Logger.Log($"[VrHeroJumpFall] Leap ended ({reason}) after {distance:F2} m in " +
                       $"{Time.time - _leapStartTime:F2} s", LogCat.VR);
        }

        /// <summary>
        /// Where the hero faces: the head's direction (the VR hero body turns after it), the rig's when looking
        /// straight down or up.
        /// </summary>
        private Vector3 GetFacing()
        {
            var forward = Vector3.ProjectOnPlane(_rig.Head.forward, Vector3.up);
            return forward.sqrMagnitude > 0.01f ? forward : Vector3.ProjectOnPlane(_rig.Root.forward, Vector3.up);
        }

        private void OnTeleported(Vector3 feetPosition)
        {
            _lastFeet = feetPosition;
            _horizontalVelocity = Vector3.zero;
            EndLeap("teleported");
            _heroFallService.OnTeleported(feetPosition);
            _heroSlideService.OnTeleported(feetPosition);
            _rig.SlideVelocity = Vector3.zero;
        }
    }
}
