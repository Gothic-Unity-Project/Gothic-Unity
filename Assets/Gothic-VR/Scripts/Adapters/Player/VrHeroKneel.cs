using Gothic.Core;
using Gothic.Core.Logging;
using Gothic.VR.Services;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.Player
{
    /// <summary>
    /// The crouched VR hero kneels at a chest like in Gothic: crouched, not moving with the stick, within reach of a
    /// chest and facing it (VrChestKneelService) - in the chest's pose (S_CHESTSMALL_S0, ...), if the body has it.
    /// Worker of VRHeroBody (new().Inject(), Reset per built body and while the body isn't placed).
    /// </summary>
    public class VrHeroKneel
    {
        [Inject] private readonly VrChestKneelService _chestKneelService;

        // Kneeling ends after moving this long without a break: the thumbstick does that at once, but pushing the body
        // capsule (the head leant into the chest) registers as movement too - it doesn't take the camera up 30 cm at
        // the lock.
        private const float _standUpDelay = 0.15f;
        // The chest search runs this often while the hero may kneel; at once when the crouch starts or the kneel state
        // changes.
        private const float _checkInterval = 0.25f;

        private float _movingSince = -1f;
        // The last answer of the chest search, until _nextCheckTime (or a change of the kneel state).
        private string _chestPose;
        private float _nextCheckTime = float.NegativeInfinity;
        private bool _wasKneeling;
        // A chest pose the body lacks: not asked again every frame (per built body, Reset).
        private string _missingPose;

        /// <summary>
        /// The kneel animation the hero plays now, null = not kneeling (sneaking or standing).
        /// </summary>
        public string KneelPose { get; private set; }

        /// <summary>
        /// isMoving: the body moved in the last frame (VrHeroLocomotion.IsMoving), headPosition: the player's eyes,
        /// bodyForward: the body's yaw.
        /// </summary>
        public void Update(bool isCrouching, bool isMoving, Vector3 headPosition, Vector3 bodyForward,
            VRHeroBodyAnimator animator)
        {
            if (isMoving)
            {
                if (_movingSince < 0f)
                    _movingSince = Time.time;
            }
            else
            {
                _movingSince = -1f;
            }

            var isKneeling = KneelPose != null;
            var isStandingUp = _movingSince >= 0f && (!isKneeling || Time.time - _movingSince >= _standUpDelay);
            string pose = null;
            if (isCrouching && !isStandingUp && animator != null && animator.IsValid)
                pose = GetChestPose(headPosition, bodyForward, isKneeling);
            else
                ResetCheck();

            if (pose != null && pose != KneelPose)
            {
                if (pose == _missingPose)
                {
                    pose = null;
                }
                else if (!animator.HasAnimation(pose))
                {
                    _missingPose = pose;
                    Logger.Log($"[VrHeroKneel] The hero body has no {pose} - no kneeling at this chest.", LogCat.VR);
                    pose = null;
                }
            }

            SetPose(pose);
        }

        /// <summary>
        /// Not kneeling, no movement remembered: a new body, or the body isn't placed (knocked out, transformed) - it
        /// doesn't kneel at once when it's back.
        /// </summary>
        public void Reset()
        {
            _movingSince = -1f;
            _missingPose = null;
            ResetCheck();
            SetPose(null);
        }

        /// <summary>
        /// The chest search's answer, asked again every _checkInterval and when the kneel state changed.
        /// </summary>
        private string GetChestPose(Vector3 headPosition, Vector3 bodyForward, bool isKneeling)
        {
            if (Time.time < _nextCheckTime && isKneeling == _wasKneeling)
                return _chestPose;

            _nextCheckTime = Time.time + _checkInterval;
            _wasKneeling = isKneeling;
            _chestPose = _chestKneelService.GetKneelPose(headPosition, bodyForward, isKneeling);
            return _chestPose;
        }

        /// <summary>
        /// Not asking (not crouched, standing up, no body): the next question is answered at once, not from the cache.
        /// </summary>
        private void ResetCheck()
        {
            _nextCheckTime = float.NegativeInfinity;
            _chestPose = null;
        }

        private void SetPose(string pose)
        {
            if (pose == KneelPose)
                return;

            KneelPose = pose;
            Logger.Log(pose != null
                ? $"[VrHeroKneel] Crouched and still at a chest - the hero kneels ({pose})."
                : "[VrHeroKneel] Crouch ended, moving or away from the chest - the hero sneaks/stands.", LogCat.VR);
            GlobalEventDispatcher.VrHeroKneelChanged.Invoke(pose != null);
        }
    }
}
