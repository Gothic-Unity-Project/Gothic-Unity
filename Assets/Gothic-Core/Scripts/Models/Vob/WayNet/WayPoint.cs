using UnityEngine;

namespace Gothic.Core.Models.Vob.WayNet
{
    public class WayPoint : WayNetPoint
    {
        /// <summary>
        /// A waypoint's direction is a vector, not angles: NPCs aligned to it (AI_AlignToWp, spawned on it) face it.
        /// Only the horizontal part counts, like the engine turns NPCs around the up axis.
        /// </summary>
        public override Quaternion Rotation
        {
            get
            {
                var horizontal = new Vector3(Direction.x, 0f, Direction.z);
                return horizontal.sqrMagnitude > 1e-10f ? Quaternion.LookRotation(horizontal) : Quaternion.identity;
            }
        }

        public override bool IsFreePoint()
        {
            return false;
        }
    }
}
