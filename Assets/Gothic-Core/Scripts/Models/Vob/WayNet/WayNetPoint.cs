using UnityEngine;

namespace Gothic.Core.Models.Vob.WayNet
{
    /// <summary>
    /// Gothic handles WayNet in WayPoints (WP) and FreePoints (FP).
    /// Sometimes there are functions which need to check both and requires this superclass as response.
    /// </summary>
    public abstract class WayNetPoint
    {
        public string Name;
        public Vector3 Position;
        /// <summary>
        /// FreePoint: Euler angles of its VOB. WayPoint: the direction it faces (ZenKit's vector, scaled like a
        /// position).
        /// </summary>
        public Vector3 Direction;
        public virtual Quaternion Rotation => Quaternion.Euler(Direction);
        public bool IsLocked;

        public abstract bool IsFreePoint();

        public bool IsWayPoint => !IsFreePoint();
    }
}
