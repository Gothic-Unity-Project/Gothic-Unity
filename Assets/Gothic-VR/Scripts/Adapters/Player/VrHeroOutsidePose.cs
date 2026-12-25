using Gothic.Core.Logging;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.Player
{
    /// <summary>
    /// Where the hero's body stands while a cutscene camera shows him from outside (VRPlayerService
    /// .IsViewAtCutsceneCamera): where he stood and facing as he did - the player's head, hands and turning only move
    /// the view meanwhile. A script that puts the hero somewhere else between two shots (The Chronicles Of Myrtana's end
    /// of the ship) takes the body along. Worker of VRHeroBody (Begin when the view leaves, then every frame).
    /// </summary>
    public class VrHeroOutsidePose
    {
        // Farther in one frame: a script put the hero somewhere else. Small steps are the fall onto the floor after it.
        private const float _teleportDistance = 0.5f;

        private Vector3 _position;
        private Quaternion _rotation;
        private Vector3 _rootPosition;

        /// <summary>
        /// The view went to the camera: the body keeps this place.
        /// </summary>
        public void Begin(Transform body, Vector3 rootPosition)
        {
            body.GetPositionAndRotation(out _position, out _rotation);
            _rootPosition = rootPosition;
        }

        /// <summary>
        /// The rig's root this frame: the body goes up and down with it. True if a script moved the hero away (call
        /// MoveTo with his new direction).
        /// </summary>
        public bool IsTeleported(Vector3 rootPosition)
        {
            var step = rootPosition - _rootPosition;
            _rootPosition = rootPosition;
            _position.y += step.y;
            step.y = 0f;
            if (step.magnitude < _teleportDistance)
                return false;

            Logger.Log($"[VRHeroBody] A script moved the hero {step.magnitude:F1} m in the cutscene - the body goes " +
                       "along", LogCat.VR);
            return true;
        }

        /// <summary>
        /// After a teleport: behind the head by backOffset, facing forward.
        /// </summary>
        public void MoveTo(Vector3 headPosition, Vector3 forward, float backOffset)
        {
            _rotation = Quaternion.LookRotation(forward);
            _position = new Vector3(headPosition.x, _position.y, headPosition.z) - forward * backOffset;
        }

        public void Apply(Transform body)
        {
            body.SetPositionAndRotation(_position, _rotation);
        }
    }
}
