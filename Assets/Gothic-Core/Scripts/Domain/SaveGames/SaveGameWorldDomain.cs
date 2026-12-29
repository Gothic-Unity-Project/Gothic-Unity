using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Gothic.Core.Const;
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
        private const string _saveHeaderFileName = "SAVEHDR.SAV";
        private const string _worldsFolder = "/_work/data/worlds";

        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly NpcMeshCullingService _npcMeshCullingService;
        [Inject] private readonly MultiTypeCacheService _multiTypeCacheService;
        [Inject] private readonly AnimationService _animationService;
        [Inject] private readonly ResourceCacheService _resourceCacheService;

        private readonly SaveGameNpcDomain _npcDomain = new SaveGameNpcDomain().Inject();
        private readonly SaveGameNpcLayoutDomain _npcLayoutDomain = new SaveGameNpcLayoutDomain().Inject();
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
        /// <param name="hero">Set for the current world only. It's part of its VOB tree like in a G1 save game. It has
        /// to be saved last: SAVEHDR.SAV names the world of the last Save() call.</param>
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

            // World items, chests, NPC attitudes and flags. The running game still uses the runtime layout.
            saveScope.ConvertWorld(rootVobs, npcs);

            world.RootObjects = rootVobs;
            world.Npcs = npcs;
            DropStalePlayLists(world);

            var saveWorldName = worldName.ToGothicWorldName();
            if (!saveGame.Save(path, world, saveWorldName))
            {
                Logger.LogError($"[SaveGame] ZenKit couldn't save world {saveWorldName} into {path}.", LogCat.Loading);
                return false;
            }

            if (hero != null)
                WriteHeaderWorldPath(path, worldName);

            Logger.Log($"[SaveGame] World {saveWorldName}: {rootVobs.Count} root VOBs, " +
                       $"{rootVobs.Count(i => i is INpc)} near NPCs, {npcs.Count} far NPCs.", LogCat.Loading);
            return true;
        }

        /// <summary>
        /// ZenKit writes the world's name into SAVEHDR.SAV (NEWWORLD.ZEN). Gothic writes its path below
        /// _work/data/worlds (G2: NEWWORLD\NEWWORLD.ZEN) and loads it from there: without the folder, Gothic2.exe
        /// renders the world black. G1's worlds have no folder: ZenKit's file is Gothic's already.
        /// </summary>
        private void WriteHeaderWorldPath(string path, string worldName)
        {
            var worldsFolder = _resourceCacheService.Vfs.Resolve(_worldsFolder);
            var relativePath = worldsFolder == null ? null : FindRelativePath(worldsFolder, worldName);
            if (relativePath == null)
            {
                Logger.LogWarning($"[SaveGame] World {worldName} isn't below {_worldsFolder}. {_saveHeaderFileName} " +
                                  "names it without its folder.", LogCat.Loading);
                return;
            }

            var worldPath = relativePath.ToGothicWorldPath();
            if (!worldPath.Contains('\\'))
                return;

            File.WriteAllBytes(Path.Combine(path, _saveHeaderFileName), Encoding.ASCII.GetBytes(worldPath + "\n"));
        }

        /// <summary>
        /// Path of the file below the folder (NewWorld/NewWorld.zen). A file directly in it wins over subfolders.
        /// </summary>
        [CanBeNull]
        private static string FindRelativePath(VfsNode folder, string fileName)
        {
            if (folder.GetChild(fileName)?.IsFile() == true)
                return fileName;

            foreach (var child in folder.Children.Where(i => i.IsDir()))
            {
                var relativePath = FindRelativePath(child, fileName);
                if (relativePath != null)
                    return $"{child.Name}/{relativePath}";
            }

            return null;
        }

        /// <summary>
        /// A world from an original Gothic save can have play lists in its cutscene player. ZenKit keeps them as
        /// weak references: after loading nothing owns their contexts, so ZenKit writes empty objects instead, and
        /// Gothic.exe crashes on them (zCCSPlayer::Unarchive). We don't run Gothic's cutscene player: a fresh one
        /// without play lists (like Gothic's own saves without a running cutscene) keeps the last process day and hour.
        /// </summary>
        private void DropStalePlayLists(ZenKit.World world)
        {
            var player = world.Player;
            if (player == null || player.PlayListCount <= 0)
                return;

            var playListCount = player.PlayListCount;
            world.Player = new CutscenePlayer
            {
                LastProcessDay = player.LastProcessDay,
                LastProcessHour = player.LastProcessHour
            };

            Logger.Log($"[SaveGame] Dropped {playListCount} stale cutscene play lists of the world.", LogCat.Loading);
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
        /// An NPC at position 0 was never placed: it's far, also when the hero is close to the world's origin.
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

                var isPlaced = npc.Vob.Position != System.Numerics.Vector3.Zero;
                var isNear = isPlaced && (heroCentre.HasValue
                    ? Vector3.Distance(npc.Vob.Position.ToUnityVector(), heroCentre.Value) <
                      ZenGineConst.SpawnRemoveRange
                    : visibleNpcs!.Contains(npc));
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
                    _npcLayoutDomain.ToNeverInsertedLayout(npc);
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
