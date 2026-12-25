using System.Collections.Generic;
using Gothic.Core.Const;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.SaveGames;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Culling;
using Gothic.Core.Services.World;
using Newtonsoft.Json.Linq;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.SaveGames
{
    /// <summary>
    /// NPCs in a pose without a mob (leaning on a wall or a tree, sitting on the ground: AI_PlayAniBS with BS_SIT) and
    /// the free points NPCs stand on. Gothic's format has neither, OpenGothic saves both (the pose, currentFp). A loaded
    /// NPC keeps its pose and its point: ZS_Lean_Loop sees BS_SIT and leaves him as he is. Without it, he stood where
    /// the lean had moved him, his point was 0.3 m away (no walk) and the lean moved him again - into the tree.
    /// Stored per world for the NPCs near the hero (far ones start over at their routine point), restored once when
    /// the world is loaded (AiHandler plays the pose when the NPC is built).
    /// </summary>
    public class NpcPosesSaveSection : ISaveStateSection
    {
        public string Key => "core.npcPoses";
        public int Version => 1;

        // A loaded NPC stands where it was saved (the VOB position): found again by instance and position.
        public const float MatchDistance = 0.5f;

        [Inject] private readonly SaveGameService _saveGameService;
        [Inject] private readonly MultiTypeCacheService _multiTypeCacheService;
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly NpcMeshCullingService _npcMeshCullingService;

        // Gothic's world name (ToGothicWorldName()) -> NPCs.
        private readonly Dictionary<string, List<NpcPoseSaveEntry>> _worlds = new();


        public NpcPosesSaveSection()
        {
            GlobalEventDispatcher.StoreWorldStateStart.AddListener(_ => StoreCurrentWorld());
            GlobalEventDispatcher.WorldSceneLoaded.AddListener(RestoreCurrentWorld);
        }

        public JToken Capture()
        {
            StoreCurrentWorld();

            var worlds = new JObject();
            foreach (var world in _worlds)
            {
                if (world.Value.Count == 0)
                    continue;

                var npcs = new JArray();
                foreach (var entry in world.Value)
                {
                    npcs.Add(new JObject
                    {
                        ["instance"] = entry.Instance,
                        ["x"] = entry.Position.x,
                        ["y"] = entry.Position.y,
                        ["z"] = entry.Position.z,
                        ["fp"] = entry.FreePoint,
                        ["ani"] = entry.Animation,
                        ["bs"] = entry.BodyState
                    });
                }
                worlds[world.Key] = npcs;
            }

            return worlds;
        }

        /// <summary>
        /// A new game starts without saved poses, a loaded one brings its own (Restore()).
        /// </summary>
        public void Reset()
        {
            _worlds.Clear();
        }

        public void Restore(JToken data, int savedVersion)
        {
            if (data is not JObject worlds)
                return;

            foreach (var world in worlds.Properties())
            {
                if (world.Value is not JArray npcs)
                    continue;

                var entries = new List<NpcPoseSaveEntry>();
                foreach (var npc in npcs)
                {
                    if (npc is not JObject values)
                        continue;

                    entries.Add(new NpcPoseSaveEntry
                    {
                        Instance = values.Value<string>("instance"),
                        Position = new Vector3(values.Value<float>("x"), values.Value<float>("y"),
                            values.Value<float>("z")),
                        FreePoint = values.Value<string>("fp"),
                        Animation = values.Value<string>("ani"),
                        BodyState = values.Value<int>("bs")
                    });
                }
                _worlds[world.Name] = entries;
            }
        }

        /// <summary>
        /// The saved NPC of this instance nearest to position (within maxDistance), -1 if none.
        /// </summary>
        public static int FindNearest(IReadOnlyList<NpcPoseSaveEntry> entries, string instance, Vector3 position,
            float maxDistance)
        {
            var nearest = -1;
            var nearestDistance = maxDistance;
            for (var i = 0; i < entries.Count; i++)
            {
                if (!entries[i].Instance.EqualsIgnoreCase(instance))
                    continue;

                var distance = Vector3.Distance(entries[i].Position, position);
                if (distance > nearestDistance)
                    continue;

                nearest = i;
                nearestDistance = distance;
            }

            return nearest;
        }

        /// <summary>
        /// Saving, or leaving the world (a revisit in this session loads its NPCs the same way).
        /// </summary>
        private void StoreCurrentWorld()
        {
            if (string.IsNullOrEmpty(_saveGameService.CurrentWorldName))
                return;

            var entries = new List<NpcPoseSaveEntry>();
            foreach (var npc in _npcMeshCullingService.GetVisibleNpcs())
            {
                var entry = CreateEntry(npc);
                if (entry != null)
                    entries.Add(entry);
            }

            _worlds[_saveGameService.CurrentWorldName.ToGothicWorldName()] = entries;
        }

        private NpcPoseSaveEntry CreateEntry(NpcContainer npc)
        {
            if (npc?.Go == null || npc.Vob == null || npc.Vob.Player || npc.Props == null || npc.Props.IsDead ||
                npc.Instance.IsHero(_gameStateService.GothicVm))
                return null;

            var animationSystem = npc.PrefabProps?.AnimationSystem;
            var isPose = npc.Props.BodyState == VmGothicEnums.BodyState.BsSit && !npc.IsUsingMob() &&
                         animationSystem != null;
            var animation = isPose ? animationSystem.GetPoseLoopAnimation() : null;

            // Who leans on the point holds it. Others only once they arrived (the walk's own rule): one on his way
            // there walks on after loading.
            var position = npc.Go.transform.position;
            var freePoint = npc.Props.CurrentFreePoint;
            if (freePoint != null && animation == null)
            {
                var offset = freePoint.Position - position;
                offset.y = 0f;
                if (offset.magnitude >= Constants.NpcDestinationReachedThreshold)
                    freePoint = null;
            }

            if (freePoint == null && animation == null)
                return null;

            return new NpcPoseSaveEntry
            {
                Instance = _gameStateService.GothicVm.GetSymbolByIndex(npc.Instance.Index)?.Name,
                Position = position,
                FreePoint = freePoint?.Name,
                Animation = animation,
                BodyState = animation == null ? 0 : (int)npc.Props.BodyState
            };
        }

        /// <summary>
        /// The world's NPCs and free points exist now, their GameObjects are built later (AiHandler plays the pose).
        /// Each saved NPC is restored once: the world's entries go afterward.
        /// </summary>
        private void RestoreCurrentWorld()
        {
            if (string.IsNullOrEmpty(_saveGameService.CurrentWorldName))
                return;

            var worldName = _saveGameService.CurrentWorldName.ToGothicWorldName();
            if (!_worlds.TryGetValue(worldName, out var entries) || entries.Count == 0)
                return;

            var vm = _gameStateService.GothicVm;
            int poses = 0, freePoints = 0;
            foreach (var npc in _multiTypeCacheService.NpcCache)
            {
                if (entries.Count == 0)
                    break;
                if (npc?.Vob == null || npc.Props == null || npc.Vob.Player || npc.Instance.IsHero(vm))
                    continue;

                var instance = vm.GetSymbolByIndex(npc.Instance.Index)?.Name;
                var index = FindNearest(entries, instance, npc.Vob.Position.ToUnityVector(), MatchDistance);
                if (index < 0)
                    continue;

                var entry = entries[index];
                entries.RemoveAt(index);

                if (RestoreFreePoint(npc, entry))
                    freePoints++;

                if (string.IsNullOrEmpty(entry.Animation) || npc.Props.IsDead)
                    continue;

                npc.Props.BodyState = (VmGothicEnums.BodyState)entry.BodyState;
                npc.Props.SavedPoseAnimation = entry.Animation;
                poses++;
            }

            if (entries.Count > 0)
                Logger.LogWarning($"[SaveGame] {entries.Count} saved NPC poses/free points of {worldName} found no " +
                                  "NPC (moved or gone).", LogCat.Loading);
            Logger.Log($"[SaveGame] {poses} NPC poses and {freePoints} free points of {worldName} restored.",
                LogCat.Loading);

            _worlds.Remove(worldName);
        }

        private bool RestoreFreePoint(NpcContainer npc, NpcPoseSaveEntry entry)
        {
            if (string.IsNullOrEmpty(entry.FreePoint))
                return false;

            if (!_gameStateService.FreePoints.TryGetValue(entry.FreePoint, out var freePoint))
            {
                Logger.LogWarning($"[SaveGame] Free point {entry.FreePoint} of {entry.Instance} isn't in the world.",
                    LogCat.Loading);
                return false;
            }

            if (freePoint.IsLocked && npc.Props.CurrentFreePoint != freePoint)
            {
                Logger.LogWarning($"[SaveGame] Free point {entry.FreePoint} of {entry.Instance} is taken already.",
                    LogCat.Loading);
                return false;
            }

            if (npc.Props.CurrentFreePoint != null && npc.Props.CurrentFreePoint != freePoint)
                npc.Props.CurrentFreePoint.IsLocked = false;

            freePoint.IsLocked = true;
            npc.Props.CurrentFreePoint = freePoint;
            return true;
        }
    }
}
