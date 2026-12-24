using Gothic.Core.Models.Npc;
using System.Collections.Generic;
using System.Threading.Tasks;
using Gothic.Core.Adapters.Npc;
using Gothic.Core.Adapters.Properties;
using Gothic.Core.Adapters.UI.LoadingBars;
using Gothic.Core.Const;
using Gothic.Core.Creator;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Extensions;
using Gothic.Core.Models.Caches;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Proxy;
using Gothic.Core.Models.Vm;
using Gothic.Core.Models.Vob.WayNet;
using Gothic.Core.Services;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Culling;
using Gothic.Core.Services.Meshes;
using Gothic.Core.Services.Npc;
using Gothic.Core.Services.World;
using JetBrains.Annotations;
using MyBox;
using Reflex.Attributes;
using UnityEngine;
using ZenKit;
using ZenKit.Daedalus;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;
using Object = UnityEngine.Object;
using WayPoint = Gothic.Core.Models.Vob.WayNet.WayPoint;

namespace Gothic.Core.Domain.Npc
{
    /// <summary>
    /// Wrapper for Initialization topics from NpcManager
    /// </summary>
    public class NpcInitializerDomain
    {
        [Inject] private readonly MeshService _meshService;
        [Inject] private readonly MultiTypeCacheService _multiTypeCacheService;
        [Inject] private readonly NpcRoutineService _npcRoutineService;
        [Inject] private readonly FrameSkipperService _frameSkipperService;
        [Inject] private readonly SaveGameService _saveGameService;
        [Inject] private readonly WayNetService _wayNetService;
        [Inject] private readonly NpcMeshCullingService _npcMeshCullingService;
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly ResourceCacheService _resourceCacheService;
        [Inject] private readonly VmCacheService _vmCacheService;
        [Inject] private readonly NpcLookService _npcLookService;

        public GameObject RootGo;
        private readonly List<(NpcContainer npc, string spawnPoint)> _tmpWldInsertNpcData = new();
        private readonly Collider[] _spawnCheckHits = new Collider[16];

        // Wld_InsertNpc queues into _tmpWldInsertNpcData, which is drained only once: during the world's initial NPC
        // spawn. Vanilla STARTUP scripts only call Wld_InsertNpc in that window, but some mod quest/dialog scripts
        // call it mid-game to introduce a new NPC (e.g. New Balance's Xardas dialog introducing "Dagoth"). Once this
        // is true, such calls spawn right away instead of being queued into a list nothing processes again.
        private bool _isInitialNpcLoadComplete;

        // NPC instances whose scripts set an invalid model scale - warned once each.
        private readonly HashSet<string> _invalidModelScaleLogged = new();

        private DaedalusVm Vm => _gameStateService.GothicVm;

        public async Task InitNpcsNewGame(LoadingService loading)
        {
            _isInitialNpcLoadComplete = false;
            NewRunDaedalus();
            await NewAddLazyLoading(loading);
            _isInitialNpcLoadComplete = true;
        }

        public async Task InitNpcsSaveGame(LoadingService loading)
        {
            _isInitialNpcLoadComplete = false;
            var saveGameNpcs = _saveGameService.CurrentWorldData.Npcs;
            loading.SetPhase(nameof(WorldLoadingBarHandler.ProgressType.Npc), saveGameNpcs.Count);

            foreach (var vobNpc in saveGameNpcs)
            {
                // Update the progress bar and check if we need to wait for the next frame now (As some conditions
                // skip -continue- end of loop and would skip check)
                loading.Tick();
                await _frameSkipperService.TrySkipToNextFrame();

                var npcContainer = AllocZkInstance(vobNpc);
                if (npcContainer == null)
                    continue;

                // Saves from Gothic-Unity contain the NPC's position. Otherwise, the routine decides.
                if (vobNpc.Position != System.Numerics.Vector3.Zero)
                    SaveGameAddLazyLoadingNearby(npcContainer, vobNpc);
                else
                    SaveGameAddLazyLoadingAnywhere(npcContainer, vobNpc.ScriptWaypoint);
            }

            RunInitScriptsOfRestoredWorld();
            loading.FinalizePhase();
            _isInitialNpcLoadComplete = true;
        }

        public void InitNpcVobSaveGame(INpc vobNpc)
        {
            var npcContainer = AllocZkInstance(vobNpc);
            if (npcContainer == null)
                return;

            SaveGameAddLazyLoadingNearby(npcContainer, vobNpc);
        }

        /// <summary>
        /// Original Gothic uses this function to spawn an NPC instance into the world.
        /// We collect this data only and create NPCs/Monsters in chunks afterward.
        ///
        /// Nevertheless, we need to fill the NpcCache already, as there are the following statements inside Startup.d:
        ///     Wld_InsertNpc(GRD_282_Nek,"");
        ///     var C_NPC nek;
        ///     nek = Hlp_GetNpc(GRD_282_Nek);
        /// --> We need to provide the NpcInstance for Hlp_GetNpc() already during fill up time. Even if we don't have a
        ///     working mesh etc.
        /// --> Otherwise we get a NPE.
        /// --> We will fill the NpcCache with proper values later.
        /// </summary>
        public void ExtWldInsertNpc(int npcInstanceIndex, string spawnPoint)
        {
            // NPCs of a restored world exist already.
            if (_saveGameService.IsRunningInitScriptsOfRestoredWorld)
                return;

            var userDataObject = AllocZkInstance(npcInstanceIndex);

            // Like the engine, the instance script runs at once: the STARTUP_* script changes an NPC right after
            // inserting it (G1 kills Nek: Npc_ChangeAttribute(nek, ATR_HITPOINTS, -nek.attribute[ATR_HITPOINTS_MAX])).
            // Run later, the script read 0 hit points there, and Nek got his full health afterwards.
            InitNewInstance(userDataObject);

            if (_isInitialNpcLoadComplete)
            {
                Logger.Log($"Wld_InsertNpc called after the initial NPC load - spawning at '{spawnPoint}' now.",
                    LogCat.Npc);
                SpawnInsertedNpc(userDataObject, spawnPoint);
                return;
            }

            // For mesh creation later, we need to store that there is a new NPC or a duplicate Monster to be spawned.
            _tmpWldInsertNpcData.Add((userDataObject, spawnPoint));
        }

        /// <summary>
        /// Spawns an NPC during gameplay (not during world loading), e.g. by the Marvin spawn cheat.
        /// The NPC is lazy loaded like all others: its mesh is created once the culling marks it visible.
        /// </summary>
        public GameObject SpawnNpcRuntime(int npcIndex, Vector3 position, Quaternion rotation,
            NpcInstance summonedBy = null)
        {
            return SpawnNpcRuntime(npcIndex, position, rotation, out _, summonedBy);
        }

        /// <summary>
        /// spawned: the new NPC.
        /// </summary>
        public GameObject SpawnNpcRuntime(int npcIndex, Vector3 position, Quaternion rotation, out NpcContainer spawned,
            NpcInstance summonedBy = null)
        {
            var container = AllocZkInstance(npcIndex);
            spawned = container;
            container.SummonedBy = summonedBy;

            // Same placement as a world-load NPC (free area around the spot + culling entry). A mid-game
            // Wld_InsertNpc spawn needs the same steps; once both exist, they should share one method.
            var go = InitLazyLoadNpc(container);
            go.transform.SetPositionAndRotation(GetFreeAreaAtSpawnPoint(position), rotation);
            _npcMeshCullingService.AddCullingEntry(go);

            // The engine's default walk mode is running; G1's ZS_MM_SummonedByPC never sets one, so a summoned golem
            // walked after the hero (it only ran in fights).
            if (summonedBy != null && container.Vob?.AiHuman != null)
                container.Vob.AiHuman.WalkMode = (int)VmGothicEnums.WalkMode.Run;
            return go;
        }

        [CanBeNull]
        private NpcContainer AllocZkInstance(INpc vobNpc)
        {
            var instanceName = string.IsNullOrEmpty(vobNpc.NpcInstance) ? vobNpc.Name : vobNpc.NpcInstance;
            var symbol = _gameStateService.GothicVm.GetSymbolByName(instanceName);
            if (symbol == null)
            {
                Logger.LogWarning($"NPC instance {instanceName} from save game doesn't exist in scripts. Skipping it.",
                    LogCat.Npc);
                return null;
            }

            var userDataObject = AllocZkInstance(symbol.Index);
            userDataObject.Vob = (NpcProxy)vobNpc;
            
            return userDataObject;
        }

        private NpcContainer AllocZkInstance(int npcIndex)
        {
            var npcSymbol = Vm.GetSymbolByIndex(npcIndex)!;
            var npcInstance = Vm.AllocInstance<NpcInstance>(npcSymbol);

            // Like the engine (OpenGothic Npc::Npc), an NPC starts with its instance number as id, and its script may
            // set another one. Only the hero's script sets 0 - mod scripts recognize him by "self.id == 0": with
            // monsters at 0, New Balance (Gothic 2 mod) killed the hero as soon as a skeleton equipped its sword
            // (EQUIP_KILLHERO).
            npcInstance.Id = npcIndex;

            var userDataObject = new NpcContainer
            {
                Instance = npcInstance,
                Vob = new NpcProxy(npcIndex),
                Props = new()
            };
            
            // We reference our object as user data to retrieve it whenever a Daedalus External provides an NpcInstance
            // as input.
            // With this, we can always switch between our Gothic data and ZenKit data.
            npcInstance.UserData = userDataObject;

            // IMPORTANT!: NpcInstance.UserData stores a weak pointer. i.e., if we do not store the local variable, it
            // would get removed.
            _multiTypeCacheService.NpcCache.Add(userDataObject);

            return userDataObject;
        }

        /// <summary>
        /// Daedalus will walk through the whole Wld_InsertNpc() calls once.
        /// </summary>
        private void NewRunDaedalus()
        {
            // We need to set self=... --> Otherwise we get an NPE C_NPC.id/.name is not in NULL object
            Vm.GlobalSelf = Vm.GlobalHero;
            InsertWorldFileNpcs();
            
            if(Vm.GetSymbolByName("STARTUP_GLOBAL") != null)
                _gameStateService.GothicVm.Call("STARTUP_GLOBAL");
            // Before the world's NPCs are made (their scripts read the global variables).
            GlobalEventDispatcher.StartupGlobalCalled.Invoke();
            
            // Inside Startup.d, it's always STARTUP_{MAPNAME} and INIT_{MAPNAME}
            // FIXME - Inside Startup.d some Startup_*() functions also call Init_*() some not. How to handle properly?
            // (Force calling it here? Even if done twice?)
            _gameStateService.GothicVm.Call($"STARTUP_{_saveGameService.CurrentWorldName.ToGothicWorldName()}");

            CallInitScripts(); // call init as well, as per opengothic
        }

        /// <summary>
        /// NPCs that stand in the world file itself instead of a STARTUP_* script
        /// (ResourceCacheService.GetWorldFileNpcs).
        /// They are there before the scripts run, like in the engine.
        /// </summary>
        private void InsertWorldFileNpcs()
        {
            var worldFileNpcs = _resourceCacheService.GetWorldFileNpcs(_saveGameService.CurrentWorldName);
            foreach (var (instance, position) in worldFileNpcs)
            {
                var symbol = Vm.GetSymbolByName(instance);
                var point = _wayNetService.FindNearestWayPoint(position.ToUnityVector());
                if (symbol == null || point == null)
                {
                    Logger.LogWarning($"NPC '{instance}' of the world file has no script or no waypoint near - " +
                                      "skipped.", LogCat.Npc);
                    continue;
                }

                Logger.Log($"NPC '{instance}' of the world file inserted at {point.Name}.", LogCat.Npc);
                ExtWldInsertNpc(symbol.Index, point.Name);
            }
        }

        /// <summary>
        /// Like original Gothic, INIT_GLOBAL and INIT_{WORLD} run on every world load (STARTUP_* only on the first
        /// visit).
        /// Insertions are skipped, as NPCs and items of a restored world exist already.
        /// </summary>
        private void RunInitScriptsOfRestoredWorld()
        {
            Vm.GlobalSelf = Vm.GlobalHero;
            _saveGameService.RunInitScriptsOfRestoredWorld(CallInitScripts);
        }

        private void CallInitScripts()
        {
            // A loaded game has the saved variables now.
            GlobalEventDispatcher.InitGlobalCalling.Invoke();
            if (Vm.GetSymbolByName("INIT_GLOBAL") != null)
                Vm.Call("INIT_GLOBAL");

            var worldInitName = $"INIT_{_saveGameService.CurrentWorldName.ToGothicWorldName()}";
            if (Vm.GetSymbolByName(worldInitName) != null)
                Vm.Call(worldInitName);
        }

        /// <summary>
        /// Now we will create the NPCs step-by-step to ensure smooth loading screen fps.
        /// </summary>
        private async Task NewAddLazyLoading(LoadingService loading)
        {
            loading.SetPhase(nameof(WorldLoadingBarHandler.ProgressType.Npc), _tmpWldInsertNpcData.Count);

            // By index: an NPC's script can insert more NPCs while they are created (Dolina Zombie, Gothic 1 mod).
            for (var i = 0; i < _tmpWldInsertNpcData.Count; i++)
            {
                var element = _tmpWldInsertNpcData[i];

                // Update the progress bar and check if we need to wait for the next frame now (As some conditions
                // skip -continue- end of loop and would skip check)
                loading.Tick();
                await _frameSkipperService.TrySkipToNextFrame();

                SpawnInsertedNpc(element.npc, element.spawnPoint);
            }

            _tmpWldInsertNpcData.ClearAndReleaseMemory();
            
            // Full loading of NPCs is done.
            loading.FinalizePhase();
        }

        /// <summary>
        /// Places an NPC from Wld_InsertNpc into the world: resolves its spawn point, assigns the FP/WP, positions the
        /// GameObject and registers it for mesh culling. Used by the initial spawn and by mid-game Wld_InsertNpc calls.
        /// </summary>
        private void SpawnInsertedNpc(NpcContainer npc, string spawnPointName)
        {
            var go = InitLazyLoadNpc(npc);

            var spawnPoint = GetSpawnPoint(npc, spawnPointName);
            if (spawnPoint == null)
            {
                Logger.LogWarning($"Cannot spawn NPC as waypoint {spawnPointName} does not exist.", LogCat.Npc);

                // FIXME - Destroy GO and NPCInstance
                //         (Do not save the instance inside SaveGame as G1 is also removing it?)
                return;
            }

            if (spawnPoint.IsFreePoint())
            {
                npc.Props.CurrentFreePoint = (FreePoint)spawnPoint;
            }
            else
            {
                npc.Props.CurrentWayPoint = (WayPoint)spawnPoint;
            }

            go.transform.SetPositionAndRotation(spawnPoint.Position, spawnPoint.Rotation);
            _npcMeshCullingService.AddCullingEntry(go);
        }

        /// <summary>
        /// Initialize an NPC which is close to our hero in a save game.
        /// </summary>
        private void SaveGameAddLazyLoadingNearby(NpcContainer npc, INpc npcVob)
        {
            var go = InitLazyLoadNpc(npc);

            go.transform.SetPositionAndRotation(npcVob.Position.ToUnityVector(), npcVob.Rotation.ToUnityQuaternion());
            _npcMeshCullingService.AddCullingEntry(go);
        }

        /// <summary>
        /// Basically the same logic as SaveGameAddLazyLoadingNearby() but we use the Routine's WP to get the position
        /// from.
        /// </summary>
        private void SaveGameAddLazyLoadingAnywhere(NpcContainer npc, string fallbackWayPoint)
        {
            var go = InitLazyLoadNpc(npc);

            var spawnPoint = GetSpawnPoint(npc, fallbackWayPoint);

            // When loading a save game from G1, e.g. TPL_1401_GorNaKosh's WP is wrong. His WP only exists in Old Mine,
            // but he is also named inside STARTUP_SUB_PSICAMP() which is on world.zen. Simply removing them for now.
            if (spawnPoint == null)
            {
                Logger.LogWarning($"Cannot spawn NPC {npc.Instance.GetName(NpcNameSlot.Slot0)} as waypoint " +
                                  $"{npc.Props.RoutineCurrent?.Waypoint}/{fallbackWayPoint} does not exist.",
                    LogCat.Npc);
                Object.Destroy(go);
                return;
            }
            if (spawnPoint.IsFreePoint())
                npc.Props.CurrentFreePoint = (FreePoint)spawnPoint;
            else
                npc.Props.CurrentWayPoint = (WayPoint)spawnPoint;
            go.transform.SetPositionAndRotation(spawnPoint.Position, spawnPoint.Rotation);

            // Prepare some variables, which need to be calculated from save game.
            // We simply say: Restart whole logic for NPCs  .
            // FIXME - It's a hack for now, as the normal Vob.*Routine/*State variables aren't handled as of now.
            npc.Props.CurrentLoopState = LoopState.None;
            npc.Vob.CurrentStateValid = false;
            npc.Vob.NextStateValid = false;
            
            _npcMeshCullingService.AddCullingEntry(go);
        }

        // Just some number to find a monster easier when debugging in Unity Inspector.
        private int _monsterIndex;
        
        /// <summary>
        /// InitZkInstance and create a GameObject for the NPC to be loaded later.
        /// </summary>
        public GameObject InitLazyLoadNpc(NpcContainer npc)
        {
            InitZkInstance(npc);
            var go = new GameObject();
            go.SetParent(RootGo);

            if (npc.Instance.HasScriptId())
                go.name = $"{npc.Instance.GetName(NpcNameSlot.Slot0)} ({npc.Instance.Id})";
            else
                go.name = $"{npc.Instance.GetName(NpcNameSlot.Slot0)} ({_monsterIndex++})";

            var loader = go.AddComponent<NpcLoader>();
            loader.Npc = npc.Instance;

            return go;
        }

        private void InitNewInstance(NpcContainer npc)
        {
            Vm.InitInstance(npc.Instance);
            npc.Vob.CopyFromInstanceData(npc.Instance);
            npc.IsInstanceInitialized = true;
        }

        private void InitZkInstance(NpcContainer npc)
        {
            // As we have our back reference between NpcInstance and NpcData, we can now initialize the object on
            // ZenKit side. Lookups like Npc_SetTalentValue() will work now as NpcInstance.UserData() points to our
            // object which stores the information.
            if (npc.Vob.IsRestored)
            {
                _saveGameService.InitNpcInstanceFromSave(npc, () => Vm.InitInstance(npc.Instance));
                // Scripts changing it from now on aren't its constructor (EquipDomain: armor scripts).
                npc.IsInstanceInitialized = true;
            }
            else if (!npc.IsInstanceInitialized)
            {
                InitNewInstance(npc);
            }

            // NpcInstance is the initialized Daedalus Instance which contains initial data.
            // Vob.Npc contains runtime information. If no runtime information is set (new game started / world
            // entered for the first time), we use the initial data.
            if (npc.Vob.CurrentRoutine.IsNullOrEmpty())
            {
                npc.Vob.CurrentRoutine = _gameStateService.GothicVm.GetSymbolByIndex(npc.Instance.DailyRoutine)!.Name;
            }

            _npcRoutineService.ExchangeRoutine(npc.Instance, npc.Vob.CurrentRoutine);
        }

        /// <summary>
        /// Mdl_SetModelScale like the engine (OpenGothic Npc::setScale): the NPC is shown and collides at the vob's
        /// model scale - young and giant monster variants, the Shrink spell (ZS_MagicShrink scales a monster down).
        /// Not set (0) is the normal size. Found on BoroBongo's branch.
        /// </summary>
        public void ApplyModelScale(NpcContainer container)
        {
            // The VR hero's object is the player rig - it isn't scaled.
            if (container?.Go == null || container.PrefabProps?.IsHero() == true)
                return;

            var scale = container.Vob.ModelScale;
            var isValidScale = scale.X > 0f && scale.Y > 0f && scale.Z > 0f;
            // Not set (all 0) is the normal size, any other component <= 0 a script error.
            if (!isValidScale && scale != System.Numerics.Vector3.Zero &&
                _invalidModelScaleLogged.Add(container.Vob.Name))
            {
                Logger.LogWarning($"Mdl_SetModelScale: {container.Vob.Name} has the invalid scale {scale} - " +
                                  "shown at normal size.", LogCat.Npc);
            }

            var unityScale = isValidScale ? new Vector3(scale.X, scale.Y, scale.Z) : Vector3.one;
            if (container.Go.transform.localScale == unityScale)
                return;

            container.Go.transform.localScale = unityScale;
        }

        public void InitNpc(NpcInstance npcInstance, GameObject lazyLoadGo)
        {
            var npcData = npcInstance.GetUserData();
            var newNpc = _resourceCacheService.TryGetPrefabObject(PrefabType.Npc, parent: lazyLoadGo)!;
            var props = npcData.Props;

            // We set the root of Prefab as the new Root object. LazyLoading Root-GO isn't needed for anything, but
            // it's name anymore.
            newNpc.name = "Root";
            npcData.Go = newNpc;

            lazyLoadGo.transform.GetPositionAndRotation(out var lazyPos, out var lazyRot);

            // The NPC's new body stands at the spot already - the check must not move the NPC away from itself.
            var finalSpawnPos = GetFreeAreaAtSpawnPoint(lazyPos, newNpc);

            var mdhName = string.IsNullOrEmpty(props.MdhNameOverlay)
                ? props.MdhNameBase
                : props.MdhNameOverlay;
            _meshService.CreateNpc(newNpc.name, props.MdmName, mdhName, props.BodyData,
                finalSpawnPos, lazyRot, lazyLoadGo, newNpc, isHitboxExpected: true);

            // We don't need specific locations of initial LazyLoading GO anymore.
            lazyLoadGo.transform.SetPositionAndRotation(default, default);

            // A scaled NPC (a young or giant monster, a shrunk one after loading) keeps its size.
            ApplyModelScale(npcData);

            foreach (var equippedItem in props.EquippedItems)
            {
                _meshService.CreateNpcWeapon(newNpc, equippedItem, (VmGothicEnums.ItemFlags)equippedItem.MainFlag,
                    (VmGothicEnums.ItemFlags)equippedItem.Flags);
            }
            
            // Some monsters have equipped weapons directly in their hands.
            if (props.CurrentItem > 0)
            {
                var weaponInHand = _vmCacheService.TryGetItemData(props.CurrentItem);
                _meshService.CreateNpcWeapon(newNpc, weaponInHand, (VmGothicEnums.ItemFlags)weaponInHand.MainFlag,
                    (VmGothicEnums.ItemFlags)weaponInHand.Flags, true);
            }

            // Fatness and ghosts need the finished body, weapons included.
            _npcLookService.Apply(npcData);
        }

        /// <summary>
        /// The NPC's visual body changed (NpcVisualBodyChanged: an armor (un)equipped, Mdl_SetVisualBody) after its
        /// mesh was built: the body is swapped on the existing skeleton, like the engine (G2 Greg putting on the
        /// farmer clothes). Not built yet (lazy loading): InitNpc builds it from props.MdmName later. The hero is
        /// skipped - his GameObject is the player rig, the VR hero body rebuilds itself.
        /// </summary>
        public void RebuildBody(NpcContainer npc)
        {
            if (npc?.Go == null || npc.Vob == null || npc.Vob.Player)
                return;

            var props = npc.Props;
            if (string.IsNullOrEmpty(props.MdmName))
                return;

            var mdhName = string.IsNullOrEmpty(props.MdhNameOverlay)
                ? props.MdhNameBase
                : props.MdhNameOverlay;
            if (!_meshService.RebuildNpcBody(npc.Go, props.MdmName, mdhName, props.BodyData))
                return;

            // Fatness and ghosts are set on the body's materials - the new ones need them too.
            _npcLookService.Apply(npc);
            Logger.Log($"[ArmorVisual] {npc.Instance.GetName(NpcNameSlot.Slot0)}: body rebuilt as '{props.MdmName}'",
                LogCat.Npc);
        }

        [CanBeNull]
        private WayNetPoint GetSpawnPoint(NpcContainer npc, string fallbackSpawnPoint)
        {
            // Find the right spawn point based on the currently active routine.
            if (npc.Props.RoutineCurrent != null)
            {
                var routineSpawnPointName = npc.Props.RoutineCurrent.Waypoint;
                var wp = _wayNetService.GetWayNetPoint(routineSpawnPointName);

                // Some Routines have a misspelled WP name. (e.g. Graham at 8am [..]OUSIDE[...] - >T< missing)
                // We will therefore do a fallback to the previous routine.
                if (wp == null)
                    return _wayNetService.GetWayNetPoint(npc.Props.RoutinePrevious.Waypoint);
                else
                    return wp;
            }
            // Fallback: If no routine exists, spawn at the spot which is named inside Wld_insertNpc()
            else
            {
                return _wayNetService.GetWayNetPoint(fallbackSpawnPoint);
            }
        }

        /// <summary>
        /// Check if NPC/Monster will spawn inside another and do a circulated free V3 check around the area.
        /// </summary>
        /// <param name="ownNpc">The NPC's own body if it exists already - its colliders don't count as an obstacle.
        /// </param>
        public Vector3 GetFreeAreaAtSpawnPoint(Vector3 positionToScan, GameObject ownNpc = null)
        {
            var isPositionFound = false;
            var testRadius = 1f; // ~2x size of normal bounding box of an NPC.
            // Some FP/WP are on a hill. The spawn check will therefore lift the location for a little to not interfere
            // with world mesh collision check.
            var groundControlDifference = new Vector3(0, 1f, 0);
            var initialSpawnPointGroundControl = positionToScan + groundControlDifference;
            // VR ledge grab points near the player's hands aren't in the way.
            var blockingLayers = Physics.DefaultRaycastLayers & ~(1 << Constants.ClimbAnchorLayer);

            // Check if the spawn point is free.
            if (IsAreaFree(initialSpawnPointGroundControl, testRadius / 2, ownNpc, blockingLayers))
            {
                return positionToScan;
            }

            // Alternatively let's circle around the spawn point if multiple NPCs spawn onto the same one.
            // Circle around at least x-times.
            // G1: Orc-dogs are in a big crowd. We therefore need to draw a location circle multiple times to spawn them
            // all.
            for (var currentRadius = testRadius; currentRadius <= testRadius * 2; currentRadius += testRadius)
            {
                for (var angle = 0f; angle < 360f; angle += 36f)
                {
                    var angleInRadians = angle * Mathf.Deg2Rad;
                    var offsetPoint = new Vector3(Mathf.Cos(angleInRadians) * currentRadius, 0,
                        Mathf.Sin(angleInRadians) * currentRadius);
                    var checkPointGroundControl = initialSpawnPointGroundControl + offsetPoint;

                    // Check if the point is clear (no obstacles)
                    if (IsAreaFree(checkPointGroundControl, testRadius / 2, ownNpc, blockingLayers))
                    {
                        return positionToScan + offsetPoint;
                    }
                }
            }

            Logger.LogError($"No suitable spawn point found for NPC at >{positionToScan}<. Circle search didn't find " +
                            "anything!", LogCat.Npc);
            return default;
        }

        /// <summary>
        /// Like Physics.CheckSphere on these layers, but the colliders of ownNpc don't count.
        /// </summary>
        private bool IsAreaFree(Vector3 position, float radius, GameObject ownNpc, int layers)
        {
            var count = Physics.OverlapSphereNonAlloc(position, radius, _spawnCheckHits, layers);
            for (var i = 0; i < count; i++)
            {
                if (ownNpc == null || !_spawnCheckHits[i].transform.IsChildOf(ownNpc.transform))
                    return false;
            }

            return true;
        }
    }
}
