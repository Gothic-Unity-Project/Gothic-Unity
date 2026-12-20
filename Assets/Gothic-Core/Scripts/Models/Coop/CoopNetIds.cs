using System.Collections.Generic;
using Gothic.Core.Models.Container;

namespace Gothic.Core.Models.Coop
{
    /// <summary>
    /// Net ids of NPCs and world items in this co-op session. Never reused (Docs/coop.md).
    /// </summary>
    public class CoopNetIds
    {
        public readonly Dictionary<int, NpcContainer> NpcById = new();
        public readonly Dictionary<NpcContainer, int> IdByNpc = new();
        public readonly Dictionary<int, VobContainer> ItemById = new();
        public readonly Dictionary<VobContainer, int> IdByItem = new();
        public int NextId = 1;

        public void Clear()
        {
            NpcById.Clear();
            IdByNpc.Clear();
            ItemById.Clear();
            IdByItem.Clear();
            NextId = 1;
        }

        public void Add(NpcContainer npc, int id)
        {
            NpcById[id] = npc;
            IdByNpc[npc] = id;
        }

        public void Add(VobContainer item, int id)
        {
            ItemById[id] = item;
            IdByItem[item] = id;
        }

        public int GetId(NpcContainer npc) => npc != null && IdByNpc.TryGetValue(npc, out var id) ? id : -1;
        public int GetId(VobContainer item) => item != null && IdByItem.TryGetValue(item, out var id) ? id : -1;
    }
}
