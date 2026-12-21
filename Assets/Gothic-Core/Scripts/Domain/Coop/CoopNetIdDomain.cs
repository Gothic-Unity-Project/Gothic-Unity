using System.Collections.Generic;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Coop;
using Gothic.Core.Services;
using Gothic.Core.Services.Caches;
using LiteNetLib.Utils;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Coop
{
    /// <summary>
    /// Net ids of NPCs. The host gives them out right after saving for a joining spectator and sends the table (id,
    /// script symbol, position in the save). The spectator loaded that same save, so it finds each NPC by symbol and
    /// position. Ids are never reused within a session. World items need none: every player has his own copy
    /// (Docs/coop.md).
    /// </summary>
    public class CoopNetIdDomain
    {
        // Positions in the table are the saved ones; the spectator's may have moved by a settling physics step.
        private const float _maxMatchDistance = 1f;

        [Inject] private readonly MultiTypeCacheService _multiTypeCacheService;
        [Inject] private readonly GameStateService _gameStateService;

        // Written here only; the session's other domains read it.
        private readonly CoopNetIds _ids = new();

        public IReadOnlyDictionary<int, NpcContainer> NpcById => _ids.NpcById;

        /// <summary>
        /// -1: the NPC has no net id (spawned after the join, the hero).
        /// </summary>
        public int GetId(NpcContainer npc) => _ids.GetId(npc);

        public bool TryGetNpc(int id, out NpcContainer npc) => _ids.NpcById.TryGetValue(id, out npc);

        /// <summary>
        /// Host: ids for every NPC (not the hero) that has none yet, then the whole table.
        /// </summary>
        public void AssignAndWriteTable(NetDataWriter writer)
        {
            var ids = _ids;
            var vm = _gameStateService.GothicVm;
            var npcs = new List<NpcContainer>();
            foreach (var npc in _multiTypeCacheService.NpcCache)
            {
                if (npc.Instance == null || npc.Vob == null || npc.Instance.IsHero(vm))
                    continue;

                if (!ids.IdByNpc.ContainsKey(npc))
                    ids.Add(npc, ids.NextId++);
                npcs.Add(npc);
            }


            writer.Put(npcs.Count);
            foreach (var npc in npcs)
            {
                writer.Put(ids.IdByNpc[npc]);
                writer.Put(npc.Instance.Index);
                CoopWire.PutPosition(writer, npc.Vob.Position.ToUnityVector());
            }


            Logger.Log($"[Coop] Id table: {npcs.Count} NPCs.", LogCat.Coop);
        }

        /// <summary>
        /// Spectator: match the host's table against the NPCs of the loaded save.
        /// </summary>
        public void ReadTable(NetDataReader reader)
        {
            var ids = _ids;
            ids.Clear();
            var vm = _gameStateService.GothicVm;

            var npcsBySymbol = new Dictionary<int, List<NpcContainer>>();
            foreach (var npc in _multiTypeCacheService.NpcCache)
            {
                if (npc.Instance == null || npc.Vob == null || npc.Instance.IsHero(vm))
                    continue;
                if (!npcsBySymbol.TryGetValue(npc.Instance.Index, out var list))
                    npcsBySymbol[npc.Instance.Index] = list = new List<NpcContainer>();
                list.Add(npc);
            }


            var npcCount = reader.GetInt();
            var missedNpcs = 0;
            for (var i = 0; i < npcCount; i++)
            {
                var id = reader.GetInt();
                var symbol = reader.GetInt();
                var position = CoopWire.GetPosition(reader);
                if (npcsBySymbol.TryGetValue(symbol, out var candidates) &&
                    TakeNearest(candidates, position, c => c.Vob.Position.ToUnityVector(), out var npc))
                    ids.Add(npc, id);
                else
                    missedNpcs++;
            }


            Logger.Log($"[Coop] Matched {npcCount - missedNpcs}/{npcCount} NPCs of the host.", LogCat.Coop);
            if (missedNpcs > 0)
                Logger.LogWarning($"[Coop] Not found here: {missedNpcs} NPCs - they don't move for this spectator.",
                    LogCat.Coop);
        }

        private static bool TakeNearest<T>(List<T> candidates, Vector3 position, System.Func<T, Vector3> positionOf,
            out T nearest)
        {
            nearest = default;
            var bestIndex = -1;
            var bestDistance = _maxMatchDistance;
            for (var i = 0; i < candidates.Count; i++)
            {
                var distance = Vector3.Distance(positionOf(candidates[i]), position);
                if (distance > bestDistance)
                    continue;
                bestDistance = distance;
                bestIndex = i;
            }

            if (bestIndex < 0)
                return false;

            nearest = candidates[bestIndex];
            candidates.RemoveAt(bestIndex);
            return true;
        }
    }
}
