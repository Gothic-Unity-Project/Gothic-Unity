using Gothic.Core.Logging;
using Gothic.VR.Interaction.Components;
using Gothic.VR.Interaction.Ports;
using Gothic.VR.Interaction.Simulation;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Interaction.Backends.Xri
{
    /// <summary>
    /// Executes a held item's weight (VrHeldItemWeight, which decides) in XRI's grab of GothicGrabInteractable, which
    /// owns it and calls BeforeProcess / AfterProcess around XRGrabInteractable.ProcessInteractable per phase.
    /// It relies on XRI's update order (XRInteractionManager): per rendered frame Dynamic (the transformers compute the
    /// target pose from the hand), OnBeforeRender and Late (Detach of a release); per physics step before it, Fixed
    /// (velocity tracking moves the Rigidbody towards the target pose). So:
    /// - Fixed: the body is moved to where the weight lets it hang (TurnBody), the hand's pose stays the target the
    ///   next Dynamic's transformers start from. During a hit-stop (IsHeldStill) XRI doesn't process Fixed at all,
    ///   the body stays where it is (HoldBody).
    /// - Dynamic: after XRI set the target pose, the weight is stepped with it (once per rendered frame, like the hand
    ///   is tracked).
    /// </summary>
    internal sealed class XriHeldWeightDriver
    {
        private readonly XRGrabInteractable _interactable;
        private VrInteractable _vrInteractable;
        private static bool _isRigMissingLogged;

        // Set by BeforeProcess for AfterProcess of the same phase.
        private VrHeldItemWeight _processedWeight;
        private Pose _handPose;

        public XriHeldWeightDriver(XRGrabInteractable interactable)
        {
            _interactable = interactable;
        }

        private VrInteractable VrInteractable => _vrInteractable ??= _interactable.GetComponent<VrInteractable>();

        /// <summary>
        /// The first hand took the item. It hangs in the player's tracking space: walking, turning and teleports don't
        /// swing it.
        /// </summary>
        public void Begin(IXRSelectInteractor hand)
        {
            if (VrInteractable == null)
                return;

            var space = hand.transform.GetComponentInParent<IVrRig>()?.TrackingSpace;
            if (space == null && !_isRigMissingLogged)
            {
                _isRigMissingLogged = true;
                Logger.LogWarning($"[XRI] {_interactable.name}: no {nameof(IVrRig)} above {hand.transform.name} - " +
                                  "walking swings the held item's weight.", LogCat.VR);
            }
            VrInteractable.Weight.Begin(space);
        }

        /// <summary>
        /// Nothing holds the item any more: the next grab starts weightless.
        /// </summary>
        public void End()
        {
            if (VrInteractable != null)
                VrInteractable.Weight.End();
        }

        /// <summary>
        /// Before XRI processes the phase. false: XRI must not process it (a hit-stop's physics step).
        /// </summary>
        public bool BeforeProcess(XRInteractionUpdateOrder.UpdatePhase updatePhase, bool isSocketed)
        {
            _processedWeight = null;

            // Held still (a hit-stop, VrHeldItemWeight.HoldStill): the physics step doesn't track the hand, the item
            // stays where it is.
            if (updatePhase == XRInteractionUpdateOrder.UpdatePhase.Fixed && _interactable.isSelected &&
                IsHeldStill() && _interactable.TryGetComponent<Rigidbody>(out var body) && !body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
                GetWeight(isSocketed)?.HoldBody();
                return false;
            }

            _processedWeight = GetWeight(isSocketed);
            if (_processedWeight != null && updatePhase == XRInteractionUpdateOrder.UpdatePhase.Fixed)
            {
                // The physics moves the item to where its weight lets it hang. The hand's pose stays the target, the
                // next frame's transformers start from it (AfterProcess).
                _handPose = _interactable.GetTargetPose();
                _interactable.SetTargetPose(_processedWeight.TurnBody(_handPose));
            }
            return true;
        }

        /// <summary>
        /// After XRI processed the phase (only if BeforeProcess returned true).
        /// </summary>
        public void AfterProcess(XRInteractionUpdateOrder.UpdatePhase updatePhase)
        {
            var weight = _processedWeight;
            _processedWeight = null;
            if (weight == null)
                return;

            if (updatePhase == XRInteractionUpdateOrder.UpdatePhase.Fixed)
                _interactable.SetTargetPose(_handPose);
            else if (updatePhase == XRInteractionUpdateOrder.UpdatePhase.Dynamic)
                weight.Step(_interactable.GetTargetPose(), GetGripLocalPosition(), _interactable.transform.lossyScale,
                    Time.deltaTime);
        }

        /// <summary>
        /// The weight of the item in the hand, null if it has none right now.
        /// </summary>
        private VrHeldItemWeight GetWeight(bool isSocketed)
        {
            if (!_interactable.isSelected || isSocketed ||
                _interactable.movementType != XRBaseInteractable.MovementType.VelocityTracking)
                return null;

            return VrInteractable == null || VrInteractable.Weight.IsWeightless ? null : VrInteractable.Weight;
        }

        private bool IsHeldStill()
        {
            return VrInteractable != null && VrInteractable.Weight.IsHeldStill;
        }

        /// <summary>
        /// Where the item is held, in its local space: the hand's grip, with two hands the middle between both.
        /// </summary>
        private Vector3 GetGripLocalPosition()
        {
            var transform = _interactable.transform;
            var interactors = _interactable.interactorsSelecting;
            var sum = Vector3.zero;
            for (var i = 0; i < interactors.Count; i++)
                sum += transform.InverseTransformPoint(_interactable.GetAttachTransform(interactors[i]).position);
            return sum / Mathf.Max(1, interactors.Count);
        }
    }
}
