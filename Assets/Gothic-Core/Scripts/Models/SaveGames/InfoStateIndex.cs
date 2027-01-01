using System;
using System.Collections.Generic;

namespace Gothic.Core.Models.SaveGames
{
    /// <summary>
    /// Info name -> its position in SAVEDAT.SAV's info list (SaveState.InfoStates). Like Gothic, the list holds every
    /// C_INFO of the scripts (G1 ~1.5k, G2 ~4k): Npc_KnowsInfo looks a name up in O(1) instead of searching the list.
    /// Only the position is kept: the told flag stays in the SaveState (the state Gothic saves).
    /// </summary>
    public class InfoStateIndex
    {
        private readonly Dictionary<string, int> _indexByName = new(StringComparer.OrdinalIgnoreCase);

        public int Count => _indexByName.Count;


        public void Clear()
        {
            _indexByName.Clear();
        }

        /// <summary>
        /// A name listed twice keeps its first position, like a linear search finds it.
        /// </summary>
        public void Add(string name, int index)
        {
            if (!string.IsNullOrEmpty(name))
                _indexByName.TryAdd(name, index);
        }

        public bool Contains(string name)
        {
            return name != null && _indexByName.ContainsKey(name);
        }

        public bool TryGetIndex(string name, out int index)
        {
            index = -1;
            return name != null && _indexByName.TryGetValue(name, out index);
        }
    }
}
