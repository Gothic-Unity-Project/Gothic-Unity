using UnityEngine;

namespace Gothic.Core.Extensions
{
    public static class BoundsExtension
    {
        /// <summary>
        /// Axis aligned box in world space around a mesh's local bounds.
        /// </summary>
        public static Bounds ToWorldBounds(this Bounds localBounds, Vector3 position, Quaternion rotation)
        {
            var right = rotation * new Vector3(localBounds.extents.x, 0, 0);
            var up = rotation * new Vector3(0, localBounds.extents.y, 0);
            var forward = rotation * new Vector3(0, 0, localBounds.extents.z);
            var extents = new Vector3(
                Mathf.Abs(right.x) + Mathf.Abs(up.x) + Mathf.Abs(forward.x),
                Mathf.Abs(right.y) + Mathf.Abs(up.y) + Mathf.Abs(forward.y),
                Mathf.Abs(right.z) + Mathf.Abs(up.z) + Mathf.Abs(forward.z));

            return new Bounds(position + rotation * localBounds.center, extents * 2);
        }
    }
}
