using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Gothic.Core.Adapters.UI.LoadingBars;
using Gothic.Core.Adapters.Vob;
using Gothic.Core.Creator;
using Gothic.Core.Domain.Inventory;
using Gothic.Core.Domain.Culling;
using Gothic.Core.Domain.Vobs;
using Gothic.Core.Const;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Config;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vob;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Culling;
using Gothic.Core.Services.World;
using Gothic.Core.Extensions;
using Gothic.Core.Services.Npc;
using JetBrains.Annotations;
using MyBox;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;
using Object = UnityEngine.Object;

namespace Gothic.Core.Services.Vobs
{
    public class VobService : ILazyInitQueue
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly VmCacheService _vmCacheService;
        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly FrameSkipperService _frameSkipperService;
        [Inject] private readonly VobSoundCullingService _vobSoundCullingService;
        [Inject] private readonly UnityMonoService _unityMonoService;
        [Inject] private readonly AudioService _audioService;
        [Inject] private readonly MultiTypeCacheService _multiTypeCacheService;
        [Inject] private readonly SaveGameService _saveGameService;
        [Inject] private readonly WayNetService _wayNetService;
        [Inject] private readonly VobMeshCullingService _vobMeshCullingService;
        [Inject] private readonly CutsceneCameraService _cutsceneCameraService;
        
        // Supporter class where the whole Init() logic is outsourced for better readability.
        private readonly VobInitializerDomain _initializerDomain = new VobInitializerDomain().Inject();

        // Per item instance (symbol index) the item Wld_InsertItem put into the world last (GetLastInsertedItem).
        private readonly Dictionary<int, VobContainer> _lastInsertedItems = new();


        public Dictionary<string, List<(int hour, int minute, int status)>> ObjectRoutines = new();
        
        private const float _interactableLookupDistance = 10f; // meter
        private const float _itemNotInWorldLogInterval = 5f; // seconds
        private float _nextItemNotInWorldLogTime;
        


        private Dictionary<VirtualObjectType, GameObject> _vobTypeParentGOs = new();
        private GameObject _vobRootGo;
        private readonly NearestFirstQueue<VobLoader> _objectsToInitQueue = new();

        // VOBs initialized per frame even if the frame's share is used up already. In busy places (Khorinis) the
        // rest of the frame takes the share before the queue runs: one per frame, thousands of VOBs took minutes.
        private const int _minVobInitsPerFrame = 10;

        /// <summary>
        /// VOBs of the world still waiting to be created (spawned NPCs wait for them before they snap to the ground).
        /// </summary>
        public bool HasPendingVobInits => _objectsToInitQueue.Count > 0;

        private int _dispatchTriggerDepth;

        public VobVisibilityDomain Visibility { get; } = new(() => Object
            .FindObjectsByType<VobLoader>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .Select(loader => loader.Container));
        private const int _maxDispatchTriggerDepth = 8;

        // Important: All of them are not culled!
        private static readonly VirtualObjectType[] _vobTypesNonLazyLoading =
        {
            // FIXME - As we want to cull these two, we can simply lazyLoad them
            // VirtualObjectType.zCVobSound,
            // VirtualObjectType.zCVobSoundDaytime,
            VirtualObjectType.oCZoneMusic,
            VirtualObjectType.oCZoneMusicDefault,
            VirtualObjectType.zCVobSpot,
            VirtualObjectType.zCVobStartpoint,
            VirtualObjectType.oCTriggerChangeLevel,
            VirtualObjectType.zCMover,
            VirtualObjectType.zCPFXController,
            VirtualObjectType.zCTriggerList,
            VirtualObjectType.oCTriggerScript,
            VirtualObjectType.zCCodeMaster,
            VirtualObjectType.zCTrigger,
            VirtualObjectType.zCTriggerUntouch,
            VirtualObjectType.zCTriggerWorldStart,
            VirtualObjectType.zCMoverController,
            VirtualObjectType.zCMessageFilter,
            // A damage zone has no visual to be culled by - it hurts NPCs everywhere.
            VirtualObjectType.oCTouchDamage,
            VirtualObjectType.zCVobLevelCompo
        };

        public void Init()
        {
            _unityMonoService.StartCoroutine(InitVobCoroutine());
            GlobalEventDispatcher.LoadGameStart.AddListener(PreWorldCreate);

            // Decoupling Culling logic from actual init logic.
            _initializerDomain.ChildVobCreated = RegisterUsableMob;
            GlobalEventDispatcher.VobMeshCullingChanged.AddListener(InitVob);
            GlobalEventDispatcher.LockPickComboBroken.AddListener((lockPick, _, _) => lockPick.VobAs<IItem>().Amount--);
            GlobalEventDispatcher.LockPickComboFinished.AddListener((_, containerOrDoor, _) =>
            {
                if (containerOrDoor.Vob is IContainer container)
                    container.IsLocked = false;
                else if (containerOrDoor.Vob is IDoor door)
                    door.IsLocked = false;
            });
        }

        /// <summary>
        /// Name lookups of the previous world must not survive a world change: called on LoadGameStart (new game,
        /// loading a save) and by BootstrapService for level changes (oCTriggerChangeLevel).
        /// </summary>
        public void PreWorldCreate()
        {
            _gameStateService.VobsInteractable.Clear();
            _gameStateService.ClearNamedVobs();
            _cutsceneCameraService.ClearWorld();
            _lastInsertedItems.Clear();
            Visibility.Clear();
            Logger.ResetWarningsOnce(); // "warn once" means once per world
        }

        /// <summary>
        /// Load VOBs during world creation. The VOBs itself are then lazy loaded (i.e. when Culling kicks in, a Loading component
        /// will take care of initializing later) or some of them are loaded immediately (e.g. Spots).
        /// </summary>
        public async Task CreateWorldVobsAsync(DeveloperConfig config, LoadingService loading, List<IVirtualObject> vobs, GameObject root)
        {
            PreCreateWorldVobs(vobs, root, loading);
            _initializerDomain.ClearCreatedEarly();
            await CreateWorldVobs(config, loading, vobs);
            // The counted total is too high (see GetTotalVobCount) - the bar's VOB part is full now.
            loading.FinalizePhase();

            // Ensure all Vob skeletons are created.
            await Task.Yield();

            PostCreateWorldVobs();
        }

        /// <summary>
        /// The collider belongs to a VOB of the current world (all VOBs live under the world's VOB root).
        /// </summary>
        public bool IsVobCollider(Collider collider)
        {
            return _vobRootGo != null && collider != null && collider.transform.IsChildOf(_vobRootGo.transform);
        }

        public GameObject GetRootGameObjectOfType(VirtualObjectType type)
        {
            if (_vobTypeParentGOs.IsEmpty())
                return null; // e.g., within Lab or as fallback on errors.
            
            if (_vobTypeParentGOs.TryGetValue(type, out var parentGo))
            {
                return parentGo;
            }
            else
            {
                Logger.LogError($"No suitable root GO found for type >{type}<", LogCat.Vob);
                return null;
            }
        }

        /// <summary>
        /// Some VOBs are initialized eagerly (e.g. when there is no performance benefit in doing so later or its needed directly).
        /// </summary>
        public void InitVobNow(VobContainer container)
        {
            _initializerDomain.InitVob(container.Vob, container.Go, default, true);
        }
        
        /// <summary>
        /// First time a VOB is made visible: Create it.
        /// </summary>
        public void InitVob(GameObject go)
        {
            go.TryGetComponent(out VobLoader loaderComp);

            // IsQueued ensures we do not add elements to be loaded twice (without an O(n) Queue.Contains() check).
            if (loaderComp == null || loaderComp.IsLoaded || loaderComp.IsQueued)
            {
                return;
            }

            loaderComp.IsQueued = true;
            _objectsToInitQueue.Enqueue(loaderComp, go.transform.position);
        }

        public int CountQueuedWithin(Vector3 center, float radius)
        {
            return _objectsToInitQueue.CountWithin(center, radius);
        }

        public void SetInitFocus(Vector3 center, float radius)
        {
            _objectsToInitQueue.SetFocus(center, radius);
        }

        public void ClearInitFocus()
        {
            _objectsToInitQueue.ClearFocus();
        }

        /// <summary>
        /// Initializes queued VOBs nearest to the camera first, at least _minVobInitsPerFrame, then until this
        /// frame's share is used up.
        /// </summary>
        private IEnumerator InitVobCoroutine()
        {
            while (true)
            {
                if (_cutsceneCameraService.TryGetViewPosition(out var viewPosition))
                    _objectsToInitQueue.UpdateOrder(viewPosition);
                else
                    _objectsToInitQueue.UpdateOrderAroundCamera();

                var initCount = 0;
                while (_objectsToInitQueue.TryDequeue(out var item))
                {
                    // Destroyed in the meantime (e.g. world change).
                    if (item == null)
                        continue;

                    item.IsLoaded = true;

                    // We assume that each loaded VOB is centered at parent=0,0,0.
                    // Should work smoothly until we start lazy loading sub-vobs ;-)
                    try
                    {
                        _initializerDomain.InitVob(item.Container.Vob, item.gameObject, default, true);
                    }
                    catch (Exception e)
                    {
                        Logger.LogError($"Failed to init VOB {item.name}: {e}", LogCat.Vob);
                    }

                    if (++initCount >= _minVobInitsPerFrame && _frameSkipperService.IsFrameBudgetUsed)
                        break;
                }

                yield return null;
            }
        }

        /// <summary>
        /// Create item with mesh only. No special handling like grabbing etc.
        /// e.g. used for NPCs drinking beer mesh in their hand.
        /// </summary>
        public GameObject CreateItemMesh(int itemId, GameObject parentGo)
        {
            if (itemId == -1)
            {
                Logger.LogError("No ItemId found. Is this a bug on daedalus or our side?", LogCat.Vob);
                return null; // no item
            }
            var item = _vmCacheService.TryGetItemData(itemId);
            if (item == null)
            {
                Logger.LogWarning($"Symbol {itemId} is no item instance - no item mesh created.", LogCat.Vob);
                return null;
            }

            return _initializerDomain.CreateItemMesh(item, parentGo, default);
        }

        /// <summary>
        /// Create item with mesh only. No special handling like grabbing etc.
        /// e.g. used for an item a model script puts into an NPC's hand (DEF_CREATE_ITEM). Returns null when no mesh
        /// was built.
        /// </summary>
        public GameObject CreateItemMesh(string itemName, GameObject parentGo)
        {
            if (string.IsNullOrEmpty(itemName))
            {
                return null;
            }

            var item = _vmCacheService.TryGetItemData(itemName);
            if (item == null)
            {
                Logger.LogWarning($"'{itemName}' is no item instance in the scripts - no item mesh created.",
                    LogCat.Vob);
                return null;
            }

            return _initializerDomain.CreateItemMesh(item, parentGo, default);
        }

        /// <summary>
        /// To save memory, we can also Destroy Vobs and their Mesh+GO structure.
        /// </summary>
        public void DestroyVob(GameObject go)
        {
            throw new NotImplementedException();
        }
        
        private void PreCreateWorldVobs(List<IVirtualObject> vobs, GameObject rootGo, LoadingService loading)
        {
            loading.SetPhase(nameof(WorldLoadingBarHandler.ProgressType.VOB), GetTotalVobCount(vobs));

            _vobRootGo = rootGo;

            // We reset the GO dictionary.
            _vobTypeParentGOs = new();

            // Drop pending lazy-init entries from a previous world. Their VobLoader GOs are destroyed by now.
            _objectsToInitQueue.Clear();

            ObjectRoutines.ClearAndReleaseMemory();
            ObjectRoutines = new();

            // Create root VOB GOs.
            var allTypes = (VirtualObjectType[])Enum.GetValues(typeof(VirtualObjectType));
            foreach (var type in allTypes)
            {
                var newGo = new GameObject(type.ToString());
                newGo.SetParent(rootGo);

                _vobTypeParentGOs[type] = newGo;
            }
            
            _cutsceneCameraService.SetWorldVobs(vobs);
            // Logged once per world load (Quest 2 cost: only the named ones get hover components).
            int plainMobs = 0, namedPlainMobs = 0;
            PreLoadVobs(vobs, ref plainMobs, ref namedPlainMobs);
            Logger.Log($"[VobService] {namedPlainMobs} of {plainMobs} plain mobs (oCMOB) show a focus name when " +
                       "hovered (signposts, shop signs, graves).", LogCat.Vob);
        }

        private void PreLoadVobs(List<IVirtualObject> vobs, ref int plainMobs, ref int namedPlainMobs)
        {
            foreach (var vob in vobs)
            {
                PreLoadVob(vob);
                if (vob is ICutsceneCamera cutsceneCamera)
                    _cutsceneCameraService.Register(cutsceneCamera);
                if (vob.Type == VirtualObjectType.oCMOB)
                {
                    plainMobs++;
                    if (_vmCacheService.ShowsFocusNameOnHover(vob))
                        namedPlainMobs++;
                }
                PreLoadVobs(vob.Children, ref plainMobs, ref namedPlainMobs);
            }
        }
        
        /// <summary>
        /// Some elements change when the game loads them for the first time. We change these values here.
        /// </summary>
        private void PreLoadVob(IVirtualObject vob)
        {
            if (!_saveGameService.IsWorldEnteredFirstTime)
                return;

            switch (vob.Type)
            {
                case VirtualObjectType.zCVobSound:
                    vob.ShowVisual = false; // Always 0 in G1 save games.
                    break;
                case VirtualObjectType.zCVobLight:
                    vob.ShowVisual = true; // Always 1 in G1 save games.
                    break;
            }

            vob.PresetName = string.Empty; // Never set in any G1 save game.
        }

        /// <summary>
        /// Hint: The calculation is somewhat off: When we set a VOB to be lazy loaded, we will not calculate its children as "created".
        ///       Therefore, the loading bar will "hop" at the end, as we didn't calculate correctly. But it causes no harm.
        /// </summary>
        private int GetTotalVobCount(List<IVirtualObject> vobs)
        {
            return vobs.Count + vobs.Sum(vob => GetTotalVobCount(vob.Children));
        }

        private void PostCreateWorldVobs()
        {
            // DEBUG - If we want to load all VOBs at once, we need to initialize all LazyLoad objects now.
            if (!_configService.Dev.EnableVOBMeshCulling)
            {
                var lazyLoadVobs = Object.FindObjectsOfType<VobLoader>(true);
                lazyLoadVobs.ForEach(i => InitVob(i.gameObject));
            }
        }

        private async Task CreateWorldVobs(DeveloperConfig config, LoadingService loading, List<IVirtualObject> vobs,
            IVirtualObject parentVob = null)
        {
            foreach (var vob in vobs)
            {
                // It's simpler to have both of them in here.
                loading.Tick();
                await _frameSkipperService.TrySkipToNextFrame();
                
                switch (vob.Type)
                {
                    // A LevelCompo contains no data. Simply check its children.
                    case VirtualObjectType.zCVobLevelCompo:
                        await CreateWorldVobs(config, loading, vob.Children);
                        continue;
                    case VirtualObjectType.oCNpc:
                        GlobalEventDispatcher.CreateNpc.Invoke((INpc)vob);
                        continue;
                }

                // If our VOB type is ignored by Dev config, skip it and its children.
                if (!config.SpawnVOBTypes.Value.IsEmpty() && !config.SpawnVOBTypes.Value.Contains(vob.Type))
                {
                    continue;
                }

                // An unnamed zCVob without a visual only groups its children. As a lazy loader it never loaded (no visual =
                // no bounds = never "visible") and nothing below it appeared: The Chronicles Of Myrtana's intro ship.
                if (IsEmptyContainer(vob))
                {
                    await CreateWorldVobs(config, loading, vob.Children, parentVob);
                    continue;
                }

                var container = CreateContainerWithLoader(vob);
                container.ParentVob = parentVob;

                // Cutscene cameras, fog zones, ... aren't built (no visual, never lazy loaded), nor are decal/particle
                // VOBs while those visuals are off (both off in Production). Their children become VOBs of their own:
                // G2 Irdorath's camera VOBs carry the trigger lists that move its pillars and gates, its trap and bridge
                // triggers sit below particle VOBs, G2's treasure X marks below decals.
                if (vob.Children.Count > 0 &&
                    (VobInitializerDomain.IsUnbuiltVobType(vob.Type) || _initializerDomain.IsVisualDisabled(vob)))
                    await CreateWorldVobs(config, loading, vob.Children, vob);
                // Logic VOBs (triggers, trigger lists, scripts, free points, ...) below a lazily loaded VOB only existed
                // once the player came near it - a trigger sent from far away found nothing. They're created now.
                else if (vob.Children.Count > 0 && !_vobTypesNonLazyLoading.Contains(vob.Type))
                    await CreateLogicDescendants(config, loading, vob);

                if (_vobTypesNonLazyLoading.Contains(vob.Type))
                {
                    CreateVobNow(container);
                    AddToMobInteractableList(container);
                }
                else
                {
                    CreateVobLazily(container);

                    // We assume that all VOBs with meshes are lazy loaded only.
                    AddToMobInteractableList(container);
                }
            }
        }

        private static bool IsEmptyContainer(IVirtualObject vob)
        {
            return vob.Type == VirtualObjectType.zCVob && vob.Children.Count > 0 && string.IsNullOrEmpty(vob.Name) &&
                   string.IsNullOrEmpty(vob.Visual?.Name);
        }

        private async Task CreateLogicDescendants(DeveloperConfig config, LoadingService loading, IVirtualObject parent)
        {
            foreach (var child in parent.Children)
            {
                if (child.Id != 0 && IsEagerLogicType(child.Type))
                {
                    // Its lazily loaded parent skips it later.
                    _initializerDomain.MarkCreatedEarly(child);
                    await CreateWorldVobs(config, loading, new List<IVirtualObject> { child }, parent);
                }
                else if (child.Children.Count > 0)
                {
                    await CreateLogicDescendants(config, loading, child);
                }
            }
        }

        /// <summary>
        /// Logic VOBs created at once - movers (with their meshes and children) stay with their parent.
        /// </summary>
        private static bool IsEagerLogicType(VirtualObjectType type)
        {
            return _vobTypesNonLazyLoading.Contains(type) && type is not (VirtualObjectType.zCMover or
                VirtualObjectType.zCVobLevelCompo or VirtualObjectType.zCPFXController);
        }

        private VobContainer CreateContainerWithLoader(IVirtualObject vob)
        {
            var container = new VobContainer(vob);
            _multiTypeCacheService.VobCache.Add(container);

            container.Go = new GameObject($"{container.Vob.GetVisualName()} (Loader)");
            var loader = container.Go.AddComponent<VobLoader>();
            loader.Container = container;

            _initializerDomain.SetPosAndRot(container.Go, container.Vob.Position, container.Vob.Rotation);
            container.Go.SetParent(GetRootGameObjectOfType(container.Vob.Type));

            return container;
        }

        /// <summary>
        /// Eager loading a VOB simply means we call the Init() method immediately.
        /// </summary>
        private void CreateVobNow(VobContainer container)
        {
            container.Go.GetComponent<VobLoader>().IsLoaded = true;
            InitVobNow(container);
        }

        public VobContainer CreateItem(IItem item)
        {
            var container = CreateContainerWithLoader(item);
            // Not a world item until it is dropped into the world's VOB list (IsItemLyingInWorld).
            container.IsMadeFromInventory = true;

            CreateVobNow(container);

            return container;
        }

        /// <summary>
        /// An item outside the world list, e.g. for inventory pages, holsters and chest slots.
        /// </summary>
        public VobContainer CreateItem(string itemName, int amount)
        {
            return CreateItem(new Item
            {
                Name = itemName,
                Visual = new VisualMesh(),
                Instance = itemName,
                Amount = amount
            });
        }
        
        /// <summary>
        /// With a user, like the engine, a mob whose slots (ZS_*) are all used by
        /// other NPCs isn't free - two miners spawned next to each other hacked at the same ore vein. A bench with two
        /// slots takes two.
        /// </summary>
        [CanBeNull]
        public VobContainer GetFreeInteractableWithin10M(Vector3 position, string visualScheme,
            NpcContainer user = null)
        {
            if (!_gameStateService.VobsInteractable.TryGetValue(visualScheme.ToUpper(), out var vobs))
                return null;

            var candidates = vobs
                .Where(mob => Vector3.Distance(GetMobPosition(mob), position) < _interactableLookupDistance)
                .OrderBy(mob => Vector3.Distance(GetMobPosition(mob), position));

            if (user == null)
                return candidates.FirstOrDefault();

            foreach (var mob in candidates)
            {
                if (GetOtherMobUsers(mob, user).Count() < GetSlotCount(mob))
                    return mob;
            }

            Logger.Log($"[VobService] No free '{visualScheme}' within {_interactableLookupDistance} m for " +
                       $"{user.Instance?.GetName(ZenKit.Daedalus.NpcNameSlot.Slot0)}", LogCat.Vob);
            return null;
        }

        /// <summary>
        /// A child VOB goes with its parent (a mover) - where it is now, not where the world file has it.
        /// </summary>
        private static Vector3 GetMobPosition(VobContainer mob)
        {
            return mob.ParentVob != null && mob.Go
                ? mob.Go.transform.position
                : mob.Vob.Position.ToUnityVector();
        }

        /// <summary>
        /// Mob_HasItems: how many of the item the chest of that name holds (OpenGothic WorldObjects::hasItems), 0 if
        /// there is no such chest. Its content string is what the chest holds: filled from the world, written back by
        /// the chest's slots once it was opened.
        /// </summary>
        public int ExtMobHasItems(string mobName, int itemInstance)
        {
            if (!TryGetNamedContainer(mobName, out var container))
            {
                Logger.LogWarningOnce($"MobHasItems.{mobName}",
                    $"Mob_HasItems: no chest named '{mobName}' in this world - answering 0.", LogCat.Vob);
                return 0;
            }

            var itemName = _gameStateService.GothicVm.GetSymbolByIndex(itemInstance)?.Name;
            if (itemName == null)
            {
                Logger.LogWarning($"Mob_HasItems: item {itemInstance} is no script symbol - answering 0.", LogCat.Vob);
                return 0;
            }

            return container.Contents.UnpackItems()
                .Where(i => i.Name.EqualsIgnoreCase(itemName))
                .Sum(i => i.Amount);
        }

        /// <summary>
        /// Mob_CreateItems: puts items into the chest of that name. They're saved with its contents.
        /// </summary>
        public void ExtMobCreateItems(string mobName, int itemInstance, int amount)
        {
            // Chests of a restored world have their contents already (INIT_* scripts run again).
            if (_saveGameService.IsRunningInitScriptsOfRestoredWorld || amount <= 0)
                return;

            var itemName = _gameStateService.GothicVm.GetSymbolByIndex(itemInstance)?.Name;
            if (itemName == null || !TryGetNamedContainer(mobName, out var container))
            {
                Logger.LogWarning($"Mob_CreateItems: no chest '{mobName}' in this world or no item {itemInstance} " +
                                  $"({itemName}) - nothing added.", LogCat.Vob);
                return;
            }

            new ContainerInventoryOwner(container).Add(itemName, amount);
            Logger.Log($"Mob_CreateItems: {amount}x {itemName} into '{mobName}'.", LogCat.Vob);
        }

        private bool TryGetNamedContainer(string mobName, out IContainer container)
        {
            container = null;
            if (!mobName.IsNullOrEmpty() &&
                _gameStateService.VobsContainer.TryGetValue(mobName.ToUpperInvariant(), out var vobContainer))
                container = vobContainer.VobAs<IContainer>();
            return container != null;
        }

        public void ExtWldInsertItem(int itemInstance, string spawnPoint)
        {
            if (string.IsNullOrEmpty(spawnPoint) || itemInstance <= 0)
                return;

            // Items of a restored world exist already (INIT_* scripts run again).
            if (_saveGameService.IsRunningInitScriptsOfRestoredWorld)
                return;

            var activeTypes = _configService.Dev.SpawnVOBTypes.Value;
            if (!_configService.Dev.EnableVOBs || (!activeTypes.IsEmpty() && activeTypes.Contains(VirtualObjectType.oCItem)))
                return;

            var item = _vmCacheService.TryGetItemData(itemInstance);
            var instanceName = item != null ? _gameStateService.GothicVm.GetSymbolByIndex(item.Index)?.Name : null;
            var wp = _wayNetService.GetWayNetPoint(spawnPoint);

            // Like OpenGothic, an unknown item or spawn point is skipped. The exception aborted the whole world startup
            // script: G2's STARTUP_OLDWORLD stopped half way, the Valley of Mines stayed half empty.
            if (instanceName == null || wp == null)
            {
                var itemText = instanceName == null ? $"no item {itemInstance}" : $"'{instanceName}'";
                var pointText = wp == null ? " - no such waypoint/freepoint" : "";
                Logger.LogWarning($"Wld_InsertItem: {itemText} at '{spawnPoint}'{pointText}. Skipped.", LogCat.Vob);
                return;
            }

            var vob = new Item
            {
                Name = instanceName,
                Position = wp.Position.ToZkVector(),
                Rotation = wp.Rotation.ToZkMatrix(),
                Visual = new VisualMesh(),
                Instance = instanceName
            };

            var container = CreateContainerWithLoader(vob);
            _vobMeshCullingService.AddCullingEntry(container);
            _saveGameService.AddVobToWorld(container.Vob);
            _lastInsertedItems[item.Index] = container;
            GlobalEventDispatcher.WorldItemInserted.Invoke(container.Vob);
        }

        /// <summary>
        /// Like the engine, after Wld_InsertItem the item's instance in the scripts is the item just inserted: G2's dig
        /// spot plays Wld_PlayEffect("spellFX_ItemAusbuddeln", ItSe_GoldPocket25, ...) on the gold it dug up. Null if
        /// none was inserted in this world since it was entered or loaded, or it's gone (picked up).
        /// </summary>
        [CanBeNull]
        public GameObject GetLastInsertedItem(int itemInstanceIndex)
        {
            if (!_lastInsertedItems.TryGetValue(itemInstanceIndex, out var container))
                return null;

            return container.Go != null ? container.Go : null;
        }

        /// <summary>
        /// Wld_RemoveItem: takes the world item of that instance out of the world and the save. Like the engine it's
        /// the one the scripts' instance stands for: the one Wld_InsertItem put there last, else the only one - of
        /// several the one nearest to nearPosition (the hero). Items in a hand or an inventory aren't in the world.
        /// False if there is none (The Chronicles Of Myrtana: Arwid's sword, Gotfried's papers once read).
        /// </summary>
        public bool ExtWldRemoveItem(int itemInstanceIndex, Vector3 nearPosition)
        {
            var instanceName = _gameStateService.GothicVm.GetSymbolByIndex(itemInstanceIndex)?.Name;
            if (instanceName == null)
                return false;

            var candidates = 0;
            if (!_lastInsertedItems.TryGetValue(itemInstanceIndex, out var found) || !IsRemovableWorldItem(found) ||
                !_multiTypeCacheService.VobCache.Contains(found))
            {
                found = null;
                var minDistance = float.MaxValue;
                foreach (var container in _multiTypeCacheService.VobCache)
                {
                    if (container.Vob is not IItem item || !IsRemovableWorldItem(container))
                        continue;
                    var itemName = !string.IsNullOrEmpty(item.Instance) ? item.Instance : item.Name;
                    if (!itemName.EqualsIgnoreCase(instanceName))
                        continue;

                    candidates++;
                    var distance = (container.Go.transform.position - nearPosition).sqrMagnitude;
                    if (distance >= minDistance)
                        continue;
                    minDistance = distance;
                    found = container;
                }
            }

            if (found == null)
            {
                Logger.Log($"Wld_RemoveItem: no {instanceName} in the world - nothing removed.", LogCat.Vob);
                return false;
            }

            Logger.Log($"Wld_RemoveItem: {instanceName} removed" +
                       (candidates > 1 ? $" (the nearest to the hero of {candidates})." : "."), LogCat.Vob);
            _lastInsertedItems.Remove(itemInstanceIndex);
            RemoveWorldItem(found);
            return true;
        }

        private static bool IsRemovableWorldItem(VobContainer container)
        {
            return container?.Go != null && !container.IsHeldByPlayer;
        }

        /// <summary>
        /// Wld_InsertObject(visual, point): a plain mob (oCMOB) with that visual at a waypoint or free point.
        /// </summary>
        public void ExtWldInsertObject(string visual, string spawnPoint)
        {
            var wp = string.IsNullOrEmpty(spawnPoint) ? null : _wayNetService.GetWayNetPoint(spawnPoint);
            if (string.IsNullOrEmpty(visual) || wp == null)
            {
                Logger.LogWarning($"[VobService] Wld_InsertObject({visual}, {spawnPoint}): no visual or no such " +
                                  "point - nothing inserted.", LogCat.Vob);
                return;
            }

            var vob = new MovableObject
            {
                Name = visual,
                Position = wp.Position.ToZkVector(),
                Rotation = wp.Rotation.ToZkMatrix(),
                Visual = new VisualMesh { Name = visual },
                ShowVisual = true
            };

            var container = CreateContainerWithLoader(vob);
            _vobMeshCullingService.AddCullingEntry(container);
            _saveGameService.CurrentWorldData.Vobs.Add(container.Vob);
        }

        [CanBeNull]
        public GameObject GetNearestSlot(GameObject go, Vector3 position)
        {
            var zm = GetSlotParent(go);
            if (zm == null)
                return null;

            // Plain loop instead of LINQ: routine loops call this through Wld_IsMobAvailable very often.
            GameObject nearest = null;
            var nearestSqrDistance = float.MaxValue;
            for (var i = 0; i < zm.childCount; i++)
            {
                var child = zm.GetChild(i);
                if (!child.name.ContainsIgnoreCase("ZS"))
                    continue;

                var sqrDistance = (child.position - position).sqrMagnitude;
                if (sqrDistance >= nearestSqrDistance)
                    continue;

                nearest = child.gameObject;
                nearestSqrDistance = sqrDistance;
            }

            return nearest;
        }

        /// <summary>
        /// Like Gothic, a mob needs a spot to be used from. A mob not built yet counts as usable and is checked on use.
        /// </summary>
        public bool IsMobUsableFrom(VobContainer mob, Vector3 position)
        {
            if (!mob.Go || !mob.Go.TryGetComponent<VobLoader>(out var loader))
            {
                Logger.LogWarning($"Mob {mob.Vob.Name} has no GameObject or VobLoader. Treating it as unusable.",
                    LogCat.Vob);
                return false;
            }

            return !loader.IsLoaded || GetNearestSlot(mob.Go, position) != null;
        }
        
        /// <summary>
        /// When we Lazy Load a VOB, we add their culling information to load them later.
        /// Once Culling fetches the object, we will read this data and call InitVob() later.
        /// </summary>
        private void CreateVobLazily(VobContainer container)
        {
            // Skip disabled features.
            switch (container.Vob.Visual!.Type)
            {
                case VisualType.Decal:
                    // Skip object
                    if (!_configService.Dev.EnableDecalVisuals)
                        return;
                    break;
                case VisualType.ParticleEffect:
                    // Skip object
                    if (!_configService.Dev.EnableParticleEffects)
                        return;
                    break;
            }
            
            // Non-static (dynamic) lights shine at runtime like in the engine, switched off ones stay off. Before they
            // were skipped: the light of a barbecue (BARBQ_SCAV) didn't reach the NPCs around it, Mroczne Tajemnice's
            // abandoned mine (lit only by such AURA lights) was pitch black.
            if (container.Vob.Type == VirtualObjectType.zCVobLight && !((ILight)container.Vob).LightStatic &&
                !((ILight)container.Vob).On)
            {
                return;
            }

            if (container.Vob.Type == VirtualObjectType.zCVobSound ||
                container.Vob.Type == VirtualObjectType.zCVobSoundDaytime)
            {
                _vobSoundCullingService.AddCullingEntry(container);
                return;
            }

            _vobMeshCullingService.AddCullingEntry(container);
        }

        private void AddToMobInteractableList(VobContainer container)
        {
            if (container.Go == null)
                return;

            // Movers, triggers and chests are asked by name (Wld_SendTrigger, Mob_HasItems); ignores other types.
            _gameStateService.RegisterNamedVob(container);
            RegisterUsableMob(container);
        }

        /// <summary>
        /// The mob can be found by AI_UseMob and Wld_IsMobAvailable. Child VOBs register once they're built: the benches
        /// and the arrow table of The Chronicles Of Myrtana's ship are below a mover, the passengers stood next to them.
        /// </summary>
        private void RegisterUsableMob(VobContainer container)
        {
            var type = container.Vob.Type;

            // Beds that are oCMobDoor vobs (G2's Old Camp BEDHIGH_2_OC, also built as beds by VobInitializerDomain) are
            // AI_UseMob mobs like the engine: NPCs never found them for ZS_Sleep and slept standing next to them.
            if (type == VirtualObjectType.oCMobDoor && container.Vob.IsBed())
            {
                Logger.Log($"[VobService] '{container.Vob.Visual?.Name}' is an oCMobDoor bed - usable by NPCs.",
                    LogCat.Vob);
                type = VirtualObjectType.oCMobBed;
            }

            switch (type)
            {
                // case VirtualObjectType.oCMOB: // FIXME - Needed? e.g. IMovableObject
                // Doors too, like the engine: NPCs open them with AI_UseMob(DOOR, 1) (B_MoveMob). The hero opens them
                // by hand (VR hinge).
                case VirtualObjectType.oCMobDoor:
                case VirtualObjectType.oCMobFire:
                case VirtualObjectType.oCMobInter:
                case VirtualObjectType.oCMobBed:
                case VirtualObjectType.oCMobContainer:
                case VirtualObjectType.oCMobSwitch:
                case VirtualObjectType.oCMobWheel:
                    var visualScheme = container.Vob.GetVisualScheme();
                    
                    if (visualScheme.IsNullOrEmpty())
                        return;
                    
                    _gameStateService.VobsInteractable.TryAdd(visualScheme, new());
                    _gameStateService.VobsInteractable[visualScheme!].Add(container);
                    break;
            }
        }

        /// <summary>
        /// Fires a named trigger chain: resolves by mover -> code master -> trigger list -> trigger script
        /// (+ message filter, trigger zone and mover controller of the same name).
        /// Used by Wld_SendTrigger, trigger VOBs and mob-grab targets.
        /// senderName: name of the VOB that initiated the trigger (needed by CodeMaster slave matching).
        /// </summary>
        public void DispatchTrigger(string name, string senderName = "")
        {
            if (string.IsNullOrEmpty(name))
                return;

            // Gothic's engine routes trigger messages through an event manager queue (with optional
            // fireDelay), so a script re-triggering itself is a common timer pattern - it re-fires on
            // a later tick. We dispatch synchronously instead, which turns such a cycle into infinite
            // recursion in a single frame (G2 Renovation's INIT triggers crashed the editor this way).
            // Legit vanilla chains (TriggerList -> movers, chained mover targets) are wide, not deep,
            // so a small depth cap only ever cuts true cycles.
            if (_dispatchTriggerDepth >= _maxDispatchTriggerDepth)
            {
                Logger.LogWarning($"[VobService] DispatchTrigger '{name}' dropped - trigger chain deeper than " +
                                  $"{_maxDispatchTriggerDepth} levels (self-retriggering loop?)", LogCat.Vob);
                return;
            }

            // Only the first message of a chain: the triggers it passes on follow from it on every machine.
            if (_dispatchTriggerDepth == 0)
                GlobalEventDispatcher.VobTriggerSent.Invoke(name, senderName, false);

            _dispatchTriggerDepth++;
            try
            {
                DispatchTriggerInternal(name, senderName);
            }
            finally
            {
                _dispatchTriggerDepth--;
            }
        }

        private void DispatchTriggerInternal(string name, string senderName)
        {
            var isCutsceneCamera = _cutsceneCameraService.Trigger(name);

            if (TryGetMovers(name, out var movers))
            {
                Logger.Log($"[VobService] DispatchTrigger '{name}' -> mover(s) (OnTrigger)", LogCat.Vob);
                foreach (var mover in movers)
                {
                    if (mover?.Go == null || !mover.Go)
                        continue;

                    // Culled movers too: a loop (G2's windmills, started at world start) must not miss it.
                    var adapter = mover.Go.GetComponentInChildren<MoverAdapter>(true);
                    if (adapter != null)
                        adapter.OnTrigger();
                    else if (mover.Vob is IMover { Behavior: MoverBehavior.Loop, IsEnabled: true } loopMover &&
                             !loopMover.IsLoopRunning())
                    {
                        // Not created yet (lazy loading): the mover starts looping when it's created.
                        loopMover.SetLoopRunning(0, 0f);
                        Logger.Log($"[VobService] Loop mover '{name}' triggered before it was created.",
                            LogCat.Vob);
                    }
                }
                return;
            }

            var key = name.ToUpperInvariant();

            if (TryGetTriggerVob(_gameStateService.VobsCodeMaster, key, out var codeMaster))
            {
                Logger.Log($"[VobService] DispatchTrigger '{name}' from '{senderName}' -> CodeMaster", LogCat.Vob);
                codeMaster.Go.GetComponentInChildren<CodeMasterHandler>(true)?.ReceiveTrigger(senderName);
                return;
            }

            if (TryGetTriggerVob(_gameStateService.VobsTriggerList, key, out var triggerList))
            {
                Logger.Log($"[VobService] DispatchTrigger '{name}' -> TriggerList", LogCat.Vob);
                triggerList.Go.GetComponentInChildren<TriggerListHandler>(true)?.Trigger();
                return;
            }

            // TriggerScript, MessageFilter, TriggerZone and MoverController can share a name - all of them react.
            var isDispatched = isCutsceneCamera;

            if (TryGetTriggerVob(_gameStateService.VobsTriggerScript, key, out var triggerScript))
            {
                Logger.Log($"[VobService] DispatchTrigger '{name}' -> TriggerScript", LogCat.Vob);
                triggerScript.Go.GetComponentInChildren<TriggerScriptHandler>(true)?.Trigger();
                isDispatched = true;
            }

            if (TryGetTriggerVob(_gameStateService.VobsMessageFilter, key, out var messageFilter))
            {
                Logger.Log($"[VobService] DispatchTrigger '{name}' -> MessageFilter", LogCat.Vob);
                messageFilter.Go.GetComponentInChildren<MessageFilterHandler>(true)?.Trigger();
                isDispatched = true;
            }

            if (TryGetTriggerVob(_gameStateService.VobsTrigger, key, out var triggerZone))
            {
                Logger.Log($"[VobService] DispatchTrigger '{name}' -> TriggerZone (OnTrigger)", LogCat.Vob);
                triggerZone.Go.GetComponentInChildren<TriggerZoneHandler>(true)?.ReceiveTrigger();
                isDispatched = true;
            }

            if (TryGetTriggerVob(_gameStateService.VobsMoverController, key, out var moverController))
            {
                Logger.Log($"[VobService] DispatchTrigger '{name}' -> MoverController", LogCat.Vob);
                moverController.Go.GetComponentInChildren<MoverControllerHandler>(true)?.Trigger();
                isDispatched = true;
            }

            if (!isDispatched)
                Logger.LogWarning($"[VobService] DispatchTrigger: no mover or trigger VOB named '{name}'", LogCat.Vob);
        }

        /// <summary>
        /// Fires an untrigger event to the named VOB: trigger-controlled movers close, a CodeMaster can reset its
        /// sequence, a MessageFilter runs its OnUntrigger action.
        /// senderName: VOB that sent the untrigger (for CodeMaster slave matching).
        /// </summary>
        public void DispatchUntrigger(string name, string senderName = "")
        {
            if (string.IsNullOrEmpty(name))
                return;

            var isCutsceneCamera = _cutsceneCameraService.Untrigger(name);
            if (_dispatchTriggerDepth == 0)
                GlobalEventDispatcher.VobTriggerSent.Invoke(name, senderName, true);

            if (TryGetMovers(name, out var movers))
            {
                Logger.Log($"[VobService] DispatchUntrigger '{name}' -> mover(s) (OnUntrigger)", LogCat.Vob);
                foreach (var mover in movers)
                {
                    if (mover?.Go == null || !mover.Go)
                        continue;
                    mover.Go.GetComponentInChildren<MoverAdapter>()?.OnUntrigger();
                }
                return;
            }

            var key = name.ToUpperInvariant();

            if (TryGetTriggerVob(_gameStateService.VobsCodeMaster, key, out var codeMaster))
            {
                Logger.Log($"[VobService] DispatchUntrigger '{name}' from '{senderName}' -> CodeMaster", LogCat.Vob);
                codeMaster.Go.GetComponentInChildren<CodeMasterHandler>(true)?.ReceiveUntrigger(senderName);
                return;
            }

            if (TryGetTriggerVob(_gameStateService.VobsMessageFilter, key, out var messageFilter))
            {
                Logger.Log($"[VobService] DispatchUntrigger '{name}' -> MessageFilter", LogCat.Vob);
                messageFilter.Go.GetComponentInChildren<MessageFilterHandler>(true)?.Untrigger();
                return;
            }

            if (!isCutsceneCamera)
                Logger.LogWarning($"[VobService] DispatchUntrigger: '{name}' - no handler found", LogCat.Vob);
        }

        /// <summary>
        /// A message filter's Enable, Disable or Toggle: like the engine (OpenGothic AbstractTrigger, T_Enable/
        /// T_Disable/T_ToggleEnable) the named triggers, trigger lists, trigger scripts and movers are switched on or
        /// off - a disabled one ignores triggers and untriggers. Stored in the VOB's own enabled flag, which Gothic's
        /// save keeps. Found comparing with BoroBongo's branch.
        /// </summary>
        public void DispatchEnable(string name, MessageFilterAction action)
        {
            if (string.IsNullOrEmpty(name))
                return;

            var targets = new List<VobContainer>();
            if (TryGetMovers(name, out var movers))
                targets.AddRange(movers);

            var key = name.ToUpper();
            foreach (var registry in new[]
                     {
                         _gameStateService.VobsTrigger, _gameStateService.VobsTriggerList,
                         _gameStateService.VobsTriggerScript
                     })
            {
                if (registry.TryGetValue(key, out var container))
                    targets.Add(container);
            }

            foreach (var target in targets)
            {
                if (target?.Vob is not ITrigger trigger)
                    continue;

                trigger.IsEnabled = action switch
                {
                    MessageFilterAction.Enable => true,
                    MessageFilterAction.Disable => false,
                    _ => !trigger.IsEnabled
                };
                Logger.Log($"[VobService] {action} '{name}' -> {(trigger.IsEnabled ? "enabled" : "disabled")}",
                    LogCat.Vob);
            }

            if (targets.Count == 0)
                Logger.LogWarning($"[VobService] {action} '{name}': no trigger or mover of that name", LogCat.Vob);
        }

        private static bool TryGetTriggerVob(Dictionary<string, VobContainer> registry, string key,
            out VobContainer container)
        {
            return registry.TryGetValue(key, out container) && container?.Go != null && container.Go;
        }

        /// <summary>
        /// All movers with this name (copy-pasted movers share one, and a trigger moves all of them).
        /// Mob and trigger targets can carry a "//" path prefix or miss the ".3DS" suffix of mesh movers.
        /// </summary>
        public bool TryGetMovers(string name, out List<VobContainer> containers)
        {
            if (string.IsNullOrEmpty(name))
            {
                containers = null;
                return false;
            }

            var start = 0;
            while (start < name.Length && !char.IsLetterOrDigit(name[start]))
                start++;
            var key = name.Substring(start).ToUpperInvariant();
            if (_gameStateService.VobsMover.TryGetValue(key, out containers))
                return true;
            return _gameStateService.VobsMover.TryGetValue(key + ".3DS", out containers);
        }
        /// <summary>
        /// Removes a VobContainer from the world cache without destroying its GameObject.
        /// Use when the player physically takes a world item (GO stays alive in VR hands).
        /// </summary>
        public void UntrackVobFromCache(VobContainer container)
        {
            // Out of the world's VOB list in any case: an item taken out of the backpack isn't in the cache any more,
            // put back in it stayed in the save's world list too (saved twice).
            _saveGameService.CurrentWorldData.Vobs.Remove(container.Vob);
            if (_multiTypeCacheService.VobCache.Remove(container))
                Logger.Log($"[VobService] UntrackVobFromCache: '{container.Vob.Name}' removed from cache", LogCat.Vob);
        }

        /// <summary>
        /// Removes exactly this world item (cache + save data) and destroys its GameObject.
        /// Callers must pass the container they validated themselves - re-searching by name here could pick
        /// another copy of the item (e.g., the one in the player's hand).
        /// </summary>
        public void RemoveWorldItem(VobContainer container)
        {
            Logger.Log($"[VobService] RemoveWorldItem: destroying '{container.Vob.Name}' GO", LogCat.Vob);
            _vobMeshCullingService.RemoveCullingEntry(container);
            _multiTypeCacheService.VobCache.Remove(container);
            _saveGameService.CurrentWorldData.Vobs.Remove(container.Vob);
            Object.Destroy(container.Go);
        }

        /// <summary>
        /// Spawns an item VOB at a given world position with physics — used for weapon drops on NPC death/knockout.
        /// </summary>
        public VobContainer DropItemAtPosition(int symbolIndex, Vector3 worldPosition)
        {
            var activeTypes = _configService.Dev.SpawnVOBTypes.Value;
            if (!_configService.Dev.EnableVOBs || (!activeTypes.IsEmpty() && activeTypes.Contains(VirtualObjectType.oCItem)))
                return null;

            var sym = _gameStateService.GothicVm.GetSymbolByIndex(symbolIndex);
            if (sym == null)
            {
                Logger.LogWarning($"[VobService] DropItemAtPosition: no symbol at index {symbolIndex}", LogCat.Vob);
                return null;
            }

            Logger.Log($"[VobService] DropItemAtPosition: '{sym.Name}' at {worldPosition}", LogCat.Vob);

            var vob = new Item
            {
                Name = sym.Name,
                Position = worldPosition.ToZkVector(),
                Rotation = Quaternion.identity.ToZkMatrix(),
                Visual = new VisualMesh(),
                Instance = sym.Name
            };

            var container = CreateContainerWithLoader(vob);
            CreateVobNow(container);
            // It's a regular world item from now on. Without a culling entry, grabbing it logs
            // "Couldn't find object in Culling list" and its position updates aren't tracked.
            _vobMeshCullingService.AddCullingEntry(container);
            _saveGameService.CurrentWorldData.Vobs.Add(container.Vob);

            // It falls and lies on the item mesh's own colliders. No collider here: the Rigidbody is on the item below
            // this loader, the loader stays where it was dropped - a box on it was an invisible obstacle for held weapons
            // there, long after the item was picked up.
            // Do NOT add a second Rigidbody either, the oCItem prefab has one (kinematic by default): one on the loader
            // would be found first (GetComponentInChildren) and break the hit detection of weapons picked up from the
            // ground.
            if (container.Go != null)
            {
                var rb = container.Go.GetComponentInChildren<Rigidbody>();
                if (rb != null && !rb.GetComponentsInChildren<Collider>().Any(c => !c.isTrigger))
                {
                    // A mod's item without a usable mesh: nothing to lie on, it would fall through the world forever.
                    Logger.LogWarning($"[VobService] '{sym.Name}' has no collider - it stays where it was dropped.",
                        LogCat.Vob);
                }
                else if (rb != null)
                {
                    rb.isKinematic = false;
                    rb.mass = 1f;
                    rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                }
            }

            return container;
        }

        /// <summary>
        /// Finds the nearest item lying in the world (IsItemLyingInWorld) for a given item symbol within maxDist
        /// meters. Uses the actual GO position (physics may have moved it).
        /// </summary>
        public VobContainer FindNearbyWorldItemContainer(string instanceName, Vector3 nearPosition, float maxDist = 5f)
        {
            VobContainer nearest = null;
            var minDist = maxDist;

            foreach (var container in _multiTypeCacheService.VobCache)
            {
                if (container.Vob is not IItem vobItem) continue;
                if (container.Go == null) continue;

                var itemSym = !string.IsNullOrEmpty(vobItem.Instance) ? vobItem.Instance : vobItem.Name;
                if (!string.Equals(itemSym, instanceName, StringComparison.OrdinalIgnoreCase)) continue;

                var dist = Vector3.Distance(container.Go.transform.position, nearPosition);
                if (dist >= minDist) continue;
                if (!IsItemLyingInWorld(container)) continue;

                minDist = dist;
                nearest = container;
            }

            return nearest;
        }

        /// <summary>
        /// The one rule which items NPCs may detect and take (Wld_DetectItem, AI_TakeItem): an item lying in the world.
        /// Not the hero's - in his hand or holster (IsOwnedByPlayer) - and not one made from an inventory
        /// (IsMadeFromInventory: VR backpack page, favorites ring, a chest's, corpse's or trader's page) unless it was
        /// dropped into the world's VOB list since. In Gothic, an inventory item isn't in the world at all.
        /// Check it after the cheap distance filter: it searches the world list and logs skipped items.
        /// </summary>
        public bool IsItemLyingInWorld(VobContainer container)
        {
            if (container?.Go == null || container.Vob is not IItem)
                return false;

            string reason = null;
            if (container.IsOwnedByPlayer)
                reason = "the hero holds or carries it";
            else if (container.IsMadeFromInventory && !_saveGameService.CurrentWorldData.Vobs.Contains(container.Vob))
                reason = "made from an inventory (hero's backpack, favorites ring, chest, loot, trade), not dropped";

            if (reason == null)
                return true;

            // Rate-limited: a page of the hero's backpack next to an NPC would log on every Wld_DetectItem.
            if (Time.time >= _nextItemNotInWorldLogTime)
            {
                _nextItemNotInWorldLogTime = Time.time + _itemNotInWorldLogInterval;
                Logger.Log($"[VobService] NPCs skip '{container.Vob.Name}': {reason}.", LogCat.Npc);
            }
            return false;
        }

        /// <summary>
        /// The nearest slot not taken by another NPC.
        /// </summary>
        [CanBeNull]
        public GameObject GetNearestFreeSlot(VobContainer mob, Vector3 position, NpcContainer user)
        {
            var taken = GetOtherMobUsers(mob, user)
                .Select(i => i.PrefabProps.CurrentInteractableSlot)
                .Where(i => i != null)
                .ToHashSet();

            return GetSlots(mob.Go)
                .Where(i => !taken.Contains(i))
                .OrderBy(i => Vector3.Distance(i.transform.position, position))
                .FirstOrDefault();
        }

        public bool TryGetMover(string name, out VobContainer container)
        {
            if (!TryGetMovers(name, out var list) || list.Count == 0)
            {
                container = null;
                return false;
            }
            container = list[0];
            return true;
        }

        /// <summary>
        /// Other NPCs using this mob (in one of its states) or walking to it - a reservation left by an interrupted
        /// walk doesn't block it.
        /// </summary>
        public IEnumerable<NpcContainer> GetOtherMobUsers(VobContainer mob, NpcContainer user)
        {
            return _multiTypeCacheService.NpcCache.Where(i =>
                i != null && i != user && i.PrefabProps != null && i.PrefabProps.CurrentInteractable == mob &&
                (i.Props.CurrentInteractableStateId >= 0 ||
                 i.Props.CurrentAction is Gothic.Core.Domain.Npc.Actions.AnimationActions.UseMob));
        }

        /// <summary>
        /// A living NPC other than except uses this mob right now or walks to it (GetOtherMobUsers) - "busy" for a
        /// mob the hero takes hold of (a VR water pipe). Not MobState: above 0 it also means switched or open (levers,
        /// lids), and a state saved while an NPC used the mob comes back with a load without that NPC at it.
        /// </summary>
        public bool IsUsedByOtherNpc(VobContainer mob, NpcContainer except)
        {
            return mob != null && GetOtherMobUsers(mob, except).Any(i => !i.Props.IsDead);
        }

        private int GetSlotCount(VobContainer mob)
        {
            var slots = GetSlots(mob.Go);
            // Not loaded yet or no slot objects: one user, like a mob with a single position.
            return slots.Count > 0 ? slots.Count : 1;
        }

        private List<GameObject> GetSlots([CanBeNull] GameObject go)
        {
            var zm = GetSlotParent(go);
            if (zm == null)
                return new List<GameObject>();
            var slots = zm.gameObject.GetAllDirectChildren()
                .Where(i => i.name.ContainsIgnoreCase("ZS"))
                .ToList();
            if (slots.Count > 0)
                return slots;

            // A model whose slots hang deeper (a door's ZS_POS0_FRONT/_BACK next to its leaf): any ZS_ node below it.
            return go.GetComponentsInChildren<Transform>(true)
                .Where(i => i.name.StartsWithIgnoreCase("ZS_"))
                .Select(i => i.gameObject)
                .ToList();
        }

        /// <summary>
        /// The object whose children are the mob's slots (ZS_*): VobLoader > mob > model. A child VOB has its VobLoader on
        /// the mob itself - one level less.
        /// </summary>
        [CanBeNull]
        private static Transform GetSlotParent([CanBeNull] GameObject go)
        {
            if (go == null || go.transform.childCount == 0)
                return null;

            var first = go.transform.GetChild(0);
            for (var i = 0; i < first.childCount; i++)
            {
                if (first.GetChild(i).name.StartsWithIgnoreCase("ZS"))
                    return first;
            }

            return first.childCount > 0 ? first.GetChild(0) : null;
        }
    }
}
