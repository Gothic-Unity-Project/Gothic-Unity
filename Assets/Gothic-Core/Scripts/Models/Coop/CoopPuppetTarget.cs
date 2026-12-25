using Gothic.Core.Models.Container;
using UnityEngine;

namespace Gothic.Core.Models.Coop
{
    /// <summary>
    /// Spectator: where the host's NPC is now. The puppet moves there (CoopPuppetDomain).
    /// </summary>
    public class CoopPuppetTarget
    {
        public NpcContainer Npc;
        public Vector3 Position;
        public float Yaw;
        public bool IsReached;
        // Its body was shown here last time we looked: a newly shown body gets its animations again.
        public bool WasShown;
    }
}
