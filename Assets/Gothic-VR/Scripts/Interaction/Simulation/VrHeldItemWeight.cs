using Gothic.VR.Interaction.Models;
using UnityEngine;

namespace Gothic.VR.Interaction.Simulation
{
    /// <summary>
    /// The weight of a held item in the hand (VrInteractable.Weight): what it weighs (Set, decided by the game), how it
    /// hangs (VrItemWeightSimulation) and how much of that the hand shows. One owner for the physics body (the XRI grab
    /// moves it to Turn) and the shown item and hand (VrPhysicsHand).
    /// </summary>
    public class VrHeldItemWeight
    {
        // Degrees the weight can turn the item out of the hand - about what a wrist bends.
        private const float _maxTilt = 35f;

        // The hand only shows the weight a little, it stays the player's: pulled the way the item hangs (m per m the
        // item's direction is off, and the most) and turned with it (a share of the tilt, and the most in degrees).
        private const float _handPullShare = 0.06f;
        private const float _maxHandPull = 0.03f;
        private const float _handTiltShare = 0.3f;
        private const float _maxHandTilt = 10f;

        // Degrees of tilt from which the hand is shown on the item's grip instead of at the controller.
        private const float _minShownTilt = 0.5f;

        // Degrees a blocked item presses on into what blocks it.
        private const float _maxBlockedLead = 10f;

        // Meters the grip moves on the item before it counts as held at another place (a second hand).
        private const float _regripDistance = 0.005f;

        private readonly VrItemWeightSimulation _simulation = new();
        private VrItemWeight _weight;
        private Transform _space;
        private bool _isHeld;
        private bool _hasGrip;
        // Grip and grip -> center of mass in the item's space, with its scale.
        private Vector3 _grip;
        private Vector3 _centerDirection;
        // The item's rotation in _space after the last step.
        private Quaternion _itemRotation;
        // The tilt the physics body was moved to in the last physics step and the one before: while the hand follows the
        // body (after XRI's step), the body still is where the one before put it.
        private Quaternion _appliedTilt = Quaternion.identity;
        private Quaternion _bodyTilt = Quaternion.identity;

        public bool IsWeightless => _weight.IsWeightless;

        /// <summary>
        /// How the weight turns the item out of the hand's pose, in the item's own space.
        /// </summary>
        public Quaternion Tilt { get; private set; } = Quaternion.identity;

        public bool IsTilted => Quaternion.Angle(Tilt, Quaternion.identity) > _minShownTilt;

        /// <summary>
        /// default: weightless, the item is always exactly in the hand.
        /// </summary>
        public void Set(VrItemWeight weight)
        {
            _weight = weight;
            if (weight.IsWeightless)
                Clear();
        }

        /// <summary>
        /// The first hand took the item. space: the player's tracking space.
        /// </summary>
        public void Begin(Transform space)
        {
            Clear();
            _space = space;
            _isHeld = true;
        }

        /// <summary>
        /// Nothing holds the item any more.
        /// </summary>
        public void End()
        {
            Clear();
            _space = null;
            _isHeld = false;
        }

        /// <summary>
        /// Every rendered frame while held. handPose: the item as the hand(s) hold it, gripLocal: where, in the item's
        /// local space (two hands: the middle between them), scale: the item's. isHeldStill: a hit-stop.
        /// </summary>
        public void Step(Pose handPose, Vector3 gripLocal, Vector3 scale, bool isHeldStill, float deltaTime)
        {
            if (!_isHeld || _weight.IsWeightless)
                return;

            var grip = Vector3.Scale(gripLocal, scale);
            var toCenter = Vector3.Scale(_weight.CenterOfMass, scale) - grip;
            var lever = toCenter.magnitude;
            var toSpace = _space != null ? Quaternion.Inverse(_space.rotation) : Quaternion.identity;
            var handRotation = toSpace * handPose.rotation;
            var gripPosition = handPose.position + handPose.rotation * grip;
            if (_space != null)
                gripPosition = _space.InverseTransformPoint(gripPosition);

            var isRegrip = _hasGrip && (grip - _grip).sqrMagnitude > _regripDistance * _regripDistance;
            _grip = grip;
            _centerDirection = lever > 0f ? toCenter / lever : Vector3.forward;
            var target = handRotation * _centerDirection;
            // Another hand took it or let go: it hangs on as it is, from its new grip.
            if (isRegrip)
                _simulation.Regrip(_itemRotation * _centerDirection, target, gripPosition, deltaTime);
            _hasGrip = true;

            var direction = _simulation.Step(_weight, target, lever, gripPosition, _maxTilt, isHeldStill, deltaTime);
            _itemRotation = Quaternion.FromToRotation(target, direction) * handRotation;
            Tilt = Quaternion.Inverse(handRotation) * _itemRotation;
        }

        /// <summary>
        /// Something solid holds the item where its body is: it loses its momentum and presses on towards the hand, by at
        /// most _maxBlockedLead.
        /// </summary>
        internal void Block(Quaternion bodyRotation)
        {
            if (!_hasGrip || _weight.IsWeightless)
                return;

            var toSpace = _space != null ? Quaternion.Inverse(_space.rotation) : Quaternion.identity;
            _simulation.Block(toSpace * bodyRotation * _centerDirection, _maxBlockedLead);
        }

        /// <summary>
        /// The item as the hand(s) hold it -> as it hangs: turned around the grip and pulled a little.
        /// </summary>
        public Pose Turn(Pose handPose)
        {
            if (!_hasGrip)
                return handPose;

            var rotation = handPose.rotation * Tilt;
            return new Pose(handPose.position + handPose.rotation * (_grip + GetPull(Tilt)) - rotation * _grip,
                rotation);
        }

        /// <summary>
        /// The other way round for the physics body: how the hand(s) hold it while it is there. Exactly what TurnBody
        /// added comes off again - a hand held back by a blocked item follows its body, what was left over added up with
        /// every physics step until the hand let go.
        /// </summary>
        public Pose GetHandPoseOfBody(Pose bodyPose)
        {
            if (!_hasGrip)
                return bodyPose;

            var rotation = bodyPose.rotation * Quaternion.Inverse(_bodyTilt);
            return new Pose(bodyPose.position + bodyPose.rotation * _grip - rotation * (_grip + GetPull(_bodyTilt)),
                rotation);
        }

        private Vector3 GetPull(Quaternion tilt)
        {
            return Vector3.ClampMagnitude((tilt * _centerDirection - _centerDirection) * _handPullShare, _maxHandPull);
        }

        /// <summary>
        /// Turn for the physics body, once per physics step.
        /// </summary>
        public Pose TurnBody(Pose handPose)
        {
            _bodyTilt = _appliedTilt;
            _appliedTilt = Tilt;
            return Turn(handPose);
        }

        /// <summary>
        /// Instead of TurnBody in a physics step that leaves the body where it is (a hit-stop).
        /// </summary>
        public void HoldBody()
        {
            _bodyTilt = _appliedTilt;
        }

        /// <summary>
        /// The rotation the shown hand is turned by, from the shown item's: it follows only a little of the tilt.
        /// </summary>
        public Quaternion GetHandItemRotation(Quaternion itemRotation)
        {
            var angle = Quaternion.Angle(Tilt, Quaternion.identity);
            if (angle < _minShownTilt)
                return itemRotation;

            var handTilt = Quaternion.Slerp(Quaternion.identity, Tilt, Mathf.Min(_handTiltShare, _maxHandTilt / angle));
            return itemRotation * Quaternion.Inverse(Tilt) * handTilt;
        }

        private void Clear()
        {
            _simulation.Reset();
            _hasGrip = false;
            _appliedTilt = Quaternion.identity;
            Tilt = Quaternion.identity;
            _bodyTilt = Quaternion.identity;
        }
    }
}
