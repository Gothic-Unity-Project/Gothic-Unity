using System;
using Gothic.Core;
using Gothic.Core.Logging;
using Gothic.Core.Models.Movement;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Movement;
using Gothic.VR.Domain.Player;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Interaction.Ports;
using Reflex.Attributes;
using UnityEngine;
using UnityEngine.SceneManagement;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Interaction.Components
{
    /// <summary>
    /// The reach of ledge climbing (Docs/ledge-climbing.md): a VrLedgeAnchor follows each empty hand along the
    /// climbable lip it reaches, so that the hand can grip it. What a grip does is VrLedgeClimb's part.
    /// Hints (Gothic.ini ledgeHints): a hand near a climbable lip half closes and ticks once, with ledgeHints Glow a
    /// short strip glows on the lip. Nothing is shown from afar.
    /// Jump reach: in the hero's jump (HeroFallService.Phase Jumping) and _jumpReachGrace after its landing, a hand
    /// reaches lips _jumpReach away. The anchor's grab box stretches to the hand (VrLedgeAnchor.ReachTo), the hints are
    /// on in full, and the grip pulls the body until the hand sits on the lip (IVrRig.MoveBody) - from there the
    /// climb is a normal one. While falling no ledge can be grabbed, like in Gothic (Immersion option ledgeGrabFalling
    /// turns it on, with the normal reach).
    /// Owns whether ledge climbing is on (Climber): VrLedgeClimb and VrLedgeLocomotion work only while the reach does.
    ///
    /// Sits on the player rig. Runs before XRI's interaction manager (-105), so that the anchors are in place when the
    /// hands look for something to grab. Lips count from the floor the player last stood on, a jump doesn't lower
    /// them.
    /// </summary>
    [DefaultExecutionOrder(-150)]
    public class VrLedgeReach : MonoBehaviour
    {
        [Inject] private readonly LedgeService _ledgeService;
        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly HeroFallService _heroFallService;

        [Tooltip("Grab point put on a lip. One is created per hand.")] [SerializeField]
        private VrLedgeAnchor _anchorPrefab;

        [Tooltip("Distance in m between hand and lip from which the hand half closes and ticks.")] [SerializeField]
        private float _touchRange = 0.2f;

        [Tooltip("Distance in m between hand and lip from which the lip's strip starts to glow (Glow).")]
        [SerializeField]
        private float _glowRange = 0.45f;

        [Tooltip("A placed anchor stays while the hand is within its grab box, grown by this margin (m).")]
        [SerializeField]
        private float _anchorKeepMargin = 0.05f;

        [Tooltip("In a jump: distance in m between hand and lip from which the hand can grip it. The lip's grab box " +
                 "stretches to the hand, the grip pulls the body until the hand sits on the lip.")]
        [SerializeField]
        private float _jumpReach = 0.6f;

        [Tooltip("Seconds after a jump's landing in which the jump reach still holds: a grip at the top of a jump " +
                 "that landed a frame early still works.")]
        [SerializeField]
        private float _jumpReachGrace = 0.2f;

        private readonly VrLedgeAnchor[] _anchors = new VrLedgeAnchor[2];
        private readonly VrBlockHand[] _blockHands = new VrBlockHand[2];
        private readonly IVrGrabber[] _grabbers = new IVrGrabber[2];
        private readonly bool[] _isInTouchRange = new bool[2];

        private VrLedgeClimber _climber;
        private bool _isClimberChecked;
        private GameObject _anchorRoot;
        private VrLedgeHint _hint = (VrLedgeHint)VRConstants.LedgeHintsDefaultValue;
        private float _baseFeetY;
        private bool _isGrabWhileFalling = VRConstants.LedgeGrabFallingDefaultValue == 1;
        // The jump reach holds until this time (Time.time), set while jumping.
        private float _jumpReachEndTime = float.MinValue;
        private bool _isJumpReach;
        private bool _isFallBlocked;

        /// <summary>
        /// A hand gripped an anchor. Raised within XRI's select event.
        /// </summary>
        public event Action<VrLedgeAnchor, VrGrabArgs> Grabbed;

        public event Action<VrGrabArgs> Released;

        /// <summary>
        /// The player as climber. null: ledge climbing is off (no IVrRig next to it or no anchor
        /// prefab). Decided once, on the first access.
        /// </summary>
        public VrLedgeClimber Climber
        {
            get
            {
                if (!_isClimberChecked)
                {
                    _isClimberChecked = true;
                    _climber = CreateClimber();
                }

                return _climber;
            }
        }

        /// <summary>
        /// Hides the anchors and hints while true (VrLedgeClimb during a comfort climb).
        /// </summary>
        public bool IsSuspended { get; set; }

        private void Start()
        {
            if (Climber == null)
            {
                enabled = false;
                return;
            }

            CreateAnchors();
            FindHands();
            ReadSettings();

            GlobalEventDispatcher.GothicInisInitialized.AddListener(ReadSettings);
            GlobalEventDispatcher.PlayerPrefUpdated.AddListener(OnPlayerPrefUpdated);
        }

        private void OnDisable()
        {
            if (_anchorRoot == null)
                return;

            HideHand(VrHandSide.Left);
            HideHand(VrHandSide.Right);
        }

        private void OnDestroy()
        {
            GlobalEventDispatcher.GothicInisInitialized.RemoveListener(ReadSettings);
            GlobalEventDispatcher.PlayerPrefUpdated.RemoveListener(OnPlayerPrefUpdated);

            if (_anchorRoot != null)
                Destroy(_anchorRoot);
        }

        private void Update()
        {
            if (IsSuspended)
            {
                HideHand(VrHandSide.Left);
                HideHand(VrHandSide.Right);
                return;
            }

            var rig = _climber.Rig;
            if (rig.IsGrounded && !rig.IsClimbing)
                _baseFeetY = _climber.Feet.y;

            UpdateReachMode(rig);
            UpdateHand(VrHandSide.Left);
            UpdateHand(VrHandSide.Right);
        }

        /// <summary>
        /// The held anchor on the highest lip, null if no hand grips one.
        /// </summary>
        public VrLedgeAnchor GetHeldAnchor()
        {
            VrLedgeAnchor highest = null;
            foreach (var anchor in _anchors)
            {
                if (anchor != null && anchor.IsHeld &&
                    (highest == null || anchor.Info.EdgePoint.y > highest.Info.EdgePoint.y))
                    highest = anchor;
            }

            return highest;
        }

        public void ReleaseAnchors()
        {
            foreach (var anchor in _anchors)
            {
                if (anchor != null && anchor.IsHeld)
                    anchor.Interactable.ForceRelease();
            }
        }

        /// <summary>
        /// Places or hides the hand's anchor and its hints.
        /// </summary>
        private void UpdateHand(VrHandSide side)
        {
            var index = (int)side;
            var anchor = _anchors[index];
            if (anchor.IsHeld)
            {
                SetTouch(side, false);
                anchor.SetGlow(0f);
                return;
            }

            if (_isFallBlocked || !CanReach(side))
            {
                HideHand(side);
                return;
            }

            var hand = GetHand(side).position;
            if (_isJumpReach)
            {
                UpdateJumpReach(side, anchor, hand);
                return;
            }

            if (anchor.IsStretched)
                anchor.ResetReach();

            if (anchor.Contains(hand, _anchorKeepMargin))
            {
                UpdateHints(side, Vector3.Distance(hand, VrLedgeClimber.ClosestOnLip(anchor.Info, hand)));
                return;
            }

            var info = _climber.ProbeAtHand(hand, _baseFeetY);
            var point = VrLedgeClimber.ClosestOnLip(info, hand);
            var distance = Vector3.Distance(hand, point);
            if (!info.IsClimbable || distance > GetPlaceRange())
            {
                HideHand(side);
                return;
            }

            anchor.Place(info, point);
            UpdateHints(side, distance);
        }

        /// <summary>
        /// Jump reach (in a jump and shortly after its landing, not while climbing) and the fall's block (falling,
        /// unless the option allows it). Logged when they change.
        /// </summary>
        private void UpdateReachMode(IVrRig rig)
        {
            var phase = _heroFallService?.Phase ?? HeroAirPhase.Grounded;
            if (phase == HeroAirPhase.Jumping)
                _jumpReachEndTime = Time.time + _jumpReachGrace;
            else if (phase == HeroAirPhase.Falling)
                _jumpReachEndTime = float.MinValue;

            var isJumpReach = !rig.IsClimbing && Time.time <= _jumpReachEndTime;
            if (isJumpReach != _isJumpReach)
            {
                _isJumpReach = isJumpReach;
                Logger.Log(isJumpReach
                    ? $"[Ledge] Jump reach on: lips within {_jumpReach:F2} m of a hand can be gripped."
                    : "[Ledge] Jump reach off.", LogCat.VR);
            }

            var isFallBlocked = phase == HeroAirPhase.Falling && !_isGrabWhileFalling;
            if (isFallBlocked != _isFallBlocked)
            {
                _isFallBlocked = isFallBlocked;
                Logger.Log(isFallBlocked
                    ? "[Ledge] Falling: no ledge can be grabbed (Immersion option ledgeGrabFalling is off)."
                    : "[Ledge] Not falling any more: ledges can be grabbed again.", LogCat.VR);
            }
        }

        /// <summary>
        /// The hand's anchor in the jump reach: kept while the hand stays within the reach of its lip (and beside it,
        /// by the keep margin), else placed on the nearest lip within the reach. Its box stretches to the hand, so the
        /// hand grips from there, and the hints are on in full.
        /// </summary>
        private void UpdateJumpReach(VrHandSide side, VrLedgeAnchor anchor, Vector3 hand)
        {
            if (!anchor.IsWithinReach(hand, _jumpReach, _anchorKeepMargin))
            {
                var info = _climber.ProbeAtHand(hand, _baseFeetY, _jumpReach);
                var point = VrLedgeClimber.ClosestOnLip(info, hand);
                if (!info.IsClimbable || Vector3.Distance(hand, point) > _jumpReach)
                {
                    HideHand(side);
                    return;
                }

                anchor.Place(info, point);
            }

            anchor.ReachTo(hand);
            SetTouch(side, true);
            anchor.SetGlow(_hint == VrLedgeHint.Glow ? 1f : 0f);
        }

        /// <summary>
        /// Raised within XRI's select event, before XRI's ClimbProvider anchors the hand: the grip of a stretched
        /// anchor (jump reach) first pulls the body until the hand sits on the lip, so that the climb holds it there.
        /// </summary>
        private void OnAnchorGrabbed(VrLedgeAnchor anchor, VrGrabArgs args)
        {
            if (anchor.IsStretched)
                PullOntoLip(anchor, args);

            Grabbed?.Invoke(anchor, args);
        }

        /// <summary>
        /// Not while another hand already climbs: the pull would tear that hand off its lip, this one grips where it
        /// is (the climb follows the newest grip).
        /// </summary>
        private void PullOntoLip(VrLedgeAnchor anchor, VrGrabArgs args)
        {
            var rig = _climber.Rig;
            if (args.Kind != VrGrabberKind.Hand)
                return;

            if (rig.IsClimbing)
            {
                Logger.Log($"[Ledge] Jump reach: the {args.HandSide} hand grips the lip at {anchor.Info.EdgePoint} " +
                           "where it is - another hand climbs already.", LogCat.VR);
                return;
            }

            var hand = GetHand(args.HandSide);
            var start = hand.position;
            var offset = anchor.GetGripOffset(start);
            if (offset.sqrMagnitude > 0.0001f)
                rig.MoveBody(offset);

            anchor.ResetReach();
            var pulled = Vector3.Distance(start, hand.position);
            Logger.Log($"[Ledge] Jump reach: the {args.HandSide} hand gripped the lip at {anchor.Info.EdgePoint} " +
                       $"from {offset.magnitude:F2} m, the body was pulled {pulled:F2} m.", LogCat.VR);
        }

        private bool CanReach(VrHandSide side)
        {
            var grabber = _grabbers[(int)side];
            return _climber.Rig.IsGrabbingEnabled(side) && (grabber == null || grabber.Held == null);
        }

        private void UpdateHints(VrHandSide side, float distance)
        {
            SetTouch(side, distance <= _touchRange);

            var glow = _hint == VrLedgeHint.Glow
                ? 1f - Mathf.InverseLerp(_touchRange * 0.5f, _glowRange, distance)
                : 0f;
            _anchors[(int)side].SetGlow(glow);
        }

        private void SetTouch(VrHandSide side, bool isTouching)
        {
            var index = (int)side;
            if (_blockHands[index] != null)
                _blockHands[index].HintCurl = isTouching ? 1f : 0f;

            if (isTouching == _isInTouchRange[index])
                return;

            _isInTouchRange[index] = isTouching;
            if (isTouching)
                GlobalEventDispatcher.LedgeTouched.Invoke(index);
        }

        private void HideHand(VrHandSide side)
        {
            var anchor = _anchors[(int)side];
            if (!anchor.IsHeld)
                anchor.Hide();

            SetTouch(side, false);
        }

        private float GetPlaceRange()
        {
            return _hint == VrLedgeHint.Glow ? Mathf.Max(_touchRange, _glowRange) : _touchRange;
        }

        private Transform GetHand(VrHandSide side)
        {
            return side == VrHandSide.Left ? _climber.Rig.LeftHand : _climber.Rig.RightHand;
        }

        private VrLedgeClimber CreateClimber()
        {
            var rig = GetComponent<IVrRig>();
            if (rig == null || _anchorPrefab == null)
            {
                Logger.LogError($"[Ledge] {name}: {nameof(VrLedgeReach)} needs an IVrRig next to it and an anchor " +
                                "prefab. Ledges can't be climbed.", LogCat.VR);
                return null;
            }

            var layers = VrCollisionPassThrough.GetCollidingLayers(rig.CharacterController.gameObject.layer);
            return new VrLedgeClimber(rig, _ledgeService, layers);
        }

        /// <summary>
        /// The anchors live in the player's scene, not under the rig: they stay where the lip is.
        /// </summary>
        private void CreateAnchors()
        {
            _anchorRoot = new GameObject("Ledge Anchors");
            SceneManager.MoveGameObjectToScene(_anchorRoot, gameObject.scene);

            for (var i = 0; i < _anchors.Length; i++)
            {
                var anchor = Instantiate(_anchorPrefab, _anchorRoot.transform);
                anchor.name = $"Ledge Anchor {(VrHandSide)i}";
                anchor.Interactable.Grabbed += args => OnAnchorGrabbed(anchor, args);
                anchor.Interactable.Released += args => Released?.Invoke(args);
                _anchors[i] = anchor;
            }
        }

        private void FindHands()
        {
            foreach (var blockHand in GetComponentsInChildren<VrBlockHand>(true))
                _blockHands[(int)blockHand.Side] = blockHand;

            foreach (var grabber in _climber.Rig.HandGrabbers)
            {
                if (grabber.Kind == VrGrabberKind.Hand)
                    _grabbers[(int)grabber.HandSide] = grabber;
            }
        }

        private void ReadSettings()
        {
            var gothicIni = _configService.Gothic;
            if (gothicIni == null)
                return;

            _hint = (VrLedgeHint)gothicIni.GetInt(VRConstants.IniNames.LedgeHints,
                VRConstants.LedgeHintsDefaultValue);
            _isGrabWhileFalling = gothicIni.GetInt(VRConstants.IniNames.LedgeGrabFalling,
                VRConstants.LedgeGrabFallingDefaultValue) == 1;
        }

        private void OnPlayerPrefUpdated(string key, object value)
        {
            if (key is VRConstants.IniNames.LedgeHints or VRConstants.IniNames.LedgeGrabFalling)
                ReadSettings();
        }
    }
}
