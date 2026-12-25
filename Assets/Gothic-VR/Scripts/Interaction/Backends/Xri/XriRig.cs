using System;
using System.Collections.Generic;
using Gothic.Core.Logging;
using Gothic.Core.Services.Movement;
using Gothic.VR.Adapters.Player;
using Gothic.VR.Interaction.Components;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Interaction.Ports;
using Reflex.Attributes;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Visuals;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Climbing;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Gravity;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Jump;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Movement;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Turning;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Interaction.Backends.Xri
{
    /// <summary>
    /// IVrRig on top of XRI's XR Origin and locomotion providers. Sits on the XR Origin GameObject next to VRPlayer.
    /// Sprinting and crouching are ours, as XRI has no providers for them; sliding down slopes too (XriSlopeSlide).
    /// Gothic logic (menu, control modes, ini settings) lives in VRPlayer and VRContextInteractionService, not here.
    /// </summary>
    public class XriRig : MonoBehaviour, IVrRig
    {
        [Inject] private readonly XriInput _xriInput;
        [Inject] private readonly LedgeService _ledgeService;

        // The pointer line's color while it points at something.
        private static readonly Color _pointerHoverColor = Color.red;
        private const float _pointerColorFadeSpeed = 8f;

        [Header("Rig")] [SerializeField] private XROrigin _origin;
        [SerializeField] private CharacterController _characterController;
        [SerializeField] private Camera _camera;
        [SerializeField] private Transform _leftController;
        [SerializeField] private Transform _rightController;

        [Header("Grabbing")]
        [Tooltip("Near-Far interactor of the left hand (direct and distance grab, UI).")]
        [SerializeField]
        private XriGrabberBridge _leftGrabber;

        [Tooltip("Near-Far interactor of the right hand (direct and distance grab, UI).")] [SerializeField]
        private XriGrabberBridge _rightGrabber;

        [Tooltip("Fade on the camera, driven by Fade(). WallFade on the camera uses it too.")] [SerializeField]
        private ScreenFade _screenFade;

        [Header("Locomotion")] [SerializeField]
        private ContinuousMoveProvider _moveProvider;

        [SerializeField] private SnapTurnProvider _snapTurnProvider;
        [SerializeField] private ContinuousTurnProvider _continuousTurnProvider;
        [SerializeField] private TeleportationProvider _teleportationProvider;
        [SerializeField] private GravityProvider _gravityProvider;
        [SerializeField] private GothicJumpProvider _jumpProvider;

        [Tooltip("Moves the rig while a hand holds a ClimbInteractable (ladders) and pauses gravity meanwhile.")]
        [SerializeField]
        private ClimbProvider _climbProvider;

        [Header("Teleport")] [Tooltip("Thumbstick teleport (arc + ring). Child of this GameObject.")] [SerializeField]
        private XriTeleportAimer _teleportAimer;

        [Header("Movement")]
        [Tooltip("Walking speed in m/s as configured (DefaultMoveSpeed) - the game's MoveSpeed doesn't change it.")]
        [SerializeField]
        private float _moveSpeed = 1.5f;

        [Tooltip("Speed in m/s while sprinting (sprint button, simulator: Left Shift) as configured (DefaultRunSpeed).")]
        [SerializeField]
        private float _runSpeed = 3.5f;

        // MoveSpeed/RunSpeed as the game set them, null = the configured ones above - so those stay readable as the
        // defaults, whoever sets the speeds first.
        private float? _setMoveSpeed;
        private float? _setRunSpeed;

        [Tooltip("Thumbstick deflection below which a clicked sprint ends.")] [SerializeField]
        private float _sprintStopThreshold = 0.1f;

        [Tooltip("Gravity acceleration in m/s^2. 0 disables gravity (swimming, diving).")] [SerializeField]
        private float _gravity = 9.81f;

        [Tooltip("Terminal fall speed in m/s.")] [SerializeField]
        private float _maxFallSpeed = 20f;

        [Tooltip(
            "Keeps the player on the ground when walking downhill or down stairs (like HVR's constant downward push). "
            + "XRI's grounded check alone flickers between ground and air there.")]
        [SerializeField]
        private bool _snapToGround = true;

        [Tooltip("Max. drop in m per frame the player is pulled down to the ground (slopes, stairs). Larger drops "
                 + "(ledges) are real falls. Capped by the CharacterController's step offset.")]
        [SerializeField]
        private float _groundSnapDistance = 0.3f;

        [Tooltip(
            "Time in s the player still counts as grounded after losing ground contact. Hides one-frame flickers.")]
        [SerializeField]
        private float _groundedGraceTime = 0.12f;

        [Header("Height")]
        [Tooltip("Eye height of the virtual player in m. Used by the Sitting and Standing comfort settings.")]
        [SerializeField]
        private float _eyeHeight = 1.66f;

        [Tooltip("Camera height in m while crouching - without CrouchHeightOverride (the VR hero body's sneak pose).")]
        [SerializeField]
        private float _crouchHeight = 0.7f;

        [Tooltip("Speed in m/s of the camera moving down/up when crouching starts/ends.")] [SerializeField]
        private float _crouchSpeed = 1.5f;

        [Tooltip("The camera up to this far (m) above the crouch height counts as crouching (sneaking) - also when " +
                 "the player really crouches.")] [SerializeField]
        private float _crouchDetectionMargin = 0.2f;

        [Tooltip("The camera never goes lower than this (m above the floor) because of the crouch button, however low " +
                 "the head is.")] [SerializeField]
        private float _minCrouchedCameraHeight = 0.3f;

        [Tooltip("Below this HMD height (m), the Standing setting doesn't scale (no headset, not tracked yet).")]
        [SerializeField]
        private float _minCalibrationHeight = 0.5f;

        private List<IVrGrabber> _handGrabbers;
        // GetHandVisual/GetHandColliders are asked several times per frame (hero body, locks, popups): the hands are
        // found once per side (0 = left, 1 = right), again once destroyed or moved off their controller.
        private readonly VrBlockHand[] _blockHands = new VrBlockHand[2];
        private readonly VrPhysicsHand[] _physicsHands = new VrPhysicsHand[2];
        // The solid colliders per side and the physics body they were collected from (a new body: collected anew).
        private readonly List<Collider>[] _handColliders = { new(), new() };
        private readonly Rigidbody[] _handColliderBodies = new Rigidbody[2];
        private Transform _cameraOffset;
        private bool _turnEnabled = true;
        private bool _teleportEnabled = true;
        private bool _canCrouch = true;
        private bool _canSprint = true;
        private VrTurnType _turnType = VrTurnType.Snap;
        private bool _isSprintLatched;
        private bool _isCrouching;
        private float _crouchOffset;
        // The player's own head height when the crouch button went on - the crouch offset is measured from it.
        private float _crouchStandingHeight;
        // SetEyeHeightOverride(): the camera is held at this height, reached at once (behind a fade).
        private float? _eyeHeightOverride;
        private bool _isEyeHeightJumpPending;
        private float _heightOffset;
        private bool _isMovementEnabled;
        private bool _isJumpEnabled;
        private float _lastGroundedTime = float.NegativeInfinity;
        private bool _isTeleportQueued;
        private int _lastTeleportFrame = -1;
        private Vector3 _teleportPosition;
        private XRBodyTransformer _bodyTransformer;
        private XriBodyManipulator _bodyManipulator;
        private readonly List<XRInputSubsystem> _inputSubsystems = new();
        private int _collidingLayers;
        private bool _isAirborneOnPurpose;
        private IVrLedgeHandler _ledgeHandler;
        // SetLeapVelocity: a running jump's horizontal velocity, zero = none.
        private Vector3 _leapVelocity;
        private XriSlopeSlide _slopeSlide;
        private bool _isPullBodyWarned;

        public event Action<Vector3> Teleported;

        public Transform Root => _origin.Origin.transform;
        public Transform TrackingSpace => CameraOffset;
        public Transform Head => _camera.transform;
        public Transform LeftHand => _leftController;
        public Transform RightHand => _rightController;
        public Camera Camera => _camera;
        public CharacterController CharacterController => _characterController;
        public float CameraHeight => _origin.CameraInOriginSpaceHeight;
        public float StandingCameraHeight => CameraHeight + _crouchOffset;

        public bool IsGrounded
        {
            get
            {
                // A slide keeps the feet on the slope, also where XRI's head-down cast misses it (steep and thin).
                if (_gravityProvider.isGrounded || _characterController.isGrounded || SlopeSlide.IsSliding)
                    _lastGroundedTime = Time.time;

                return Time.time - _lastGroundedTime <= _groundedGraceTime;
            }
        }

        /// <summary>
        /// A hand holds a ClimbInteractable. The ClimbProvider forces gravity off (GravityProvider lock) meanwhile.
        /// </summary>
        public bool IsClimbing => _climbProvider != null && _climbProvider.climbAnchorInteractable != null;

        /// <summary>
        /// XRI's jump from the take-off until grounded again (or cancelled by a grab mid-air).
        /// </summary>
        public bool IsJumping => _jumpProvider != null && _jumpProvider.isJumping;

        /// <summary>
        /// The ground snap's reach per frame (SnapToGround): the snap distance, at most the step offset.
        /// </summary>
        public float GroundSnapHeight => _snapToGround
            ? Mathf.Min(_groundSnapDistance, _characterController.stepOffset)
            : 0f;

        /// <summary>
        /// Height the origin adds below the HMD (Device mode's CameraYOffset, 0 on the floor) and the tracking space's
        /// scale (Standing) - XriHvrStyleSimulator keeps the simulated eyes at a fixed height with them.
        /// </summary>
        public float TrackingBaseOffset => _origin.CurrentTrackingOriginMode == TrackingOriginModeFlags.Floor
            ? 0f
            : _origin.CameraYOffset;

        public float TrackingScale => CameraOffset.localScale.y;

        /// <summary>
        /// The crouch button, or the camera this low (head held low in reality, the toggle's _crouchHeight).
        /// </summary>
        public bool IsCrouching => _isCrouching || CameraHeight <= _crouchHeight + _crouchDetectionMargin;

        public float? CrouchHeightOverride { get; set; }

        public float CrouchOffset => _crouchOffset;

        /// <summary>
        /// Added to the camera offset on top of crouching (UpdateCrouch).
        /// </summary>
        public float CameraYOffset { get; set; }

        public bool MovementEnabled
        {
            get => _isMovementEnabled;
            set
            {
                _isMovementEnabled = value;
                UpdateClimbLock();
            }
        }

        public bool TurnEnabled
        {
            get => _turnEnabled;
            set
            {
                _turnEnabled = value;
                UpdateTurnProviders();
            }
        }

        /// <summary>
        /// Player-initiated teleporting. Teleports from code (Teleport()) always work, therefore the
        /// TeleportationProvider itself stays enabled. Disabling only stops the thumbstick teleport (XriTeleportAimer).
        /// </summary>
        public bool TeleportEnabled
        {
            get => _teleportEnabled;
            set => _teleportEnabled = value;
        }

        public bool CanJump
        {
            get => _isJumpEnabled;
            set
            {
                _isJumpEnabled = value;
                UpdateClimbLock();
            }
        }

        public bool CanCrouch
        {
            get => _canCrouch;
            set
            {
                _canCrouch = value;
                if (!value)
                    _isCrouching = false;
            }
        }

        public bool CanSprint
        {
            get => _canSprint;
            set
            {
                _canSprint = value;
                if (!value)
                    _isSprintLatched = false;
            }
        }

        public float Gravity
        {
            get => _gravity;
            set
            {
                _gravity = value;
                ApplyGravity();
            }
        }

        public float MaxFallSpeed
        {
            get => _maxFallSpeed;
            set
            {
                _maxFallSpeed = value;
                ApplyGravity();
            }
        }

        public float MoveSpeed
        {
            get => _setMoveSpeed ?? _moveSpeed;
            set => _setMoveSpeed = value;
        }

        public float RunSpeed
        {
            get => _setRunSpeed ?? _runSpeed;
            set => _setRunSpeed = value;
        }

        public float DefaultMoveSpeed => _moveSpeed;
        public float DefaultRunSpeed => _runSpeed;

        public float StepOffset
        {
            get => _characterController.stepOffset;
            set => _characterController.stepOffset = value;
        }

        public float FadeAlpha => _screenFade != null ? _screenFade.FadeAlpha : 0f;

        /// <summary>
        /// HeroSlideService's slide, set every frame. Ignored while a teleport is on its way.
        /// </summary>
        public Vector3 SlideVelocity
        {
            get => SlopeSlide.Velocity;
            set => SlopeSlide.Velocity = _isTeleportQueued ? Vector3.zero : value;
        }

        public bool IsTakeOffBlocked
        {
            get => _jumpProvider.IsTakeOffBlocked;
            set => _jumpProvider.IsTakeOffBlocked = value;
        }

        /// <summary>
        /// Created on first use: adapters on this GameObject may ask before Start.
        /// </summary>
        private XriSlopeSlide SlopeSlide => _slopeSlide ??= new XriSlopeSlide(_characterController);

        /// <summary>
        /// One Near-Far interactor per hand. Resolved lazily, as adapters on this GameObject ask in their Awake.
        /// </summary>
        public IReadOnlyList<IVrGrabber> HandGrabbers
        {
            get
            {
                if (_handGrabbers != null)
                    return _handGrabbers;

                _handGrabbers = new List<IVrGrabber>();
                AddGrabber(_leftGrabber, VrHandSide.Left);
                AddGrabber(_rightGrabber, VrHandSide.Right);
                return _handGrabbers;
            }
        }

        private Transform CameraOffset => _cameraOffset ??= _origin.CameraFloorOffsetObject.transform;

        private void Awake()
        {
            // Grounded check against everything the player collides with (world, VOBs, NPCs), not only Default.
            _collidingLayers = GetCollidingLayers(gameObject.layer);
            _gravityProvider.sphereCastLayerMask = _collidingLayers;

            _teleportationProvider.locomotionEnded += OnTeleportLocomotionEnded;

            _isMovementEnabled = _moveProvider.enabled;
            _isJumpEnabled = _jumpProvider.enabled;
            if (_climbProvider == null)
                Logger.LogWarning("[XRI] XriRig has no ClimbProvider. Ladders can't be climbed.", LogCat.VR);

            ApplyGravity();
            UpdateTurnProviders();
        }

        private void Start()
        {
            CreateTeleportAimer();

            // Snapping has to run right after XRI moved the body this frame (see SnapToGround()).
            _bodyTransformer = _moveProvider.mediator != null ? _moveProvider.mediator.bodyTransformer : null;
            if (_bodyTransformer == null)
                _bodyTransformer = GetComponentInChildren<XRBodyTransformer>();

            if (_bodyTransformer != null)
            {
                _bodyManipulator = ScriptableObject.CreateInstance<XriBodyManipulator>();
                _bodyTransformer.beforeApplyTransformations += OnBeforeApplyTransformations;
                _bodyTransformer.afterApplyTransformations += OnAfterApplyTransformations;
                SlopeSlide.SetBodyTransformer(_bodyTransformer);
            }
            else
            {
                Logger.LogError("[XRI] No XRBodyTransformer found. Walking downhill will bounce.", LogCat.VR);
            }

            ApplyPointerHoverColor();
            ExcludeItemsFromGround();
        }

        /// <summary>
        /// Items are no ground to stand on (gravity's grounded check, SnapToGround) -
        /// these sphere casts don't know that the player ignores the items he holds: a held bow under the feet was
        /// ground, jumping off it again and again flew.
        /// </summary>
        private void ExcludeItemsFromGround()
        {

            _collidingLayers &= ~((1 << Gothic.Core.Const.Constants.VobItemLayer) |
                                  (1 << Gothic.Core.Const.Constants.VobItemNoWorldCollision));
            _gravityProvider.sphereCastLayerMask = _collidingLayers;
        }

        /// <summary>
        /// The hands' pointer lines fade to red while they point at
        /// something (item, mob, NPC, UI) and back when they don't - XRI's own blend between the line's state
        /// properties (CurveVisualController.linePropertyAnimationSpeed).
        /// </summary>
        private void ApplyPointerHoverColor()
        {

            foreach (var visual in GetComponentsInChildren<CurveVisualController>(true))
            {
                var line = visual.lineRenderer;
                var idleGradient = visual.noValidHitProperties.adjustGradient
                    ? visual.noValidHitProperties.gradient
                    : line != null ? line.colorGradient : null;
                if (idleGradient == null)
                    continue;

                var hoverGradient = new Gradient();
                hoverGradient.SetKeys(new[] { new GradientColorKey(_pointerHoverColor, 0f),
                        new GradientColorKey(_pointerHoverColor, 1f) },
                    idleGradient.alphaKeys);

                visual.customizeLinePropertiesForState = true;
                visual.linePropertyAnimationSpeed = _pointerColorFadeSpeed;
                visual.noValidHitProperties.adjustGradient = true;
                visual.noValidHitProperties.gradient = idleGradient;
                foreach (var properties in new[] { visual.hoverHitProperties, visual.selectHitProperties,
                             visual.uiHitProperties, visual.uiPressHitProperties })
                {
                    properties.adjustGradient = true;
                    properties.gradient = hoverGradient;
                }
            }
        }

        private void OnDestroy()
        {
            if (_teleportationProvider != null)
                _teleportationProvider.locomotionEnded -= OnTeleportLocomotionEnded;

            if (_bodyTransformer != null)
            {
                _bodyTransformer.beforeApplyTransformations -= OnBeforeApplyTransformations;
                _bodyTransformer.afterApplyTransformations -= OnAfterApplyTransformations;
            }

            if (_bodyManipulator != null)
                Destroy(_bodyManipulator);
        }

        private void Update()
        {
            // UpdateClimbLock is the only place that enables the move and jump providers. It runs after UpdateLeap, so
            // a leap that ended this frame gives the stick back at once. The providers' own Update may run before or
            // after this one - a leap turns the stick off when it starts (SetLeapVelocity), not here.
            UpdateLeap();
            UpdateClimbLock();
            UpdateSprint();
            UpdateCrouch();

            // The slide moves the body down the slope: gravity's own fall speed would pile up on top of it.
            if (SlopeSlide.IsSliding)
                _gravityProvider.ResetFallForce();
        }

        public void SetLeapVelocity(Vector3 velocity)
        {
            velocity.y = 0f;
            _leapVelocity = velocity;
            UpdateClimbLock();
        }

        /// <summary>
        /// A running jump's leap (SetLeapVelocity): the stick doesn't move the rig meanwhile (UpdateClimbLock), the
        /// CharacterController moves at the leap's velocity - walls stop it. Ends on the ground after the take-off,
        /// when climbing and on a teleport. Gravity and the jump's rise stay XRI's.
        /// </summary>
        private void UpdateLeap()
        {
            if (_leapVelocity == Vector3.zero)
                return;

            if (_jumpProvider == null || _gravityProvider == null || _characterController == null)
            {
                _leapVelocity = Vector3.zero;
                return;
            }

            var isLanded = !_jumpProvider.isJumping && (_gravityProvider.isGrounded || _characterController.isGrounded);
            if (IsClimbing || isLanded || _gravity <= 0f || !_characterController.enabled)
            {
                _leapVelocity = Vector3.zero;
                return;
            }

            // Teleports move the transform directly. A CharacterController.Move before the sync would undo them.
            if (_isTeleportQueued || _lastTeleportFrame == Time.frameCount)
                return;
            _characterController.Move(_leapVelocity * Time.deltaTime);
        }

        /// <summary>
        /// Walking and jumping are off while climbing (the thumbstick would fight the climbing hands), the stick also
        /// during a running jump's leap (the leap is the whole horizontal speed), and come back to what the game set
        /// (MovementEnabled/CanJump) afterwards. The only place that enables the move and jump providers.
        /// </summary>
        private void UpdateClimbLock()
        {
            var isClimbing = IsClimbing;

            // Grabbed mid-air: the jump ends here, its rest would be replayed after climbing.
            if (isClimbing)
                _jumpProvider.CancelJump();

            _moveProvider.enabled = _isMovementEnabled && !isClimbing && _leapVelocity == Vector3.zero;
            _jumpProvider.enabled = _isJumpEnabled && !isClimbing;
        }

        /// <summary>
        /// The XRBodyTransformer takes XRI's own CharacterControllerBodyManipulator again whenever it gets enabled.
        /// Ours keeps the capsule above the feet (XriBodyManipulator), so it's set again before every body move.
        /// </summary>
        private void OnBeforeApplyTransformations(XRBodyTransformer bodyTransformer)
        {
            if (!ReferenceEquals(bodyTransformer.constrainedBodyManipulator, _bodyManipulator))
                bodyTransformer.constrainedBodyManipulator = _bodyManipulator;
            SlopeSlide.OnBeforeMoves(Root.position);
        }

        private void OnAfterApplyTransformations(ApplyBodyTransformationsEventArgs args)
        {
            SnapToGround();
        }

        /// <summary>
        /// XRI moves horizontally only and GravityProvider pauses gravity while its head-down sphere cast still finds
        /// ground (up to ~4 cm below the feet). Walking downhill, the player therefore floats until that gap is
        /// exceeded, then gravity restarts from 0 and drops them a bit: the bouncing. Like HVR (constant downward push),
        /// we press the CharacterController onto the ground below it every frame after XRI's move (same frame,
        /// before rendering and before the next grounded check). Limited to the snap distance, so ledges and jumps
        /// stay real falls.
        /// </summary>
        private void SnapToGround()
        {
            if (!_snapToGround || _gravity <= 0f || _moveProvider.enableFly || !_characterController.enabled)
                return;

            // Teleports move the transform directly. A CharacterController.Move before the sync would undo them.
            if (_isTeleportQueued || _lastTeleportFrame == Time.frameCount)
                return;

            // From the jump or climb until landing, the player is in the air on purpose. Climbing moves the body
            // through XRI as well, snapping would pull the player back to the floor until the hand moved further
            // than the snap distance.
            if (_jumpProvider.isJumping || IsClimbing)
            {
                _isAirborneOnPurpose = true;
                return;
            }

            if (_isAirborneOnPurpose)
            {
                if (!_gravityProvider.isGrounded)
                    return;

                _isAirborneOnPurpose = false;
            }

            // Only snap if we were on the ground a moment ago. Otherwise we're falling for real.
            if (!IsGrounded)
                return;

            var up = Vector3.up;
            var skinWidth = _characterController.skinWidth;
            var radius = _characterController.radius * 0.5f;
            var bottom = _characterController.transform.TransformPoint(_characterController.center)
                         - up * (_characterController.height * 0.5f);
            var origin = bottom + up * (radius + skinWidth);
            var maxDistance = GroundSnapHeight + 2f * skinWidth;

            if (!Physics.SphereCast(origin, radius, -up, out var hit, maxDistance, _collidingLayers,
                    QueryTriggerInteraction.Ignore))
                return;

            // Too steep to stand on: let gravity slide the player down.
            if (Vector3.Angle(hit.normal, up) > _characterController.slopeLimit)
                return;

            // CharacterController.Move stops at the collision, overshooting by the skin width is safe and makes
            // CharacterController.isGrounded true.
            var drop = hit.distance - skinWidth;
            if (drop > 0f)
                _characterController.Move(-up * drop);
        }

        /// <summary>
        /// Right thumbstick forward aims, releasing teleports, grip cancels.
        /// </summary>
        private void CreateTeleportAimer()
        {
            var map = _xriInput.Actions?.FindActionMap("XRI Right Locomotion");
            var stickAction = map?.FindAction("Teleport Mode");
            if (stickAction == null)
            {
                Logger.LogError("[XRI] Action 'XRI Right Locomotion/Teleport Mode' not found. " +
                                "Teleporting with the thumbstick won't work.", LogCat.VR);
                return;
            }

            var cancelAction = map.FindAction("Teleport Mode Cancel");
            if (cancelAction == null)
                Logger.LogWarning("[XRI] Action 'XRI Right Locomotion/Teleport Mode Cancel' not found. " +
                                  "Aiming a teleport can't be canceled.", LogCat.VR);

            // While crouching, the CharacterController is lower than the player once standing up at the target.
            _teleportAimer.Init(stickAction, cancelAction, _rightController, _camera.transform, _characterController,
                GetCollidingLayers(gameObject.layer), () => _teleportEnabled, () => IsGrounded,
                () => StandingCameraHeight, GetMaxSlopeAngle, IsClimbableTop, Teleport);
            _teleportAimer.SetHands(_leftController, _rightController);
        }

        /// <summary>
        /// The hero's SLIDE_ANGLE (degrees) from Gothic's GIL_VALUES: steeper ground makes Gothic's player slide. The
        /// same value the ledge probes use, so a teleport onto a ledge checks one slope limit.
        /// </summary>
        private float GetMaxSlopeAngle()
        {
            return _ledgeService?.HeroRules.SlideAngle ?? 0f;
        }

        /// <summary>
        /// Top of a ledge Gothic's hero can climb, seen from the player (VR ledge climbing decides).
        /// </summary>
        private bool IsClimbableTop(Vector3 point)
        {
            return _ledgeHandler != null && _ledgeHandler.IsClimbableTop(point);
        }

        private void UpdateSprint()
        {
            var sprintAction = _xriInput?.GetGothicAction(XriGothicAction.Sprint) ?? default;
            var moveInput = _moveProvider.leftHandMoveInput.ReadValue();

            // A click on the thumbstick sprints until the stick is released. Holding the button (simulator: Shift)
            // sprints as well.
            if (sprintAction.IsJustActivated)
                _isSprintLatched = true;
            else if (moveInput.magnitude < _sprintStopThreshold && !sprintAction.IsActive)
                _isSprintLatched = false;

            var isSprinting = _canSprint && (_isSprintLatched || sprintAction.IsActive);
            _moveProvider.moveSpeed = isSprinting ? RunSpeed : MoveSpeed;
        }

        private void UpdateCrouch()
        {
            var standingCameraHeight = CameraHeight + _crouchOffset;
            if (_canCrouch && _xriInput != null && _xriInput.GetGothicAction(XriGothicAction.Crouch).IsJustActivated)
            {
                _isCrouching = !_isCrouching;
                if (_isCrouching)
                    _crouchStandingHeight = standingCameraHeight;
            }

            // The camera offset's height is owned by XROrigin (CameraYOffset in Device mode, 0 in Floor mode).
            // The player's height offset moves it up/down, crouching moves it down on top. The CharacterController
            // follows the camera height on its next move (XriBodyManipulator).
            var baseOffset = GetTrackingOriginMode() == TrackingOriginModeFlags.Floor
                ? 0f
                : _origin.CameraYOffset;
            var targetOffset = GetTargetCrouchOffset(standingCameraHeight);
            _crouchOffset = _isEyeHeightJumpPending
                ? targetOffset
                : Mathf.MoveTowards(_crouchOffset, targetOffset, _crouchSpeed * Time.deltaTime);
            _isEyeHeightJumpPending = false;

            var position = CameraOffset.localPosition;
            position.y = baseOffset + _heightOffset - _crouchOffset + CameraYOffset;
            CameraOffset.localPosition = position;
        }

        public bool TryGetGround(out Vector3 point, out Vector3 normal)
        {
            return SlopeSlide.TryGetGround(out point, out normal);
        }

        /// <summary>
        /// How far the camera is lowered below the player's real head.
        /// - Eye height override (lying down): the camera stays at that height whatever the head does.
        /// - Crouch button: a fixed offset, taken from the head's height when the button went on, that puts the
        ///   camera at _crouchHeight (or CrouchHeightOverride) at that moment. From there the view follows the real
        ///   head: leaning down goes lower, stretching goes higher.
        /// </summary>
        private float GetTargetCrouchOffset(float standingCameraHeight)
        {
            if (_eyeHeightOverride.HasValue)
                return Mathf.Max(0f, standingCameraHeight - _eyeHeightOverride.Value);
            if (!_isCrouching)
                return 0f;

            var offset = Mathf.Max(0f, _crouchStandingHeight - (CrouchHeightOverride ?? _crouchHeight));
            // A head held low on top of the button must not take the camera into the floor.
            return Mathf.Min(offset, Mathf.Max(0f, standingCameraHeight - _minCrouchedCameraHeight));
        }

        public void SetEyeHeightOverride(float? meters)
        {
            _eyeHeightOverride = meters;
            _isEyeHeightJumpPending = true;
        }

        public void SetHeightOffset(float meters)
        {
            _heightOffset = meters;
        }

        /// <summary>
        /// XROrigin only takes over a new tracking origin when the XR provider raises trackingOriginUpdated. LinuxXR
        /// doesn't: Sitting (Device) stayed Floor for XROrigin, the eye height was missing and the camera ended at
        /// the floor. The running input subsystem knows the mode in use.
        /// </summary>
        private TrackingOriginModeFlags GetTrackingOriginMode()
        {
            SubsystemManager.GetSubsystems(_inputSubsystems);
            foreach (var inputSubsystem in _inputSubsystems)
            {
                if (inputSubsystem.running)
                    return inputSubsystem.GetTrackingOriginMode();
            }

            return _origin.CurrentTrackingOriginMode;
        }

        public void ApplyComfortSettings(VrSitStand sitStand, VrMoveDirection direction, VrTurnType turn,
            float snapDegrees, float smoothSpeed)
        {
            ApplySitStand(sitStand);

            _moveProvider.forwardSource = direction switch
            {
                VrMoveDirection.LeftController => _leftController,
                VrMoveDirection.RightController => _rightController,
                _ => _camera.transform
            };

            _turnType = turn;
            _snapTurnProvider.turnAmount = snapDegrees;
            _continuousTurnProvider.turnSpeed = smoothSpeed;
            UpdateTurnProviders();
        }

        /// <summary>
        /// Sitting: tracking relative to the HMD start position, lifted to the eye height.
        /// Standing: floor tracking, scaled so that the HMD's current height becomes the eye height (like HVR).
        /// PlayerHeight: floor tracking with the player's real height.
        /// </summary>
        private void ApplySitStand(VrSitStand sitStand)
        {
            var scale = 1f;

            switch (sitStand)
            {
                case VrSitStand.Sitting:
                    _origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Device;
                    _origin.CameraYOffset = _eyeHeight;
                    break;
                case VrSitStand.Standing:
                    _origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
                    var hmdHeight = _camera.transform.localPosition.y;
                    if (hmdHeight >= _minCalibrationHeight)
                        scale = _eyeHeight / hmdHeight;
                    break;
                default:
                    _origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
                    break;
            }

            CameraOffset.localScale = Vector3.one * scale;
        }

        private static int GetCollidingLayers(int layer)
        {
            var mask = 0;
            for (var i = 0; i < 32; i++)
            {
                if (i != layer && !Physics.GetIgnoreLayerCollision(layer, i))
                    mask |= 1 << i;
            }

            return mask;
        }

        private void UpdateTurnProviders()
        {
            _snapTurnProvider.enabled = _turnEnabled && _turnType == VrTurnType.Snap;
            _continuousTurnProvider.enabled = _turnEnabled && _turnType == VrTurnType.Smooth;
        }

        private void ApplyGravity()
        {
            var physicsGravity = Physics.gravity.magnitude;
            _gravityProvider.useGravity = _gravity > 0f;
            _gravityProvider.gravityAccelerationModifier = physicsGravity > 0f ? _gravity / physicsGravity : 0f;
            _gravityProvider.terminalVelocity = _maxFallSpeed;

            _jumpProvider.Gravity = _gravity;

            if (_gravity <= 0f)
                _gravityProvider.ResetFallForce();
        }

        public void SetLedgeHandler(IVrLedgeHandler handler)
        {
            _ledgeHandler = handler;
            _jumpProvider.SetHandler(handler);
        }

        public void SetJumpBackHandler(IVrJumpBackHandler handler)
        {
            _jumpProvider.SetJumpBackHandler(handler);
        }

        /// <summary>
        /// Moves the body by motion (m) at once, stopped by walls - like the leap, the CharacterController moves the
        /// XR Origin with the hands. For a grip that pulls the body (XriInteractableBridge, IVrGripOffset). Without an
        /// enabled CharacterController nothing moves (moving the origin directly would pass through walls), warned
        /// once.
        /// </summary>
        internal void PullBody(Vector3 motion)
        {
            if (_characterController != null && _characterController.enabled)
            {
                _characterController.Move(motion);
                return;
            }

            if (_isPullBodyWarned)
                return;

            _isPullBodyWarned = true;
            Logger.LogWarning("[XRI] A grip wanted to pull the body, but the CharacterController is off: the body " +
                              "stays, the hand grips where it is.", LogCat.VR);
        }

        /// <summary>
        /// Applied by the TeleportationProvider in its next Update(). Teleported is raised once the XRBodyTransformer
        /// moved the rig (same frame). The camera (not the XR Origin) ends up above the position and looks along the rotation.
        /// </summary>
        public void Teleport(Vector3 position, Quaternion rotation)
        {
            // TeleportPlayerTo() passes default(Quaternion) (all 0) when no rotation is given.
            if (rotation == default)
                rotation = Quaternion.identity;

            ReleaseClimb();
            _leapVelocity = Vector3.zero;

            _teleportPosition = position;
            _isTeleportQueued = true;
            _gravityProvider.ResetFallForce();

            _teleportationProvider.QueueTeleportRequest(new TeleportRequest
            {
                destinationPosition = position,
                destinationRotation = rotation,
                matchOrientation = MatchOrientation.TargetUpAndForward,
                requestTime = Time.time
            });
        }

        /// <summary>
        /// The ClimbProvider keeps the hand at its grab point in world space, so it would pull a teleported rig back
        /// to the ladder. Hands holding a ladder therefore let go first.
        /// </summary>
        private void ReleaseClimb()
        {
            // Bounded: one ladder per hand at most.
            for (var i = 0; i < 2 && IsClimbing; i++)
            {
                var climbable = _climbProvider.climbAnchorInteractable;
                if (climbable.interactionManager == null)
                    return;

                climbable.interactionManager.CancelInteractableSelection((IXRSelectInteractable)climbable);
            }
        }

        /// <summary>
        /// XRI defers locomotionEnded until the body transformer applied the queued transformations.
        /// </summary>
        private void OnTeleportLocomotionEnded(LocomotionProvider provider)
        {
            if (!_isTeleportQueued)
                return;

            _isTeleportQueued = false;
            _lastTeleportFrame = Time.frameCount;

            // XRBodyGroundPosition moves the transform directly. Without the sync, the CharacterController would
            // continue from its old position (Physics.autoSyncTransforms is off).
            Physics.SyncTransforms();
            Teleported?.Invoke(_teleportPosition);
        }

        private void AddGrabber(XriGrabberBridge grabber, VrHandSide side)
        {
            if (grabber != null)
                _handGrabbers.Add(grabber);
            else
                Logger.LogError($"[XRI] XriRig has no grabber for the {side} hand. Grabbing won't work.", LogCat.VR);
        }

        /// <summary>
        /// The shown hand: the block hand's root, or the controller without one. The block hand is cached per side.
        /// </summary>
        public Transform GetHandVisual(VrHandSide side)
        {
            var controller = GetController(side);
            if (controller == null)
                return null;

            // The block hand's root (with VrPhysicsHand next to it) - its visual offset keeps it out of walls.
            var blockHand = GetCachedInChildren(_blockHands, side, controller);
            return blockHand != null ? blockHand.transform : controller;
        }

        /// <summary>
        /// The physics body's solid colliders, cached per side: the same list until the physics hand builds a new body.
        /// </summary>
        public IReadOnlyList<Collider> GetHandColliders(VrHandSide side)
        {
            var controller = GetController(side);
            var physicsHand = controller != null ? GetCachedInChildren(_physicsHands, side, controller) : null;
            var body = physicsHand != null ? physicsHand.Body : null;
            if (body == null)
                return Array.Empty<Collider>();

            var index = side == VrHandSide.Left ? 0 : 1;
            var result = _handColliders[index];
            if (_handColliderBodies[index] == body)
                return result;

            _handColliderBodies[index] = body;
            result.Clear();
            foreach (var handCollider in body.GetComponentsInChildren<Collider>(true))
            {
                if (!handCollider.isTrigger)
                    result.Add(handCollider);
            }

            return result;
        }

        private Transform GetController(VrHandSide side)
        {
            return side == VrHandSide.Left ? _leftController : _rightController;
        }

        /// <summary>
        /// The component under the controller, from the cache while it's alive and still under the controller.
        /// </summary>
        private static T GetCachedInChildren<T>(T[] cache, VrHandSide side, Transform controller) where T : Component
        {
            var index = side == VrHandSide.Left ? 0 : 1;
            var cached = cache[index];
            if (cached != null && cached.transform.IsChildOf(controller))
                return cached;

            cached = controller.GetComponentInChildren<T>(true);
            cache[index] = cached;
            return cached;
        }

        /// <summary>
        /// Grabbing and hovering (direct and distance) of both hands. UI pointing keeps working.
        /// Disabling drops what the hands hold: XRI ends the selection of an interactor that may not select
        /// (swimming: as in G1, no items in the hands).
        /// </summary>
        public void SetGrabbingEnabled(bool isEnabled)
        {
            SetGrabbingEnabled(VrHandSide.Left, isEnabled);
            SetGrabbingEnabled(VrHandSide.Right, isEnabled);
        }

        public void SetGrabbingEnabled(VrHandSide side, bool isEnabled)
        {
            var grabber = side == VrHandSide.Left ? _leftGrabber : _rightGrabber;
            if (grabber == null)
                return;

            grabber.Interactor.allowSelect = isEnabled;
            grabber.Interactor.allowHover = isEnabled;
        }

        public bool IsGrabbingEnabled(VrHandSide side)
        {
            var grabber = side == VrHandSide.Left ? _leftGrabber : _rightGrabber;
            return grabber != null && grabber.Interactor.allowSelect;
        }

        public float GetDistanceGrabRange(VrHandSide side)
        {
            var grabber = side == VrHandSide.Left ? _leftGrabber : _rightGrabber;
            return grabber != null ? grabber.DistanceGrabRange : VRConstants.DistanceGrabMaxDistance;
        }

        public void SetDistanceGrabRange(VrHandSide side, float range)
        {
            var grabber = side == VrHandSide.Left ? _leftGrabber : _rightGrabber;
            if (grabber != null)
                grabber.DistanceGrabRange = range;
        }

        public void ResetDistanceGrabRange(VrHandSide side)
        {
            SetDistanceGrabRange(side, VRConstants.DistanceGrabMaxDistance);
        }

        public VrInteractable GetDistanceHovered(VrHandSide side)
        {
            var grabber = side == VrHandSide.Left ? _leftGrabber : _rightGrabber;
            return grabber != null ? grabber.GetHovered() : null;
        }

        public bool TryGetAimRay(VrHandSide side, out Ray ray)
        {
            var grabber = side == VrHandSide.Left ? _leftGrabber : _rightGrabber;
            ray = grabber != null ? grabber.AimRay : default;
            return grabber != null;
        }

        public bool TryDistanceGrabHovered(VrHandSide side)
        {
            var grabber = side == VrHandSide.Left ? _leftGrabber : _rightGrabber;
            return grabber != null && grabber.TrySelectHovered();
        }

        public bool TryGrabIntoHand(VrHandSide side, VrInteractable interactable)
        {
            var grabber = side == VrHandSide.Left ? _leftGrabber : _rightGrabber;
            return grabber != null && grabber.TrySelect(interactable);
        }

        public void Fade(float alpha, float speed)
        {
            if (_screenFade != null)
                _screenFade.Fade(alpha, speed);
        }
    }
}
