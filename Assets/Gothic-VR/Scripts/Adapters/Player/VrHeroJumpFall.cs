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
    /// Feeds the hero's jumps and falls (HeroFallService: body state, fall damage, lying landing) from the VR rig port:
    /// feet height, grounded (with the rig's grace time), jumping, climbing, gravity, ground snap, the speed he runs
    /// from (VrHeroSpeeds.RunThreshold), teleports. Measures only - the rules are in Core.
    /// Sits next to VRPlayer (added by VRContextInteractionService).
    /// A running jump (HeroFallService.IsRunningJump, the sprint) is a long leap at T_RUNL_2_JUMP's forward speed
    /// (VrHeroSpeeds.RunJump) in the direction of the run (HeroFallService.TakeOffVelocity - Core's measurement, the
    /// same that decided the running jump), started on Tick's JumpStarted, until he lands, grabs or is teleported
    /// (IVrRig.SetLeapVelocity). The standing and walking jump stays straight up.
    /// </summary>
    public class VrHeroJumpFall : MonoBehaviour
    {
        [Inject] private readonly HeroFallService _heroFallService;
        [Inject] private readonly VRSpellTransformService _vrSpellTransformService;
        [Inject] private readonly VRHeroSpeedService _heroSpeedService;

        private IVrRig _rig;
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

        private void OnDestroy()
        {
            if (_rig is Object rigObject && rigObject != null)
                _rig.Teleported -= OnTeleported;
        }

        private void Update()
        {
            var sample = new HeroFallSample(_rig.Root.position, GetFacing(), _rig.IsGrounded, _rig.IsJumping,
                _rig.IsClimbing, _vrSpellTransformService != null && _vrSpellTransformService.IsTransformed,
                _rig.Gravity, _rig.MaxFallSpeed, _rig.GroundSnapHeight, _heroSpeedService.HeroSpeeds.RunThreshold,
                Time.deltaTime);
            UpdateLeap(_heroFallService.Tick(sample));
        }

        /// <summary>
        /// The leap starts with a running jump (JumpStarted) and lasts while he is in the air (jumping or falling) -
        /// landing, water, a ledge or ladder, a teleport end it (HeroFallService's phase is back on the ground then).
        /// </summary>
        private void UpdateLeap(HeroAirEvent airEvent)
        {
            if (airEvent == HeroAirEvent.JumpStarted)
            {
                if (_heroFallService.IsRunningJump)
                    StartLeap(_heroFallService.TakeOffVelocity);
                return;
            }

            var phase = _heroFallService.Phase;
            if (_isLeaping && phase is not (HeroAirPhase.Jumping or HeroAirPhase.Falling))
                EndLeap(phase == HeroAirPhase.Grounded ? "on the ground" : phase.ToString());
        }

        /// <summary>
        /// The running jump's leap in the direction he ran at the take-off (his facing if that measured nothing).
        /// </summary>
        private void StartLeap(Vector3 takeOffVelocity)
        {
            var runJump = _heroSpeedService.HeroSpeeds.RunJump;
            var direction = takeOffVelocity.sqrMagnitude > 0.0001f
                ? takeOffVelocity.normalized
                : GetFacing().normalized;
            _rig.SetLeapVelocity(direction * runJump);
            _isLeaping = true;
            _leapStart = _rig.Root.position;
            _leapStartTime = Time.time;
            Logger.Log($"[VrHeroJumpFall] Running jump ({takeOffVelocity.magnitude:F2} m/s) - leap at " +
                       $"{runJump:F2} m/s", LogCat.VR);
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
            EndLeap("teleported");
            _heroFallService.OnTeleported(feetPosition);
        }
    }
}
