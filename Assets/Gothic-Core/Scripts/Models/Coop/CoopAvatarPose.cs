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
    }
}
