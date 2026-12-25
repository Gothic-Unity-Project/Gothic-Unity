using UnityEngine;

namespace Gothic.Core.Models.Coop
{
    /// <summary>
    /// World pose of a player's head and hands.
    /// </summary>
    public struct CoopAvatarPose
    {
        public Vector3 HeadPosition;
        public Quaternion HeadRotation;
        public Vector3 LeftHandPosition;
        public Quaternion LeftHandRotation;
        public Vector3 RightHandPosition;
        public Quaternion RightHandRotation;

        // The player's own hero body (VR): where it stands, its size and the animation it plays - the other side
        // shows exactly that (crouching, jumping, dodging) instead of guessing from the head. HasBody false: no body.
        public bool HasBody;
        public Vector3 BodyPosition;
        public float BodyYaw;
        public float BodyScale;
        public string BodyAnimation;
        public float BodyAnimationSpeed;
    }
}
