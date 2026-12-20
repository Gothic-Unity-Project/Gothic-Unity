using System.Collections.Generic;
using Gothic.Core.Models.Container;

namespace Gothic.Core.Models.Coop
{
    /// <summary>
    /// Net ids of NPCs in this co-op session. Never reused (Docs/coop.md).
    /// </summary>
    public class CoopNetIds
    {
        public readonly Dictionary<int, NpcContainer> NpcById = new();
        public readonly Dictionary<NpcContainer, int> IdByNpc = new();
        public int NextId = 1;

        public void Clear()
        {
            NpcById.Clear();
            IdByNpc.Clear();
            NextId = 1;
        }

        public void Add(NpcContainer npc, int id)
        {
            NpcById[id] = npc;
            IdByNpc[npc] = id;
        }


        public int GetId(NpcContainer npc) => npc != null && IdByNpc.TryGetValue(npc, out var id) ? id : -1;
    }
}
