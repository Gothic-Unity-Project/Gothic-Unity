using Gothic.VR.Interaction.Models;
using UnityEngine;

namespace Gothic.VR.Interaction.Simulation
{
    /// <summary>
    /// How a held item hangs in the hand by its weight: the grip stays in the hand, the direction from the grip to the
    /// item's center of mass is turned towards where the hand wants it - with no more than the hand's torque, against
    /// gravity and the item's own momentum. A well balanced sword is simply there. A heavy axe head sinks fast, is
    /// lifted slowly, stays behind a fast swing and goes on when the hand stops.
    /// In a space that moves with the player (the rig's tracking space, y up): walking and turning don't swing it.
    /// Stepped once per rendered frame, like the hand is tracked: measured per physics step (50 Hz) a steady hand came in
    /// jerks of one or two frames. No allocations. Owned by VrHeldItemWeight.
    /// </summary>
    public class VrItemWeightSimulation
    {
        // Long frames are simulated in parts of at most this many seconds.
        private const float _maxPart = 0.01f;
        private const int _maxParts = 12;
        // How fast (1/s) what is left of the way to the hand is closed while the hand is strong enough.
        private const float _followRate = 25f;
        // The share of the hand's torque that is always left to brake: the item still comes to rest.
        private const float _minBrakeShare = 0.15f;
        // The hand always holds at least this share of the item's own pull, so it never just dangles.
        private const float _minHoldShare = 0.5f;
        // How much of the hand's acceleration the item feels. The tracked hand has no weight in it: all of it made the
        // head lash around. Measured over _accelerationSeconds, tracking jitter is no acceleration.
        private const float _inertiaShare = 0.5f;
        private const float _accelerationSeconds = 0.04f;
        private const float _maxGripAcceleration = 40f;
        // Below this distance (m) between grip and center of mass there is nothing to swing.
        private const float _minLever = 0.02f;

        private Vector3 _direction;
        private Vector3 _angularVelocity;
        private Vector3 _lastTarget;
        private Vector3 _targetVelocity;
        private Vector3 _lastGripPosition;
        private Vector3 _gripVelocity;
        private bool _isRunning;
        private bool _hasGripVelocity;

        /// <summary>
        /// The next step starts right in the hand.
        /// </summary>
        public void Reset()
        {
            _isRunning = false;
        }

        /// <summary>
        /// The item is held at another place now (a second hand took it or let go), in this direction from there. It is
        /// rigid: it turns on as fast as before. The grip's jump is no movement of the hand. Before Step, with its values.
        /// </summary>
        public void Regrip(Vector3 direction, Vector3 target, Vector3 gripPosition, float deltaTime)
        {
            _direction = direction;
            _lastTarget = GetTurned(target, -_targetVelocity, deltaTime);
            _lastGripPosition = gripPosition - _gripVelocity * deltaTime;
        }

        /// <summary>
        /// Something solid holds the item in this direction: it loses its momentum and still presses towards where it
        /// wants to be, by at most maxAngle (degrees). Simply taking the solid's direction gave way more and more.
        /// </summary>
        public void Block(Vector3 direction, float maxAngle)
        {
            if (!_isRunning)
                return;

            if (Vector3.Angle(direction, _direction) > maxAngle)
                _direction = Vector3.RotateTowards(direction, _direction, maxAngle * Mathf.Deg2Rad, 0f).normalized;
            _angularVelocity = Vector3.zero;
        }

        /// <summary>
        /// One rendered frame. target: the direction grip -> center of mass as the hand holds it (unit vector), lever:
        /// that distance (m), maxAngle: the most the item can hang away from the hand (degrees). isHeldStill: it stays
        /// where it is and loses its momentum (hit-stop). Returns the item's direction.
        /// </summary>
        public Vector3 Step(in VrItemWeight weight, Vector3 target, float lever, Vector3 gripPosition, float maxAngle,
            bool isHeldStill, float deltaTime)
        {
            if (deltaTime <= 0f && _isRunning)
                return _direction;

            if (!_isRunning || weight.IsWeightless || lever < _minLever)
            {
                _isRunning = true;
                _direction = target;
                _angularVelocity = Vector3.zero;
                _targetVelocity = Vector3.zero;
                _gripVelocity = Vector3.zero;
                _hasGripVelocity = false;
                _lastTarget = target;
                _lastGripPosition = gripPosition;
                return _direction;
            }

            var gripAcceleration = UpdateGripVelocity(gripPosition, deltaTime);
            _targetVelocity = GetTurn(_lastTarget, target) / deltaTime;
            if (isHeldStill)
            {
                _angularVelocity = Vector3.zero;
            }
            else
            {
                var parts = Mathf.Clamp(Mathf.CeilToInt(deltaTime / _maxPart), 1, _maxParts);
                var part = deltaTime / parts;
                for (var i = 0; i < parts; i++)
                    Turn(weight, GetTurned(_lastTarget, _targetVelocity, part * i), lever, gripAcceleration,
                        _targetVelocity, part);
                LimitAngle(target, _targetVelocity, maxAngle);
            }

            _lastTarget = target;
            _lastGripPosition = gripPosition;
            return _direction;
        }

        private Vector3 UpdateGripVelocity(Vector3 gripPosition, float deltaTime)
        {
            var velocity = (gripPosition - _lastGripPosition) / deltaTime;
            if (!_hasGripVelocity)
            {
                _hasGripVelocity = true;
                _gripVelocity = velocity;
                return Vector3.zero;
            }

            var acceleration = (velocity - _gripVelocity) / Mathf.Max(_accelerationSeconds, deltaTime);
            _gripVelocity += acceleration * deltaTime;
            return Vector3.ClampMagnitude(acceleration, _maxGripAcceleration);
        }

        private void Turn(in VrItemWeight weight, Vector3 target, float lever, Vector3 gripAcceleration,
            Vector3 targetVelocity, float deltaTime)
        {
            var inertia = weight.Mass * (lever * lever + weight.Spread * weight.Spread);
            var leverMass = weight.Mass * lever;

            // Gravity and the hand's own movement pull at the center of mass.
            var pull = Physics.gravity.magnitude * Vector3.down - gripAcceleration * _inertiaShare;
            var pullAcceleration = Vector3.Cross(_direction, pull) * (leverMass / inertia);

            var handTorque = Mathf.Max(weight.HandTorque, _minHoldShare * leverMass * Physics.gravity.magnitude);
            var maxAcceleration = handTorque / inertia;

            // As fast towards the hand as it can still be stopped there: with what the hand has left against the pull.
            // target is where the hand was when this part began - its movement since then is targetVelocity.
            var turn = GetTurn(_direction, target);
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
            _direction = GetTurned(_direction, _angularVelocity, deltaTime);
        }

        private void LimitAngle(Vector3 target, Vector3 targetVelocity, float maxAngle)
        {
            if (Vector3.Angle(target, _direction) <= maxAngle)
                return;

            _direction = Vector3.RotateTowards(target, _direction, maxAngle * Mathf.Deg2Rad, 0f).normalized;
            _angularVelocity = targetVelocity;
        }

        private static Vector3 GetTurned(Vector3 direction, Vector3 angularVelocity, float seconds)
        {
            var angle = angularVelocity.magnitude * seconds;
            return angle <= 0f
                ? direction
                : (Quaternion.AngleAxis(angle * Mathf.Rad2Deg, angularVelocity) * direction).normalized;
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
