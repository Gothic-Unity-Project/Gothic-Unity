using UnityEngine;

namespace Gothic.Core.Models.SaveGames
{
    /// <summary>
    /// One NPC of section core.npcPoses: who (instance and position, as a loaded NPC stands where it was saved), the
    /// free point it holds and the pose without a mob it is in (BS_SIT, its loop animation).
    /// </summary>
    public class NpcPoseSaveEntry
    {
        // Symbol name of the NPC instance (indices differ between installations).
        public string Instance;
        public Vector3 Position;
        // Null: no free point.
        public string FreePoint;
        // Null: no pose (the NPC only holds a free point).
        public string Animation;
        public int BodyState;
    }
}
