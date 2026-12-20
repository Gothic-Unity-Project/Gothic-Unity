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
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Coop
{
    /// <summary>
    /// Net ids of NPCs and world items. The host gives them out right after saving for a joining spectator and sends
    /// the table (id, script symbol or item instance, position in the save). The spectator loaded that same save, so
    /// it finds each one by symbol and position. Ids are never reused within a session (Docs/coop.md).
    /// </summary>
    public class CoopNetIdDomain
    {
        // Positions in the table are the saved ones; the spectator's may have moved by a settling physics step.
        private const float _maxMatchDistance = 1f;

        [Inject] private readonly MultiTypeCacheService _multiTypeCacheService;
        [Inject] private readonly GameStateService _gameStateService;

        /// <summary>
        /// Host: ids for every NPC (not the hero) and world item that has none yet, then the whole table.
        /// </summary>
        public void AssignAndWriteTable(CoopNetIds ids, NetDataWriter writer)
        {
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

            var items = new List<VobContainer>();
            foreach (var vob in _multiTypeCacheService.VobCache)
            {
                if (vob.Vob is not IItem)
                    continue;

                if (!ids.IdByItem.ContainsKey(vob))
                    ids.Add(vob, ids.NextId++);
                items.Add(vob);
            }

            writer.Put(npcs.Count);
            foreach (var npc in npcs)
            {
                writer.Put(ids.IdByNpc[npc]);
                writer.Put(npc.Instance.Index);
                CoopWire.PutPosition(writer, npc.Vob.Position.ToUnityVector());
            }

            writer.Put(items.Count);
            foreach (var item in items)
            {
                writer.Put(ids.IdByItem[item]);
                writer.Put(((IItem)item.Vob).Instance ?? "");
                CoopWire.PutPosition(writer, item.Vob.Position.ToUnityVector());
            }

            Logger.Log($"[Coop] Id table: {npcs.Count} NPCs, {items.Count} items.", LogCat.Coop);
        }

        /// <summary>
        /// Spectator: match the host's table against the NPCs and items of the loaded save.
        /// </summary>
        public void ReadTable(CoopNetIds ids, NetDataReader reader)
        {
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

            var itemsByName = new Dictionary<string, List<VobContainer>>();
            foreach (var vob in _multiTypeCacheService.VobCache)
            {
                if (vob.Vob is not IItem item)
                    continue;
                var name = item.Instance ?? "";
                if (!itemsByName.TryGetValue(name, out var list))
                    itemsByName[name] = list = new List<VobContainer>();
                list.Add(vob);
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

            var itemCount = reader.GetInt();
            var missedItems = 0;
            for (var i = 0; i < itemCount; i++)
            {
                var id = reader.GetInt();
                var name = reader.GetString();
                var position = CoopWire.GetPosition(reader);
                if (itemsByName.TryGetValue(name, out var candidates) &&
                    TakeNearest(candidates, position, c => c.Vob.Position.ToUnityVector(), out var item))
                    ids.Add(item, id);
                else
                    missedItems++;
            }

            Logger.Log($"[Coop] Matched {npcCount - missedNpcs}/{npcCount} NPCs, {itemCount - missedItems}/{itemCount} " +
                       "items of the host.", LogCat.Coop);
            if (missedNpcs > 0 || missedItems > 0)
                Logger.LogWarning($"[Coop] Not found here: {missedNpcs} NPCs, {missedItems} items - they don't move " +
                                  "for this spectator.", LogCat.Coop);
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
