using Gothic.Core.Logging;
using Gothic.VR.Interaction.Components;
using Gothic.VR.Interaction.Ports;
using Gothic.VR.Interaction.Simulation;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Visuals;
using UnityEngine.XR.Interaction.Toolkit.Transformers;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Interaction.Backends.Xri
{
    /// <summary>
    /// XRGrabInteractable for Gothic items. Adds what XRI lacks compared to HVR:
    /// - BeforeGrabbed: raised (via XriInteractableBridge) before XRI captures the Rigidbody state. Gothic items lie
    ///   kinematic, the game turns physics on there, so that VelocityTracking moves them and they fall when dropped.
    /// - Interpolation while held by a hand, against jitter of velocity tracked items while walking. None while
    ///   socketed, as the slot's transform moves it then.
    /// - Sockets (XriSocketBridge): while only a socket selects the item, XRI neither unparents nor moves it, as
    ///   VrSocketSlot re-parents its VobLoader. A hand grabbing it releases it from the socket first, so that the
    ///   socket restores the hierarchy before the hand's grab starts (HVR order: socket released, then grabbed).
    ///   Hands can't hover or take it while its socket's detection is off (backpack slots while the backpack is on
    ///   the shoulder, like HVR's ParentDisablesGrab).
    /// - A right hand attach transform: XRI holds an item with one static attach pose for both hands, so a pose made
    ///   for the left hand turned the item around in the right one (the backpack).
    ///
    /// Disabled in the prefab. XriInteractableBridge enables it once the runtime colliders exist.
    /// </summary>
    public class GothicGrabInteractable : XRGrabInteractable
    {
        [Tooltip("Rigidbody interpolation while held. Restored on drop.")] [SerializeField]
        private RigidbodyInterpolation _heldInterpolation = RigidbodyInterpolation.Interpolate;

        [Tooltip("While a hand holds it, other hands can neither hover nor take it (the backpack: the other hand " +
                 "takes items out of its slots).")]
        [SerializeField]
        private bool _isOneHandOnly;

        [Tooltip("Attach pose for a right hand (the Attach Transform mirrored). Empty: the Attach Transform is used " +
                 "for both hands.")]
        [SerializeField]
        private Transform _rightHandAttachTransform;

        private XriInteractableBridge _bridge;
        private VrInteractable _vrInteractable;
        private RigidbodyInterpolation _interpolationBeforeGrab;
        private bool _isInterpolationOverridden;
        private bool _isSocketDetach;
        // DropWithoutThrow: the coming Detach leaves the item still.
        private bool _isThrowSkipped;
        // HoldStill: until then the item isn't moved towards the hand.
        private float _holdStillUntil = float.NegativeInfinity;
        private bool _isTwoHandTransformerMissingLogged;
        private static bool _isRigMissingLogged;

        // A hand this close (m) to the item's colliders grabs it when distance grabs are off.
        private const float _nearGrabDistance = 0.25f;
        // The line's end counts as a hit on this item this close (m) to its colliders.
        private const float _rayHitTolerance = 0.05f;

        /// <summary>
        /// false: only a hand right at it grabs it (XriInteractableBridge.IsDistanceGrabbable).
        /// </summary>
        public bool IsDistanceGrabbable { get; set; } = true;

        /// <summary>
        /// See the serialized field (also set at runtime, XriInteractableBridge.IsOneHandOnly).
        /// </summary>
        public bool IsOneHandOnly
        {
            get => _isOneHandOnly;
            set => _isOneHandOnly = value;
        }

        /// <summary>
        /// Selected by a socket only (no hand).
        /// </summary>
        public bool IsSocketed => interactorsSelecting.Count == 1 && interactorsSelecting[0] is XriSocketBridge;

        protected override void Awake()
        {
            base.Awake();
            _bridge = GetComponent<XriInteractableBridge>();
        }

        /// <summary>
        /// Selected by a socket whose detection is off.
        /// </summary>
        private bool IsLockedInSocket => IsSocketed && interactorsSelecting[0] is XriSocketBridge socket &&
                                         !socket.IsDetectionEnabled;

        /// <summary>
        /// In a slot the hand's line may not take from (the player's holsters, the backpack on the shoulder) and the
        /// hand isn't right at it: only the near grab takes it out.
        /// </summary>
        private bool IsOutOfLineReach(IXRInteractor interactor)
        {
            if (!IsSocketed || interactorsSelecting[0] is not XriSocketBridge { IsLineGrabbable: false })
                return false;

            var shownHand = interactor is Component component && component.TryGetComponent(out XriGrabberBridge bridge)
                ? bridge.PhysicsHand
                : null;
            return !IsNear(interactor.transform.position) && (shownHand == null || !IsNear(shownHand.position));
        }

        public override bool IsHoverableBy(IXRHoverInteractor interactor)
        {
            if (interactor is not XriSocketBridge &&
                (IsLockedInSocket || IsHeldByOtherHand(interactor) || IsTooFarFor(interactor) ||
                 IsOutOfLineReach(interactor)))
                return false;

            return base.IsHoverableBy(interactor);
        }

        public override bool IsSelectableBy(IXRSelectInteractor interactor)
        {
            if (interactor is not XriSocketBridge &&
                (IsLockedInSocket || IsHeldByOtherHand(interactor) || IsTooFarFor(interactor) ||
                 IsDistanceGrabOfHeldItem(interactor) || IsOutOfLineReach(interactor) || IsGrabRefused(interactor)))
                return false;

            return base.IsSelectableBy(interactor);
        }

        /// <summary>
        /// VrInteractable.CanGrab says no (a water pipe an NPC smokes). Only for a new grab: XRI asks again while the
        /// hand holds it.
        /// </summary>
        private bool IsGrabRefused(IXRSelectInteractor interactor)
        {
            if (interactorsSelecting.Contains(interactor))
                return false;

            _vrInteractable ??= GetComponent<VrInteractable>();
            var canGrab = _vrInteractable != null ? _vrInteractable.CanGrab : null;
            return canGrab != null && !canGrab();
        }

        /// <summary>
        /// Set up as a handle (VrInteractable.AddHandle, a water pipe's mouthpiece) before its GameObject is activated:
        /// held without being moved (tracking off, kinematic, like a door leaf), never thrown or unparented, only right
        /// at a hand and by one hand at a time.
        /// </summary>
        internal void SetUpAsHandle()
        {
            movementType = MovementType.Kinematic;
            trackPosition = false;
            trackRotation = false;
            trackScale = false;
            throwOnDetach = false;
            unparentTransformOnGrab = false;
            IsDistanceGrabbable = false;
            _isOneHandOnly = true;

            if (TryGetComponent<Rigidbody>(out var body))
            {
                body.isKinematic = true;
                body.useGravity = false;
            }
        }

        /// <summary>
        /// The other hand holds it - this hand grabs it only right at
        /// it, not from afar (the line still hovers it: highlighted, readable).
        /// </summary>
        private bool IsDistanceGrabOfHeldItem(IXRInteractor interactor)
        {
            // Only for a new grab: XRI asks again while the hand holds it, and a hand swinging the item with both hands
            // got more than _nearGrabDistance away from it - XRI let go of it.
            if (interactor is IXRSelectInteractor selector && interactorsSelecting.Contains(selector))
                return false;

            var isHeldByOtherHand = false;
            foreach (var selecting in interactorsSelecting)
            {
                if (selecting is not XriSocketBridge && !ReferenceEquals(selecting, interactor))
                    isHeldByOtherHand = true;
            }
            if (!isHeldByOtherHand)
                return false;

            // Near: the controller or the shown hand (the physical hand can be held at the item, away from the
            // controller - measured from the controller only, the second hand couldn't grab it again right at it).
            var shownHand = interactor is Component component && component.TryGetComponent(out XriGrabberBridge bridge)
                ? bridge.PhysicsHand
                : null;
            return !IsNear(interactor.transform.position) && (shownHand == null || !IsNear(shownHand.position));
        }

        private bool IsNear(Vector3 position)
        {
            return XriColliderUtility.TryGetClosestPoint(this, position, out _, out var distanceSqr) &&
                   distanceSqr <= _nearGrabDistance * _nearGrabDistance;
        }

        private bool IsTooFarFor(IXRInteractor interactor)
        {
            if (IsDistanceGrabbable || isSelected)
                return false;

            return !XriColliderUtility.TryGetClosestPoint(this, interactor.transform.position, out _,
                       out var distanceSqr) || distanceSqr > _nearGrabDistance * _nearGrabDistance;
        }

        /// <summary>
        /// Another hand holds it and this one may not grab it too: one-hand-only items, or VrInteractable's
        /// CanSecondHandGrabAt says no (a bow's string - that hand draws instead of grabbing the bow).
        /// </summary>
        private bool IsHeldByOtherHand(IXRInteractor interactor)
        {
            var isHeldByOther = false;
            foreach (var selecting in interactorsSelecting)
            {
                if (selecting is not XriSocketBridge && !ReferenceEquals(selecting, interactor))
                {
                    isHeldByOther = true;
                    break;
                }
            }

            if (!isHeldByOther)
                return false;
            if (_isOneHandOnly)
                return true;

            _vrInteractable ??= GetComponent<VrInteractable>();
            var canGrabAt = _vrInteractable != null ? _vrInteractable.CanSecondHandGrabAt : null;
            return canGrabAt != null && !canGrabAt(interactor.transform.position);
        }

        public override void ProcessInteractable(XRInteractionUpdateOrder.UpdatePhase updatePhase)
        {
            // The socket's VobLoader holds the item. Late is kept: it finishes a detach after the socket released it.
            if (IsSocketed && updatePhase != XRInteractionUpdateOrder.UpdatePhase.Late)
                return;

            // Held still (a hit-stop): the physics step doesn't track the hand, the item stays where it is.
            if (updatePhase == XRInteractionUpdateOrder.UpdatePhase.Fixed && isSelected &&
                Time.time < _holdStillUntil && TryGetComponent<Rigidbody>(out var body) && !body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
                GetWeight()?.HoldBody();
                return;
            }

            var weight = GetWeight();
            if (weight == null)
            {
                base.ProcessInteractable(updatePhase);
                return;
            }

            if (updatePhase == XRInteractionUpdateOrder.UpdatePhase.Fixed)
            {
                // The physics moves the item to where its weight lets it hang. The hand's pose stays the target, the next
                // frame's transformers start from it.
                var handPose = GetTargetPose();
                SetTargetPose(weight.TurnBody(handPose));
                base.ProcessInteractable(updatePhase);
                SetTargetPose(handPose);
                return;
            }

            base.ProcessInteractable(updatePhase);
            if (updatePhase == XRInteractionUpdateOrder.UpdatePhase.Dynamic)
                weight.Step(GetTargetPose(), GetGripLocalPosition(), transform.lossyScale, Time.time < _holdStillUntil,
                    Time.deltaTime);
        }

        /// <summary>
        /// The weight of the item in the hand, null if it has none right now.
        /// </summary>
        private VrHeldItemWeight GetWeight()
        {
            if (!isSelected || IsSocketed || movementType != MovementType.VelocityTracking)
                return null;

            _vrInteractable ??= GetComponent<VrInteractable>();
            return _vrInteractable == null || _vrInteractable.Weight.IsWeightless ? null : _vrInteractable.Weight;
        }

        /// <summary>
        /// The held item stays where it is for the seconds (a weapon's hit-stop), then follows the hand again.
        /// </summary>
        internal void HoldStill(float seconds)
        {
            _holdStillUntil = Mathf.Max(_holdStillUntil, Time.time + seconds);
        }

        /// <summary>
        /// Where the item is held, in its local space: the hand's grip, with two hands the middle between both.
        /// </summary>
        private Vector3 GetGripLocalPosition()
        {
            var sum = Vector3.zero;
            foreach (var interactor in interactorsSelecting)
                sum += transform.InverseTransformPoint(GetAttachTransform(interactor).position);
            return sum / Mathf.Max(1, interactorsSelecting.Count);
        }

        protected override void OnSelectEntering(SelectEnterEventArgs args)
        {
            if (args.interactorObject is not XriSocketBridge)
                ReleaseFromSockets();
            // A drop that was refused doesn't take away the next throw.
            _isThrowSkipped = false;

            // Before base: XRGrabInteractable.Grab() stores isKinematic, which it restores on drop.
            if (_bridge != null)
                _bridge.OnSelectEntering(args);

            base.OnSelectEntering(args);
        }

        protected override void OnSelectEntered(SelectEnterEventArgs args)
        {
            base.OnSelectEntered(args);
            if (interactorsSelecting.Count > 1)
                UseTwoHandTransformer();
            else if (args.interactorObject is not XriSocketBridge)
                BeginWeight(args.interactorObject);
        }

        /// <summary>
        /// Two hands move the item like HVR (GothicTwoHandGrabTransformer) -
        /// XRI's general transformer (it registers itself for two hands too) turned the item towards the second
        /// controller, the ghost hand.
        /// </summary>
        private void UseTwoHandTransformer()
        {
            if (!TryGetComponent<GothicTwoHandGrabTransformer>(out _))
            {
                // Its prefab has none (tests build theirs in code): XRI's general transformer holds it with two hands.
                if (!_isTwoHandTransformerMissingLogged)
                {
                    _isTwoHandTransformerMissingLogged = true;
                    Logger.LogWarning($"[XRI] {name}: no {nameof(GothicTwoHandGrabTransformer)} - two hands use " +
                                      "XRI's general transformer.", LogCat.VR);
                }
                return;
            }

            foreach (var transformer in GetComponents<XRGeneralGrabTransformer>())
                RemoveMultipleGrabTransformer(transformer);
        }

        /// <summary>
        /// _rightHandAttachTransform instead of the static Attach Transform for a right hand. XRI's own choices stay:
        /// dynamic attach, the second hand's attach and the visual attach transform. Sockets have no handedness.
        /// </summary>
        public override Transform GetAttachTransform(IXRInteractor interactor)
        {
            var attach = base.GetAttachTransform(interactor);
            if (_rightHandAttachTransform == null || attach != attachTransform || interactor == null ||
                interactor.handedness != InteractorHandedness.Right)
                return attach;

            return _rightHandAttachTransform;
        }

        /// <summary>
        /// Grabbed from afar, the item is held where the hand's line hit it (the
        /// hilt or the blade) and comes to the hand with that spot - XRI took the item's spot nearest to the hand.
        /// </summary>
        protected override void InitializeDynamicAttachPose(IXRSelectInteractor interactor,
            Transform dynamicAttachTransform)
        {
            base.InitializeDynamicAttachPose(interactor, dynamicAttachTransform);
            if (interactor is not NearFarInteractor nearFar)
                return;

            var isFar = nearFar.selectionRegion.Value == NearFarInteractor.Region.Far ||
                        Vector3.Distance(nearFar.transform.position, transform.position) > _nearGrabDistance;
            if (!isFar || nearFar.TryGetCurveEndPoint(out var hitPoint, false, false) != EndPointType.ValidCastHit)
                return;

            // Only a hit on this item (the line may end behind it).
            if (!XriColliderUtility.TryGetClosestPoint(this, hitPoint, out _, out var distanceSqr) ||
                distanceSqr > _rayHitTolerance * _rayHitTolerance)
                return;

            dynamicAttachTransform.position = hitPoint;
        }

        protected override void OnSelectExiting(SelectExitEventArgs args)
        {
            _isSocketDetach = args.interactorObject is XriSocketBridge;
            base.OnSelectExiting(args);
        }

        protected override void OnSelectExited(SelectExitEventArgs args)
        {
            base.OnSelectExited(args);
            if (!isSelected && _vrInteractable != null)
                _vrInteractable.Weight.End();
        }

        /// <summary>
        /// The item hangs in the player's tracking space: walking, turning and teleports don't swing it.
        /// </summary>
        private void BeginWeight(IXRSelectInteractor hand)
        {
            _vrInteractable ??= GetComponent<VrInteractable>();
            if (_vrInteractable == null)
                return;

            var space = hand.transform.GetComponentInParent<IVrRig>()?.TrackingSpace;
            if (space == null && !_isRigMissingLogged)
            {
                _isRigMissingLogged = true;
                Logger.LogWarning($"[XRI] {name}: no {nameof(IVrRig)} above {hand.transform.name} - walking swings the " +
                                  "held item's weight.", LogCat.VR);
            }
            _vrInteractable.Weight.Begin(space);
        }

        protected override void Grab()
        {
            if (!IsSocketed)
            {
                base.Grab();
                return;
            }

            var isUnparenting = unparentTransformOnGrab;
            unparentTransformOnGrab = false;
            base.Grab();
            unparentTransformOnGrab = isUnparenting;
        }

        /// <summary>
        /// Lets go from every grabber without a throw: the item falls from where it is, still (XriInteractableBridge.
        /// Drop). XRI computes the throw on the release and applies it in Detach, late in the same frame.
        /// </summary>
        internal void DropWithoutThrow()
        {
            if (!isSelected || interactionManager == null)
                return;

            _isThrowSkipped = true;
            interactionManager.CancelInteractableSelection((IXRSelectInteractable)this);
        }

        protected override void Detach()
        {
            var isThrowSkipped = _isThrowSkipped;
            _isThrowSkipped = false;

            // No throw out of a socket (and no warning for kinematic items).
            if (_isSocketDetach)
            {
                _isSocketDetach = false;
                return;
            }

            // Kinematic leaves (doors, chest lids: VrHinge swings them on itself) aren't thrown either.
            if (TryGetComponent<Rigidbody>(out var body) && body.isKinematic)
                return;

            // Velocity tracking moved the item with the hand's speed - it keeps none of it.
            if (isThrowSkipped)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
                return;
            }

            base.Detach();
        }

        protected override void SetupRigidbodyGrab(Rigidbody rigidbody)
        {
            // XRI calls it again when the movement type changes while held.
            if (!_isInterpolationOverridden)
            {
                _interpolationBeforeGrab = rigidbody.interpolation;
                _isInterpolationOverridden = true;
            }

            base.SetupRigidbodyGrab(rigidbody);

            // A socketed item moves with its slot's transform (holsters, backpack on the shoulder). Interpolation
            // would keep writing the Rigidbody's stale pose over it.
            rigidbody.interpolation = IsSocketed ? RigidbodyInterpolation.None : _heldInterpolation;
        }

        protected override void SetupRigidbodyDrop(Rigidbody rigidbody)
        {
            base.SetupRigidbodyDrop(rigidbody);
            if (!_isInterpolationOverridden)
                return;

            rigidbody.interpolation = _interpolationBeforeGrab;
            _isInterpolationOverridden = false;
        }

        private void ReleaseFromSockets()
        {
            if (interactionManager == null)
                return;

            for (var i = interactorsSelecting.Count - 1; i >= 0; i--)
            {
                if (interactorsSelecting[i] is XriSocketBridge socket)
                    interactionManager.SelectExit((IXRSelectInteractor)socket, (IXRSelectInteractable)this);
            }
        }
    }
}
