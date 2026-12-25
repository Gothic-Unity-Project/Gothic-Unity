using System;
using UnityEngine;

namespace Gothic.Core.Models.Vob
{
    /// <summary>
    /// What a cutscene camera VOB (zCCSCamera) plays, in Unity's space: the camera's path and what it looks at.
    /// </summary>
    public class CutsceneCameraShot
    {
        public string Name;
        public float Duration;
        // Ends by itself this long after Duration - otherwise only an untrigger ends it.
        public bool IsEndingItself;
        public float EndDelay;

        public CutsceneCameraKey[] PositionKeys = Array.Empty<CutsceneCameraKey>();
        public CutsceneCameraKey[] TargetKeys = Array.Empty<CutsceneCameraKey>();
        // autoCamFocusVobName: the VOB the camera looks at without target keys (New Balance's tower).
        public Vector3? FocusPosition;
    }
}
