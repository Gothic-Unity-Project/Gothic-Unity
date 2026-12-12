using System.Collections.Generic;
using UnityEngine;

namespace Gothic.VR.Services
{
    /// <summary>
    /// The chest the crouched VR hero kneels at, with the pose Gothic gives him there (S_CHESTSMALL_S0, ...). Chests
    /// with a lid register while their vob is active (inside the culling range). Asked by the hero body only while
    /// crouched, checked again every _checkInterval - a loop over the registered chests, no allocations.
    /// </summary>
    public class VrChestKneelService
    {
        // Kneeling starts this close (horizontal, head to the chest's pivot) and facing the chest by the body's yaw.
        private const float _startDistance = 1.3f;
        private const float _maxFacingAngle = 60f;
        // Kneeling holds up to this far, facing doesn't matter then (looking around while kneeling keeps it).
        private const float _stayDistance = 1.6f;
        private const float _checkInterval = 0.25f;
        // The head right above the pivot (leaning over the chest): facing it whatever the body's yaw.
        private const float _overChestDistance = 0.1f;

        private static readonly float _minFacingCos = Mathf.Cos(_maxFacingAngle * Mathf.Deg2Rad);

        private readonly Dictionary<Transform, string> _chests = new();
        private float _nextCheckTime = float.NegativeInfinity;
        private bool _wasKneeling;
        private string _kneelPose;

        /// <summary>
        /// chestRoot: the root of the chest vob (its pivot counts), kneelPose: the hero's animation at it.
        /// </summary>
        public void Register(Transform chestRoot, string kneelPose)
        {
            if (chestRoot == null || string.IsNullOrEmpty(kneelPose))
                return;

            _chests[chestRoot] = kneelPose;
        }

        public void Unregister(Transform chestRoot)
        {
            if (chestRoot != null)
                _chests.Remove(chestRoot);
        }

        /// <summary>
        /// The kneel pose of the nearest chest within reach, null if there is none. headPosition: the player's eyes,
        /// bodyForward: the body's yaw (not the head's - looking down at the chest still counts), isKneeling: the hero
        /// kneels already (the farther stay distance, no facing). The last result until the next check.
        /// </summary>
        public string GetKneelPose(Vector3 headPosition, Vector3 bodyForward, bool isKneeling)
        {
            if (Time.time < _nextCheckTime && isKneeling == _wasKneeling)
                return _kneelPose;

            _nextCheckTime = Time.time + _checkInterval;
            _wasKneeling = isKneeling;
            _kneelPose = FindKneelPose(headPosition, bodyForward, isKneeling);
            return _kneelPose;
        }

        private string FindKneelPose(Vector3 headPosition, Vector3 bodyForward, bool isKneeling)
        {
            var maxDistance = isKneeling ? _stayDistance : _startDistance;
            var nearestSqrDistance = maxDistance * maxDistance;
            bodyForward.y = 0f;
            string pose = null;

            foreach (var (chestRoot, kneelPose) in _chests)
            {
                if (chestRoot == null)
                    continue;

                var toChest = chestRoot.position - headPosition;
                toChest.y = 0f;
                var sqrDistance = toChest.sqrMagnitude;
                if (sqrDistance > nearestSqrDistance)
                    continue;
                // Facing: the flat angle between the body's forward and the chest <= _maxFacingAngle (no square root,
                // both sides squared - only with a positive dot product).
                if (!isKneeling && sqrDistance > _overChestDistance * _overChestDistance)
                {
                    var dot = Vector3.Dot(bodyForward, toChest);
                    if (dot <= 0f || dot * dot < _minFacingCos * _minFacingCos * bodyForward.sqrMagnitude * sqrDistance)
                        continue;
                }

                nearestSqrDistance = sqrDistance;
                pose = kneelPose;
            }
            return pose;
        }
    }
}
