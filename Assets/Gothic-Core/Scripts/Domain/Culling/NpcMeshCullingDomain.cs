using System;
using System.Collections.Generic;
using Gothic.Core.Adapters.Npc;
using Gothic.Core.Creator;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Extensions;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Culling
{
    public class NpcMeshCullingDomain : AbstractCullingDomain
    {
        [Inject] private readonly WayNetService _wayNetService;


        // Real-world sized sphere around an NPC. The culling distance itself is handled via BoundingDistances.
        private const float _npcSphereRadius = 1f;
        private const int _initialCapacity = 256;

        // Shared by reference with the CullingGroup. Grows by doubling. The used entry amount is communicated
        // via SetBoundingSphereCount() - i.e. add/remove won't allocate a new array each time.
        private BoundingSphere[] _spheres = new BoundingSphere[_initialCapacity];
        private NpcLoader[] _loaders = new NpcLoader[_initialCapacity];
        private ObjectState[] _states = new ObjectState[_initialCapacity];
        private int _count;

        private readonly Dictionary<NpcInstance, int> _indexByInstance = new();

        // The camera counts as arrived at the hero's world entry within this distance (m, seen from above): the VR head
        // stands somewhere in the play area around the rig.
        private const float _heroArrivedDistance = 5f;
        // Frames the culling waits for the camera at most - a world entered without moving the camera still starts.
        private const int _maxStartWaitFrames = 60;

        /// <summary>
        /// Where the hero enters the current world: WorldScene places him there before WorldSceneLoaded, but the VR
        /// rig's teleport lands a frame later (NpcMeshCullingService.SetHeroWorldEntry).
        /// </summary>
        public Vector3? HeroWorldEntry { get; set; }

        // PostWorldCreate ran, the camera isn't at the hero's world entry yet (TryStart).
        private bool _isStartPending;
        private int _startWaitFrames;

        // Indices of NPCs currently in visible range. The loader itself is resolved via _loaders[index],
        // so a set of indices is the single source of truth (no parallel index->loader map to keep in sync).
        private readonly HashSet<int> _visibleNpcs = new();


        public override void PreWorldCreate()
        {
            base.PreWorldCreate();

            _spheres = new BoundingSphere[_initialCapacity];
            _loaders = new NpcLoader[_initialCapacity];
            _states = new ObjectState[_initialCapacity];
            _count = 0;
            _indexByInstance.Clear();
            _visibleNpcs.Clear();
            _isStartPending = false;
        }

        public void AddCullingEntry(GameObject go)
        {
            var loader = go.GetComponent<NpcLoader>();
            if (loader == null)
            {
                Logger.LogError($"Can't add >{go.name}< to NPC culling as it has no NpcLoader component.", LogCat.Npc);
                return;
            }

            if (_count == _spheres.Length)
            {
                Array.Resize(ref _spheres, _count * 2);
                Array.Resize(ref _loaders, _count * 2);
                Array.Resize(ref _states, _count * 2);

                if (CurrentState == State.WorldLoaded)
                    CullingGroup.SetBoundingSpheres(_spheres);
            }

            var index = _count++;
            _spheres[index] = new BoundingSphere(go.transform.position, _npcSphereRadius);
            _loaders[index] = loader;
            _states[index] = ObjectState.Unknown;
            _indexByInstance[loader.Npc] = index;

            // NPCs spawned at runtime (e.g. summoned monsters) are added after the world finished loading.
            if (CurrentState == State.WorldLoaded && !_isStartPending)
            {
                CullingGroup.SetBoundingSphereCount(_count);
                ApplyStateByDistance(index);
            }
        }

        /// <summary>
        /// Wld_RemoveNpc: the NPC leaves the culling - its slot is filled with the last entry (no array reallocation).
        /// Returns the NPC's lazy-load root (null if it had no culling entry).
        /// </summary>
        public UnityEngine.GameObject RemoveCullingEntry(NpcInstance npc)
        {
            if (npc == null || !_indexByInstance.TryGetValue(npc, out var index))
                return null;

            var loader = _loaders[index];

            var last = _count - 1;
            var wasVisible = _visibleNpcs.Remove(index);
            if (index != last)
            {
                _spheres[index] = _spheres[last];
                _loaders[index] = _loaders[last];
                _states[index] = _states[last];
                _indexByInstance[_loaders[index].Npc] = index;
                if (_visibleNpcs.Remove(last))
                    _visibleNpcs.Add(index);
            }

            _loaders[last] = null;
            _indexByInstance.Remove(npc);
            _count--;
            if (CurrentState == State.WorldLoaded)
                CullingGroup.SetBoundingSphereCount(_count);

            Logger.Log($"[NpcCulling] Removed '{npc.GetName(NpcNameSlot.Slot0)}' (was visible: {wasVisible}).",
                LogCat.Npc);
            return loader != null ? loader.gameObject : null;
        }

        /// <summary>
        /// Set main camera once world is loaded fully. Doesn't work at loading time as we change scenes etc.
        /// </summary>
        public override void PostWorldCreate()
        {
            base.PostWorldCreate();

            _isStartPending = true;
            _startWaitFrames = 0;
            TryStart();
        }

        /// <summary>
        /// The culling starts once the camera stands at the hero's world entry: WorldScene places him before
        /// WorldSceneLoaded, but the VR rig's teleport lands a frame or more later. Measured from the camera before
        /// that - the first check here and the CullingGroup's own first events - every NPC of a save counted as far
        /// and moved to its routine's waypoint: Bartok guiding the hero to the hunt stood at its end, said "we're
        /// there" and went home. Called again every frame (Update) until the camera arrived.
        /// </summary>
        private void TryStart()
        {
            var entry = HeroWorldEntry;
            if (entry.HasValue && !IsNearFromAbove(ReferencePoint.position, entry.Value))
            {
                if (++_startWaitFrames < _maxStartWaitFrames)
                    return;

                Logger.LogWarning($"[NpcCulling] The camera didn't reach the hero's world entry {entry.Value} within " +
                                  $"{_maxStartWaitFrames} frames - the culling starts from where it is.", LogCat.Npc);
            }

            _isStartPending = false;
            if (ConfigService.Dev.EnableNpcMeshCulling)
            {
                var cullingDistance = ConfigService.Dev.NpcCullingDistance;

                CullingGroup.SetBoundingSpheres(_spheres);
                CullingGroup.SetBoundingSphereCount(_count);
                CullingGroup.SetBoundingDistances(new[] { cullingDistance, cullingDistance * HysteresisFactor });
                CullingGroup.onStateChanged = VisibilityChanged;
            }

            // Apply the initial state for all NPCs ourselves, as CullingGroup events aren't reliable for
            // spheres which start inside the first distance band. Also handles disabled NPC culling (all visible).
            for (var i = 0; i < _count; i++)
            {
                ApplyStateByDistance(i);
            }
        }

        private static bool IsNearFromAbove(Vector3 a, Vector3 b)
        {
            return new Vector2(a.x - b.x, a.z - b.z).sqrMagnitude <= _heroArrivedDistance * _heroArrivedDistance;
        }

        /// <summary>
        /// Band 0 - [0...cullingDistance)         - NPC is enabled.
        /// Band 1 - [cullingDistance...*1.15)     - Hysteresis zone: NPC keeps its current state to avoid border flickering.
        /// Band 2 - [cullingDistance*1.15...inf)  - NPC is disabled.
        /// </summary>
        protected override void VisibilityChanged(CullingGroupEvent evt)
        {
            if (evt.currentDistance == 0)
                SetNpcState(evt.index, true);
            else if (evt.currentDistance >= 2)
                SetNpcState(evt.index, false);
        }

        private void ApplyStateByDistance(int index)
        {
            if (!ConfigService.Dev.EnableNpcMeshCulling)
            {
                SetNpcState(index, true);
                return;
            }

            var distance = Vector3.Distance(ReferencePoint.position, _spheres[index].position) - _spheres[index].radius;
            SetNpcState(index, distance < ConfigService.Dev.NpcCullingDistance);
        }

        private void SetNpcState(int index, bool isInVisibleRange)
        {
            var desiredState = isInVisibleRange ? ObjectState.Enabled : ObjectState.Disabled;
            if (_states[index] == desiredState)
                return;

            _states[index] = desiredState;

            var loader = _loaders[index];
            var npcData = loader.Container;

            if (!isInVisibleRange && loader.IsLoaded)
            {
                npcData.PrefabProps?.AnimationSystem.StopAllAnimations();
            }

            loader.gameObject.SetActive(isInVisibleRange);

            GlobalEventDispatcher.NpcMeshCullingChanged.Invoke(npcData, loader, isInVisibleRange, true);

            // Alter position tracking of NPC
            if (isInVisibleRange)
            {
                _visibleNpcs.Add(index);
            }
            // When an NPC gets invisible, we need to check for their next respawn from their scheduled routine position.
            else
            {
                npcData.PrefabProps?.AiHandler?.DisableNpc();
                MoveToRoutineWayPoint(index, npcData);
                _visibleNpcs.Remove(index);
            }
        }

        /// <summary>
        /// Called when the time-based routine of an NPC changed. Culled NPCs move their culling sphere
        /// (and lazy-loading GO) to the new scheduled waypoint, so that the world progresses while not looking.
        /// Visible NPCs walk to their new routine spot on their own.
        /// </summary>
        public void OnNpcRoutineChanged(NpcContainer npcData)
        {
            // Before the culling started, its first check places the culled NPCs at their (new) routine's waypoint.
            if (_isStartPending || !_indexByInstance.TryGetValue(npcData.Instance, out var index))
                return;

            if (_states[index] == ObjectState.Enabled)
                return;

            MoveToRoutineWayPoint(index, npcData);
        }

        /// <summary>
        /// The NPC is in visible range (not culled), its AI runs.
        /// </summary>
        public bool IsAwake(NpcContainer npcData)
        {
            return _indexByInstance.TryGetValue(npcData.Instance, out var index) &&
                   _states[index] == ObjectState.Enabled;
        }

        /// <summary>
        /// While culled, the next visibility check needs to happen at the position where the routine schedule
        /// expects the NPC - not where it was culled out.
        /// </summary>
        private void MoveToRoutineWayPoint(int index, NpcContainer npcData)
        {
            var props = npcData.Props;

            // Corpses stay where they are.
            if (props == null || props.IsDead)
                return;

            if (props.RoutineCurrent == null)
                return;

            var wayNetPoint = _wayNetService.GetWayNetPoint(props.RoutineCurrent.Waypoint);
            if (wayNetPoint == null)
                return;

            _spheres[index].position = wayNetPoint.Position;

            // InitNpc() of a not-yet-loaded NPC spawns at this GO's position, so keep it in sync with the sphere.
            // An already-loaded NPC must NOT have its live transform moved here: it would teleport the visible
            // mesh to the routine waypoint mid-walk. Loaded NPCs are repositioned on re-enable via ReEnableNpc().
            if (!_loaders[index].IsLoaded)
                _loaders[index].transform.position = wayNetPoint.Position;
        }

        /// <summary>
        /// Fills result with the NPCs that are awake (in visible range). Allocation-free for lookups on every
        /// perception tick: the caller keeps the list.
        /// </summary>
        public void CollectAwakeNpcs(List<NpcContainer> result)
        {
            result.Clear();
            foreach (var index in _visibleNpcs)
                result.Add(_loaders[index].Container);
        }

        /// <summary>
        /// Each frame, we update the visible NPCs' current position.
        /// </summary>
        public void Update()
        {
            if (_isStartPending)
            {
                TryStart();
                return;
            }

            foreach (var index in _visibleNpcs)
            {
                var rootTransform = _loaders[index].transform;

                // NpcLoader.NPCRoot is only updated after a walking animation's loop is done.
                // child[0] == NPCRoot/BIP01 -> We need to fetch this one as it's the walking animation root which updates every frame.
                if (rootTransform.childCount > 0)
                {
                    var child = rootTransform.GetChild(0);
                    // It might be, that the NPC is not yet initialized. Therefore wait until the GO structure is fully loaded.
                    if (child.childCount > 0)
                    {
                        _spheres[index].position = child.GetChild(0).position;
                    }
                }
            }
        }

        public void UpdateVobPositionOfVisibleNpcs()
        {
            foreach (var index in _visibleNpcs)
            {
                var container = _loaders[index].Container;

                container.Vob.Position = container.PrefabProps.Bip01.position.ToZkVector();
                container.Vob.Rotation = container.PrefabProps.Bip01.rotation.ToZkMatrix();
            }
        }

        /// <summary>
        /// Sync the position of every NPC of the world into its VOB (save games, leaving a world).
        /// The root of a visible NPC follows walking animations only after their loop is done. BIP01 is up to date,
        /// but at hip height. We therefore combine both.
        /// </summary>
        public void UpdateVobPositionOfAllNpcs()
        {
            for (var i = 0; i < _count; i++)
            {
                var loader = _loaders[i];
                var container = loader == null ? null : loader.Container;
                if (container?.Vob == null)
                    continue;

                // A built NPC is its body ("Root" below the loader) - the loader itself goes to the world's origin once
                // the body is built. Read from the loader, every NPC around was saved at height 0 (knocked out bodies
                // came back floating) and the others at the origin (back at their routine's spot after loading).
                var root = container.Go != null ? container.Go.transform : loader.transform;
                var position = root.position;
                var bip01 = container.PrefabProps == null ? null : container.PrefabProps.Bip01;
                if (_visibleNpcs.Contains(i) && bip01 != null)
                    position = new Vector3(bip01.position.x, position.y, bip01.position.z);

                container.Vob.Position = position.ToZkVector();
                container.Vob.Rotation = root.rotation.ToZkMatrix();
            }
        }

        public List<NpcContainer> GetVisibleNpcs()
        {
            var visibleNpcs = new List<NpcContainer>(_visibleNpcs.Count);
            foreach (var index in _visibleNpcs)
            {
                visibleNpcs.Add(_loaders[index].Container);
            }

            return visibleNpcs;
        }
    }
}
