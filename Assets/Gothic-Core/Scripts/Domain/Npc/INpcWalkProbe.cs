using Gothic.Core.Models.Container;
using UnityEngine;

namespace Gothic.Core.Domain.Npc
{
    /// <summary>
    /// What a walking or running NPC sees in front of it (NpcWalkObstacleDomain): obstacles and doors. Implemented by
    /// the NPC's body in Adapters (NpcMoveBody), got from INpcJumpFall.Probe.
    /// </summary>
    public interface INpcWalkProbe
    {
        /// <summary>
        /// Something the NPC can't walk through within distance in this direction - a near-vertical surface of the
        /// world or a solid vob at hip or knee height. normal: the obstacle's surface normal, flattened.
        /// </summary>
        bool TryGetObstacleAhead(Vector3 direction, float distance, out Vector3 normal);

        /// <summary>
        /// A door (oCMobDoor, no bed) within distance in this direction at hip height, nothing of the world in between.
        /// point: where its leaf was hit.
        /// </summary>
        bool TryGetDoorAhead(Vector3 direction, float distance, out VobContainer door, out Vector3 point);
    }
}
