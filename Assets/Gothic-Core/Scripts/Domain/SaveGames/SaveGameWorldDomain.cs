using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Proxy;
using Gothic.Core.Services;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Culling;
using Gothic.Core.Services.Npc;
using JetBrains.Annotations;
using Reflex.Attributes;
using UnityEngine;
using ZenKit;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.SaveGames
{
    /// <summary>
    /// Runtime state of the current world (NpcCache, VobCache, GameObjects) -> its WorldContainer -> ZenKit world
    /// written into a save game. The WorldContainer keeps the state of a world we left (revisit, later save).
    /// </summary>
    public class SaveGameWorldDomain
    {
        // HUMANS.MDH root translation (G1 and G2), in case the hero's model isn't known.
        private const float _defaultHeroRootHeight = 1f;

        // Gothic's spawn manager removes NPCs further away from the hero than this (oCSpawnManager remove range,
        // 5000 cm; inserted again below 4500 cm). Saves have the NPCs inside the range in the VOB tree, the others in
        // the NPC list. SaveCompare dumps (G1 and G2): tree NPCs up to 50.1 m away, removed ones from 48.4 m.
        private const float _spawnRemoveRange = 50f;

        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly NpcMeshCullingService _npcMeshCullingService;
        [Inject] private readonly MultiTypeCacheService _multiTypeCacheService;
        [Inject] private readonly AnimationService _animationService;

        private readonly SaveGameNpcDomain _npcDomain = new SaveGameNpcDomain().Inject();
        private readonly SaveGameVobDomain _vobDomain = new SaveGameVobDomain().Inject();


        /// <summary>
        /// A world read from a save file (an original Gothic save or ours) gets our runtime layout before its VOBs are
        /// created. NPC inventories are converted per NPC when it's created (SaveGameNpcDomain.InitInstanceFromSave),
        /// as their item categories need the VM of the loaded game.
        /// </summary>
        public void ToRuntimeLayout(WorldContainer container)
        {
            _vobDomain.ToRuntimeLayout(container.Vobs);
        }

        /// <summary>
        /// Needs to be called before we leave a world (the caches are cleared afterward) and before saving.
        /// </summary>
        /// <param name="saveScope">Set when the world is saved (not left): the hero is part of its VOB tree then, and
        /// the NPCs' save layout is undone afterward.</param>
        public void StoreWorldState(WorldContainer container, [CanBeNull] GothicSaveLayoutScope saveScope)
        {
            SyncItemPositions();
            StoreNpcs(container, saveScope);
        }

        /// <summary>
        /// Writes the world (from its WorldContainer) into the save game folder.
        /// </summary>
        /// <param name="hero">Set for the current world only. It's part of its VOB tree like in a G1 save game.</param>
        /// <param name="saveScope">Converts the VOBs into Gothic's save layout, undone after the whole save.</param>
        public bool SaveWorld(SaveGame saveGame, string path, string worldName, WorldContainer container,
            [CanBeNull] NpcContainer hero, GothicSaveLayoutScope saveScope)
        {
            var world = container.SaveGameWorld ?? container.OriginalWorld;

            var rootVobs = UnwrapVobs(container.Vobs);
            if (hero != null)
            {
                hero.Vob.Position = GetHeroModelCentre(hero).ToZkVector();
                hero.Vob.Rotation = hero.Go.transform.rotation.ToZkMatrix();
                hero.Vob.Player = true;
                _npcDomain.FlushInstanceToVob(hero, saveScope);

                // We need to set Hero at the beginning of the list like in a G1 save game.
                rootVobs.Insert(0, hero.Vob.GetVob());
            }
            var npcs = container.Npcs.Select(i => (ZenKit.Vobs.Npc)i.GetVob()).ToList();

            _npcDomain.ClearPhysicsFlag(rootVobs);
            _npcDomain.ClearPhysicsFlag(npcs);

            // World items, chests, timers and G2's flat inventories. The running game still uses the runtime layout.
            saveScope.ConvertWorld(rootVobs, npcs);

            world.RootObjects = rootVobs;
            world.Npcs = npcs;

            var saveWorldName = worldName.ToGothicWorldName();
            if (!saveGame.Save(path, world, saveWorldName))
            {
                Logger.LogError($"[SaveGame] ZenKit couldn't save world {saveWorldName} into {path}.", LogCat.Loading);
                return false;
            }

            Logger.Log($"[SaveGame] World {saveWorldName}: {rootVobs.Count} root VOBs, " +
                       $"{rootVobs.Count(i => i is INpc)} near NPCs, {npcs.Count} far NPCs.", LogCat.Loading);
            return true;
        }

        /// <summary>
        /// Gothic stores an NPC at its model's root (~1 m above the feet), like our NPCs stand. The hero's GameObject
        /// is the player at floor level. Loading teleports the player there and gravity drops it onto the ground.
        /// </summary>
        private Vector3 GetHeroModelCentre(NpcContainer hero)
        {
            var rootHeight = _animationService.GetRootBoneHeight(hero.Props?.MdsNameBase);
            if (rootHeight <= 0f)
                rootHeight = _defaultHeroRootHeight;

            return hero.Go.transform.position + Vector3.up * rootHeight;
        }

        /// <summary>
        /// Gothic measures NPC positions at the model's centre, our NPCs' VOBs too (UpdateVobPositionOfAllNpcs).
        /// </summary>
        private Vector3? GetHeroCentre()
        {
            var hero = _gameStateService.GothicVm?.GetHeroContainer();
            return hero?.Go == null ? null : GetHeroModelCentre(hero);
        }

        /// <summary>
        /// Items are moved by physics/hands. Their VOB position is only the spawn position.
        /// </summary>
        private void SyncItemPositions()
        {
            foreach (var vobContainer in _multiTypeCacheService.VobCache)
            {
                if (vobContainer.Vob?.Type != VirtualObjectType.oCItem || vobContainer.Go == null)
                    continue;

                // The loader keeps its spawn position. The item's body is moved.
                var body = vobContainer.Go.GetComponentInChildren<Rigidbody>();
                if (body == null)
                    continue;

                vobContainer.Vob.Position = body.transform.position.ToZkVector();
                vobContainer.Vob.Rotation = body.transform.rotation.ToZkMatrix();
            }
        }

        /// <summary>
        /// The NPCs of the current world live inside NpcCache only. We store them into the world data like Gothic's
        /// spawn manager would have them:
        /// - NPCs within its range around the hero -> into the VOB tree
        /// - all other NPCs -> into the world's NPC list. Those whose body was never built are written like Gothic's
        ///   never inserted NPCs (no position, placed at their routine's waypoint when loaded).
        ///
        /// The hero isn't stored, as it moves with us into the next world.
        /// </summary>
        private void StoreNpcs(WorldContainer container, [CanBeNull] GothicSaveLayoutScope saveScope)
        {
            var isSaving = saveScope != null;
            _npcMeshCullingService.UpdateVobPositionOfAllNpcs();
            var heroCentre = GetHeroCentre();
            var visibleNpcs = heroCentre.HasValue ? null : _npcMeshCullingService.GetVisibleNpcs().ToHashSet();
            if (!heroCentre.HasValue)
                Logger.LogWarning("[SaveGame] No hero to measure the spawn range from: visible NPCs are the near ones.",
                    LogCat.Loading);

            // GlobalHero returns a new wrapper on every call: we compare the instance.
            var heroIndex = _gameStateService.GothicVm.GlobalHero?.Index;
            var storedNpcs = new HashSet<NpcContainer>();
            var nearNpcs = new List<IVirtualObject>();
            var farNpcs = new List<NpcProxy>();
            foreach (var npc in _multiTypeCacheService.NpcCache)
            {
                if (npc.Vob == null || npc.Vob.Player || npc.Instance?.Index == heroIndex)
                    continue;

                _npcDomain.FlushInstanceToVob(npc, saveScope);
                npc.Vob.MarkAsRestored();
                storedNpcs.Add(npc);

                var isNear = heroCentre.HasValue
                    ? Vector3.Distance(npc.Vob.Position.ToUnityVector(), heroCentre.Value) < _spawnRemoveRange
                    : visibleNpcs!.Contains(npc);
                if (isNear)
                {
                    nearNpcs.Add(npc.Vob);
                    continue;
                }

                farNpcs.Add(npc.Vob);
                // A world we leave isn't running anymore: nothing to undo.
                if (isSaving)
                    saveScope.ConvertFarNpc(npc);
                else
                    _npcDomain.ToNeverInsertedLayout(npc);
            }

            StoreTargets(storedNpcs, isSaving, heroIndex);

            // NPCs inside the tree are from the last save/visit and are replaced with the current ones.
            var vobs = container.Vobs.Where(i => i.Type != VirtualObjectType.oCNpc).ToList();
            vobs.AddRange(nearNpcs);

            container.Vobs = vobs;
            container.Npcs = farNpcs;
        }

        /// <summary>
        /// Gothic has one enemy per NPC (oCNpc enemy, set by Npc_SetTarget and Npc_GetNextEnemy), we keep the enemy
        /// (AI_Attack) and the target apart: the enemy wins. It's stored as a reference to its VOB. Only NPCs of this
        /// world's save are referenced, and the hero while saving (it's part of the VOB tree then): ZenKit would write
        /// any other VOB once more, without our fixes (ClearPhysicsFlag).
        /// </summary>
        private static void StoreTargets(HashSet<NpcContainer> storedNpcs, bool isSaving, int? heroIndex)
        {
            foreach (var npc in storedNpcs)
            {
                var target = (npc.Props.EnemyNpc ?? npc.Props.TargetNpc)?.GetUserData();
                var isReferencable = target?.Vob != null &&
                                     (storedNpcs.Contains(target) || (isSaving && target.Instance.Index == heroIndex));
                npc.Vob.Enemy = isReferencable ? target.Vob.GetVob() : null;
            }
        }

        /// <summary>
        /// Before saving the VOBs in a SaveGame, we need to unwrap our Adapters. Otherwise we get a Cast Exception
        /// from ZK C++ side.
        /// </summary>
        private static List<IVirtualObject> UnwrapVobs(List<IVirtualObject> vobs)
        {
            return vobs.Select(i => i.Type == VirtualObjectType.oCNpc ? ((NpcProxy)i).GetVob() : i).ToList();
        }
    }
}
