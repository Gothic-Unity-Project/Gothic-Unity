using UnityEngine;

namespace Gothic.Core.Models.Vob
{
    /// <summary>
    /// A key frame of a cutscene camera (zCCamTrj_KeyFrame): where the camera or its target is at this second.
    /// </summary>
    public struct CutsceneCameraKey
    {
        public float Time;
        public Vector3 Position;
        public Quaternion Rotation;

        public CutsceneCameraKey(float time, Vector3 position, Quaternion rotation)
        {
            Time = time;
            Position = position;
            Rotation = rotation;
        }
    }
}
