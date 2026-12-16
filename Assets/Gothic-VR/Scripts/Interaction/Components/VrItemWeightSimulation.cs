using Gothic.VR.Interaction.Models;
using UnityEngine;

namespace Gothic.VR.Interaction.Components
{
    /// <summary>
    /// How a held item hangs in the hand by its weight: the grip stays in the hand, the direction from the grip to the
    /// item's center of mass is turned towards where the hand wants it - with no more than the hand's torque, against
    /// gravity and the item's own momentum. A well balanced sword is simply there. A heavy axe head sinks fast, is
    /// lifted slowly, stays behind a fast swing and goes on when the hand stops.
    /// In a space that moves with the player (the rig's tracking space, y up): walking and turning don't swing it.
    /// Stepped once per physics step. No allocations.
    /// </summary>
    public class VrItemWeightSimulation
    {
        // How fast (1/s) what is left of the way to the hand is closed while the hand is strong enough.
        private const float _followRate = 25f;
        // The share of the hand's torque that is always left to brake: the item still comes to rest.
        private const float _minBrakeShare = 0.15f;
        // The hand always holds at least this share of the item's own pull, so it never just dangles.
        private const float _minHoldShare = 0.5f;
        // How much of the hand's acceleration the item feels. The tracked hand has no weight in it: all of it made the
        // head lash around.
        private const float _inertiaShare = 0.5f;
        private const float _maxGripAcceleration = 40f;
        // Below this distance (m) between grip and center of mass there is nothing to swing.
        private const float _minLever = 0.02f;

        private Vector3 _direction;
        private Vector3 _angularVelocity;
        private Vector3 _lastTarget;
        private Vector3 _lastGripPosition;
        private Vector3 _lastGripVelocity;
        // Steps since Reset: the first gives no speed yet, the second no acceleration.
        private int _steps;

        /// <summary>
        /// The next step starts right in the hand (a new grab, other hands, a teleport).
        /// </summary>
        public void Reset()
        {
            _steps = 0;
        }

        /// <summary>
        /// One physics step. target: the direction grip -> center of mass as the hand holds it (unit vector), lever: that
        /// distance (m), maxAngle: the most the item can hang away from the hand (degrees, the wrist's reach).
        /// isHeldStill: it stays where it is (hit-stop). Returns the item's direction.
        /// </summary>
        public Vector3 Step(in VrItemWeight weight, Vector3 target, float lever, Vector3 gripPosition, float maxAngle,
            bool isHeldStill, float deltaTime)
        {
            if (_steps == 0 || weight.IsWeightless || lever < _minLever || deltaTime <= 0f)
            {
                _direction = target;
                _angularVelocity = Vector3.zero;
                _lastGripVelocity = Vector3.zero;
                Remember(target, gripPosition);
                return _direction;
            }

            var gripVelocity = (gripPosition - _lastGripPosition) / deltaTime;
            var gripAcceleration = _steps < 2
                ? Vector3.zero
                : Vector3.ClampMagnitude((gripVelocity - _lastGripVelocity) / deltaTime, _maxGripAcceleration);
            var targetVelocity = GetTurn(_lastTarget, target) / deltaTime;
            if (isHeldStill)
            {
                _angularVelocity = Vector3.zero;
            }
            else
            {
                Turn(weight, lever, gripAcceleration, targetVelocity, deltaTime);
                LimitAngle(target, targetVelocity, maxAngle);
            }

            _lastGripVelocity = gripVelocity;
            Remember(target, gripPosition);
            return _direction;
        }

        /// <summary>
        /// Something solid holds the item: it is where the physics left it, without momentum.
        /// </summary>
        public void Block(Vector3 direction)
        {
            if (_steps == 0)
                return;

            _direction = direction;
            _angularVelocity = Vector3.zero;
        }

        private void Turn(in VrItemWeight weight, float lever, Vector3 gripAcceleration, Vector3 targetVelocity,
            float deltaTime)
        {
            var inertia = weight.Mass * (lever * lever + weight.Spread * weight.Spread);
            var leverMass = weight.Mass * lever;

            // Gravity and the hand's own movement pull at the center of mass.
            var pull = Physics.gravity.magnitude * Vector3.down - gripAcceleration * _inertiaShare;
            var pullAcceleration = Vector3.Cross(_direction, pull) * (leverMass / inertia);

            var handTorque = Mathf.Max(weight.HandTorque, _minHoldShare * leverMass * Physics.gravity.magnitude);
            var maxAcceleration = handTorque / inertia;

            // As fast towards the hand as it can still be stopped there: with what the hand has left against the pull.
            // From where the hand was in the last step - its movement since then is targetVelocity.
            var turn = GetTurn(_direction, _lastTarget);
            var angle = turn.magnitude;
            var wanted = targetVelocity;
            if (angle > 0.0001f)
            {
                var axis = turn / angle;
                var brake = Mathf.Max(maxAcceleration - Vector3.Dot(pullAcceleration, axis),
                    _minBrakeShare * maxAcceleration);
                wanted += axis * Mathf.Min(_followRate * angle, Mathf.Sqrt(2f * brake * angle));
            }

            var handAcceleration = Vector3.ClampMagnitude(
                (wanted - _angularVelocity) / deltaTime - pullAcceleration, maxAcceleration);
            _angularVelocity += (handAcceleration + pullAcceleration) * deltaTime;
            // Around the item's own axis the hand simply turns it.
            _angularVelocity -= Vector3.Project(_angularVelocity, _direction);

            var step = _angularVelocity.magnitude * deltaTime;
            if (step > 0f)
                _direction = (Quaternion.AngleAxis(step * Mathf.Rad2Deg, _angularVelocity) * _direction).normalized;
        }

        private void LimitAngle(Vector3 target, Vector3 targetVelocity, float maxAngle)
        {
            if (Vector3.Angle(target, _direction) <= maxAngle)
                return;

            _direction = Vector3.RotateTowards(target, _direction, maxAngle * Mathf.Deg2Rad, 0f).normalized;
            _angularVelocity = targetVelocity;
        }

        private void Remember(Vector3 target, Vector3 gripPosition)
        {
            _lastTarget = target;
            _lastGripPosition = gripPosition;
            _steps = Mathf.Min(_steps + 1, 2);
        }

        /// <summary>
        /// The turn from one direction to the other as axis * angle (radians).
        /// </summary>
        private static Vector3 GetTurn(Vector3 from, Vector3 to)
        {
            var cross = Vector3.Cross(from, to);
            var sin = cross.magnitude;
            if (sin < 0.00001f)
                return Vector3.zero;
            return cross / sin * Mathf.Atan2(sin, Vector3.Dot(from, to));
        }
    }
}
