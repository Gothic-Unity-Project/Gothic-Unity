using Gothic.Core;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services;
using Gothic.Core.Services.Audio;
using Gothic.Core.Services.Movement;
using Gothic.VR.Interaction.Ports;
using Gothic.VR.Models;
using Gothic.VR.Services;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.Player
{
    /// <summary>
    /// What the engine derives from the hero's movement, for any VR backend (IVrRig): BS_WALK/BS_RUN/BS_SNEAK, the
    /// hero's own footsteps and the rig's speeds - their only writer: on land Gothic's walk/run/sneak loops at the VR
    /// hero body's scale with the speed potion (VRHeroSpeedService.HeroSpeeds), in water or transformed what those
    /// hand over (VRHeroSpeedService.HeroSpeedOverride). Sits next to VRPlayer (added by VRContextInteractionService).
    /// </summary>
    public class VRHeroMovement : MonoBehaviour
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly AudioService _audioService;
        [Inject] private readonly GroundSoundService _groundSoundService;
        [Inject] private readonly VRPlayerService _vrPlayerService;
        [Inject] private readonly VRHeroSpeedService _heroSpeedService;
        [Inject] private readonly HeroSlideService _heroSlideService;

        // Gothic.ini footstepSounds: the hero's own steps - Gothic's RUN_<ground> every stride of the way
        // walked (the VR body plays no step events; a timer stepped on while the run state lingered after a tap).
        // Sneaking with the talent is silent.
        private const string _stepSound = "RUN";
        private const float _walkStrideMeters = 0.75f;
        private const float _runStrideMeters = 1.1f;
        private const float _stepVolume = 1f;
        private AudioSource _stepSource;
        private float _strideDistance;
        private Vector3 _lastStepPosition;
        // Why the last step was silent (logged once per change).
        private string _silentStepReason;

        // Speed potions (Mdl_ApplyOverlayMDSTimed HUMANS_SPRINT.MDS): the overlay's run loop for the potion's time.
        private const string _sprintOverlayName = "SPRINT";
        private string _speedOverlay;
        private float _speedBoostEndTime;

        // Horizontal speed (m/s) for BS_WALK; BS_RUN from VrHeroSpeeds.RunThreshold on (the stick walks, sprint runs).
        // 0.2 m/s: below it he stands (drift, a nudge of the stick) - well below the sneak loop (G1: ~0.75 m/s).
        private const float _bodyStateWalkSpeed = 0.2f;
        private const float _stickyRunSeconds = 1.5f;
        private const float _teleportJumpDistance = 1.5f;
        private float _lastRunTime = float.MinValue;
        private Vector3 _lastBodyStatePosition;

        // Which speeds the rig got last (logged once per change): the body's (true), the rig's own (false) - and who
        // sets them instead of the land speeds (null: nobody).
        private bool? _isBodySpeedLogged;
        private VrHeroSpeedSource? _speedOverrideSource;

        // NPC_TALENT_SNEAK (G1/G2: 8) - read from the scripts.
        private const string _sneakTalentSymbol = "NPC_TALENT_SNEAK";
        private const int _defaultSneakTalent = 8;
        private bool _isNoSneakLogged;
        private object _sneakTalentVm;
        private int _sneakTalent;

        private IVrRig _rig;

        /// <summary>
        /// The potion's overlay (HUMANS_SPRINT.MDS) while it works - the VR hero body runs with its sprint animations.
        /// </summary>
        public static string SpeedOverlay { get; private set; }

        private void Awake()
        {
            this.Inject();
            _rig = GetComponentInParent<IVrRig>();
            if (_rig == null)
                Logger.LogWarning("[VRHeroMovement] No VR rig above - no body states, steps or speed changes.",
                    LogCat.VR);
            GlobalEventDispatcher.ScriptHeroOverlayTimed.AddListener(OnHeroOverlayTimed);
        }

        private void OnDestroy()
        {
            GlobalEventDispatcher.ScriptHeroOverlayTimed.RemoveListener(OnHeroOverlayTimed);
            SpeedOverlay = null;
            _heroSpeedService.IsHeroSpeedBoosted = false;
        }

        private void Update()
        {
            if (_rig == null)
                return;

            UpdateSpeeds();
            UpdateHeroBodyState();
            UpdateHeroFootsteps();
            UpdateSpeedBoost();
        }

        /// <summary>
        /// The rig's speeds - VRHeroMovement is their only writer. On land the stick walks and sprint runs at the VR
        /// hero body's walk/run loops (its feet match the ground), the rig's own speeds without an animated body, the
        /// speed potion included (VRHeroSpeedService.HeroSpeeds). Crouched is sneaking speed for both, like vanilla
        /// Gothic's "no sprint while sneaking" - also without the sneak talent: the body sneaks then, only the scripts
        /// hear a walk. Water (VRSwimDive) and a transformation (VRSpellTransformPuppet) hand over their own speeds
        /// (VRHeroSpeedService.HeroSpeedOverride) - the land speeds come back the frame they let go.
        /// </summary>
        private void UpdateSpeeds()
        {
            var bodySpeeds = _heroSpeedService.HeroBodySpeeds;
            var speeds = _heroSpeedService.HeroSpeeds;
            if (_isBodySpeedLogged != bodySpeeds.HasValue)
            {
                _isBodySpeedLogged = bodySpeeds.HasValue;
                Logger.Log(bodySpeeds.HasValue
                    ? "[VRHeroMovement] Moving at the VR hero body's animation speeds."
                    : $"[VRHeroMovement] No animated VR hero body - the rig's own speeds ({speeds}).", LogCat.VR);
            }

            var speedOverride = _heroSpeedService.HeroSpeedOverride;
            if (speedOverride?.Source != _speedOverrideSource)
            {
                _speedOverrideSource = speedOverride?.Source;
                Logger.Log(speedOverride.HasValue
                    ? $"[VRHeroMovement] Speeds of {speedOverride.Value}."
                    : $"[VRHeroMovement] Land speeds again ({speeds}).", LogCat.VR);
            }

            float moveSpeed;
            float runSpeed;
            if (speedOverride.HasValue)
            {
                (moveSpeed, runSpeed) = _heroSpeedService.GetOverrideSpeeds(speedOverride.Value);
            }
            else
            {
                var isSneaking = IsCrouchSneaking();
                moveSpeed = isSneaking ? speeds.Sneak : speeds.Walk;
                runSpeed = isSneaking ? speeds.Sneak : speeds.Run;
            }
            if (!Mathf.Approximately(_rig.MoveSpeed, moveSpeed))
                _rig.MoveSpeed = moveSpeed;
            if (!Mathf.Approximately(_rig.RunSpeed, runSpeed))
                _rig.RunSpeed = runSpeed;
        }

        /// <summary>
        /// The player crouches and the hero sneaks - one rule for the sneak speed and BS_SNEAK (which also needs the
        /// sneak talent). Lying or standing up (the VR hero body's fall camera lowers the head) isn't sneaking.
        /// </summary>
        private bool IsCrouchSneaking()
        {
            return _rig.IsCrouching && !_vrPlayerService.IsHeroBodyDown;
        }

        private void OnHeroOverlayTimed(string overlayName, float seconds)
        {
            if (_rig == null || overlayName == null ||
                overlayName.IndexOf(_sprintOverlayName, System.StringComparison.OrdinalIgnoreCase) < 0)
                return;

            _speedOverlay = overlayName;
            _heroSpeedService.IsHeroSpeedBoosted = true;
            _speedBoostEndTime = Time.time + seconds;
            SpeedOverlay = _speedOverlay;
        }

        private void UpdateSpeedBoost()
        {
            if (!_heroSpeedService.IsHeroSpeedBoosted || Time.time < _speedBoostEndTime)
                return;

            _heroSpeedService.IsHeroSpeedBoosted = false;
            SpeedOverlay = null;
        }

        /// <summary>
        /// The engine sets BS_WALK/BS_RUN from the hero's movement. Scripts
        /// read it, e.g. G1 ZS_Attack_Loop gives up a chase ("$RUNCOWARD") after HAI_TIME_FOLLOW loops of a running
        /// target. Only stand/walk/run are touched - jump/fall (HeroFallService), swim/dive (VRSwimDive), unconscious,
        /// sitting, ... stay.
        /// </summary>
        private void UpdateHeroBodyState()
        {
            if (_gameStateService.GothicVm?.GlobalHero is not NpcInstance heroInstance)
                return;

            var position = _rig.Root.position;
            var horizontalJump = new Vector2(position.x - _lastBodyStatePosition.x,
                position.z - _lastBodyStatePosition.z).magnitude;
            var isFirstCheck = _lastBodyStatePosition == Vector3.zero;
            _lastBodyStatePosition = position;

            var props = heroInstance.GetUserData()?.Props;
            if (props == null || !props.BodyState.IsLocomotion())
                return;

            // Core decides while it overrides the walking (BS_STAND while sliding down a slope) - no steps, no
            // running for the scripts.
            if (_heroSlideService.TryGetLocomotionBodyState(out var coreBodyState))
            {
                props.BodyState = coreBodyState;
                return;
            }

            // Crouched = sneaking.
            // Lying or standing up (the VR hero body's fall camera lowers the head) isn't sneaking - an NPC asked "why
            // are you sneaking around" while the hero got up.
            // Like the engine (OpenGothic Npc::canSneak) only with the sneak
            // talent - without it a crouching hero just walks: guards turn to him, Lukis hears him coming.
            if (IsCrouchSneaking() && CanHeroSneak(heroInstance))
            {
                props.BodyState = VmGothicEnums.BodyState.BsSneak;
                return;
            }

            // The rig's own movement this frame, not CharacterController.velocity: that is only the last Move() of the
            // frame, and the XRI rig's ground snap (XriRig.SnapToGround) moves straight down after the walk - the
            // hero stayed BS_STAND while walking, so NPCs never heard him behind their backs.
            // Running from the same speed on as the VR hero body's run animation (VrHeroLocomotion).
            var speed = isFirstCheck || Time.deltaTime <= 0f ? 0f : horizontalJump / Time.deltaTime;
            var bodyState = speed >= _heroSpeedService.HeroSpeeds.RunThreshold ? VmGothicEnums.BodyState.BsRun
                : speed >= _bodyStateWalkSpeed ? VmGothicEnums.BodyState.BsWalk
                : VmGothicEnums.BodyState.BsStand;

            // Running is a snapshot of the speed - in VR you slow down in every
            // turn, and a teleport has no speed at all. ZS_Attack_Loop checks BS_RUN every ~2 s and resets its pursuit
            // counter whenever the hero isn't running at that moment, so NPCs never gave up a chase. Running (or a
            // teleport jump) keeps BS_RUN for a moment.
            if (bodyState == VmGothicEnums.BodyState.BsRun || (!isFirstCheck && horizontalJump >= _teleportJumpDistance))
                _lastRunTime = Time.time;
            else if (Time.time - _lastRunTime < _stickyRunSeconds)
                bodyState = VmGothicEnums.BodyState.BsRun;

            props.BodyState = bodyState;
        }

        private void LogSilentStep(string reason)
        {
            if (reason == _silentStepReason)
                return;
            _silentStepReason = reason;
            Logger.Log($"[HeroSteps] No step sound: {reason}", LogCat.VR);
        }

        private void UpdateHeroFootsteps()
        {
            // The animated body steps itself (the stride steps below are the fallback for a body without animations).
            if (!_groundSoundService.IsEnabled || VRHeroBody.IsBodySounding ||
                _gameStateService.GothicVm?.GlobalHero is not NpcInstance heroInstance)
                return;
            if (!_rig.IsGrounded)
            {
                LogSilentStep("not grounded");
                return;
            }
            var position = _rig.Root.position;
            var moved = new Vector2(position.x - _lastStepPosition.x, position.z - _lastStepPosition.z).magnitude;
            _lastStepPosition = position;

            var bodyState = heroInstance.GetUserData()?.Props?.BodyState;
            // A teleport or a fall isn't walking; sneaking (with the talent) is silent.
            if (bodyState is not (VmGothicEnums.BodyState.BsWalk or VmGothicEnums.BodyState.BsRun) ||
                moved > _runStrideMeters)
            {
                if (moved > 0.001f)
                    LogSilentStep(moved > _runStrideMeters ? $"jump of {moved:0.00} m" : $"body state {bodyState}");
                return;
            }

            _strideDistance += moved;
            var stride = bodyState == VmGothicEnums.BodyState.BsRun ? _runStrideMeters : _walkStrideMeters;
            if (_strideDistance < stride)
                return;
            _strideDistance = 0f;

            var soundName = _groundSoundService.GetSoundName(_stepSound, position);
            var clip = _audioService.GetRandomSoundClip(soundName);
            if (clip == null)
            {
                LogSilentStep($"no clip for {soundName}");
                return;
            }
            if (_silentStepReason != null)
                Logger.Log($"[HeroSteps] Steps play again ({soundName})", LogCat.VR);
            _silentStepReason = null;
            if (_stepSource == null)
            {
                _stepSource = gameObject.AddComponent<AudioSource>();
                _stepSource.playOnAwake = false;
                // The player's own feet: right below him, no distance falloff.
                _stepSource.spatialBlend = 0f;
            }
            _stepSource.PlayOneShot(clip, _stepVolume);
        }

        private bool CanHeroSneak(NpcInstance heroInstance)
        {
            var vm = _gameStateService.GothicVm;
            if (!ReferenceEquals(vm, _sneakTalentVm))
            {
                _sneakTalentVm = vm;
                _sneakTalent = vm?.GetSymbolByName(_sneakTalentSymbol)?.GetInt(0) ?? _defaultSneakTalent;
            }
            var sneakTalent = _sneakTalent;
            var vob = heroInstance.GetUserData()?.Vob;
            var canSneak = vob == null || vob.GetTalent(sneakTalent)?.Skill > 0;
            if (!canSneak && !_isNoSneakLogged)
            {
                _isNoSneakLogged = true;
                Logger.Log("[VRHeroMovement] Crouching without the sneak talent - the hero walks (not BS_SNEAK)",
                    LogCat.VR);
            }
            if (canSneak)
                _isNoSneakLogged = false;
            return canSneak;
        }
    }
}
