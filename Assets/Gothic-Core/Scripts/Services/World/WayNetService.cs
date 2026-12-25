using System;
using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Const;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Caches;
using Gothic.Core.Models.Config;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vob.WayNet;
using Gothic.Core.Models.WayNet;
using Gothic.Core.Services;
using Gothic.Core.Services.Caches;
using JetBrains.Annotations;
using Reflex.Attributes;
using UnityEngine;
using ZenKit;
using Logger = Gothic.Core.Logging.Logger;
using Material = UnityEngine.Material;
using Mesh = UnityEngine.Mesh;
using WayPoint = Gothic.Core.Models.Vob.WayNet.WayPoint;

namespace Gothic.Core.Creator
{
    public class WayNetService
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly ResourceCacheService _resourceCacheService;
        [Inject] private readonly Gothic.Core.Services.Config.ConfigService _wayNetConfigService;

        // Reused by FindFastestPath() (main thread only).
        private readonly List<(double Distance, DijkstraWaypoint Waypoint)> _openWaypoints = new();
        private readonly Dictionary<DijkstraWaypoint, DijkstraWaypoint> _previousWaypoints = new();
        private readonly HashSet<DijkstraWaypoint> _visitedWaypoints = new();

        // GetWayNetPoint() finds a point by its name in any case. A scan over all points cost up to 0.5 ms per call in
        // The Chronicles of Myrtana (a Gothic 2 mod: 18000 waypoints, 6000 free points), several thousand calls while
        // its NPCs were placed. Like the scan, the first point of a name (in any case) wins.
        private readonly Dictionary<string, WayPoint> _wayPointsIgnoreCase = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, FreePoint> _freePointsIgnoreCase = new(StringComparer.OrdinalIgnoreCase);
        private int _wayPointsIndexed = -1;
        private int _freePointsIndexed = -1;

        public void Create(DeveloperConfig config, WorldContainer world)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var waynetObj = new GameObject("WayNet");

            SetWayPointCache(world.WayNet);
            // The points of the new world: the indexes are filled anew at the next lookup (free points: once the
            // world's VOBs added theirs).
            _wayPointsIndexed = -1;
            _freePointsIndexed = -1;
            watch.LogAndRestart($"WayNet: {_gameStateService.WayPoints.Count} waypoints cached");
            CreateWaypoints(waynetObj, world, config.ShowWayPoints);
            watch.LogAndRestart("WayNet: waypoint GameObjects created");
            CreateDijkstraWaypoints(world.WayNet);
            watch.LogAndRestart($"WayNet: {world.WayNet.Edges.Count} edges for the path finding");
            CreateWaypointEdges(waynetObj, world, config.ShowWayEdges);
        }

        private void SetWayPointCache(IWayNet wayNet)
        {
            _gameStateService.WayPoints.Clear();

            // The free points of the previous world (or of the same world before a load) go too: the world's VOBs add
            // them right after (VobInitializerDomain keeps the first of two with the same name). Kept, a point an NPC
            // still held when the world was left stayed locked forever - loading the same save twice, Maik (The
            // Chronicles of Myrtana, a Gothic 2 mod) didn't find his lean point any more.
            if (_gameStateService.FreePoints.Count > 0)
                Logger.Log($"[WayNet] {_gameStateService.FreePoints.Count} free points of the previous world " +
                           "cleared.", LogCat.Loading);
            _gameStateService.FreePoints.Clear();

            foreach (var wp in wayNet.Points)
            {
                _gameStateService.WayPoints.Add(wp.Name, new WayPoint
                {
                    Name = wp.Name,
                    Position = wp.Position.ToUnityVector(),
                    Direction = wp.Direction.ToUnityVector()
                });
            }
        }

        private void CreateDijkstraWaypoints(IWayNet wayNet)
        {
            CreateDijkstraWaypointEntries(wayNet);
            AttachWaypointPositionToDijkstraEntries();
            CalculateDijkstraNeighbourDistances();
        }

        private void CreateDijkstraWaypointEntries(IWayNet wayNet)
        {
            Dictionary<string, DijkstraWaypoint> dijkstraWaypoints = new();
            var wayEdges = wayNet.Edges;
            var wayPoints = wayNet.Points;

            // Using LINQ to transform wayEdges into DijkstraWaypoints.
            dijkstraWaypoints = wayEdges.SelectMany(edge => new[]
                {
                    // For each edge, create two entries: one for each direction of the edge.
                    // 'a' is the source waypoint, 'b' is the destination waypoint.
                    new { a = edge.A, b = edge.B },
                    new { a = edge.B, b = edge.A }
                })
                .GroupBy(x => x.a.Name) // Group the entries by the name of the source waypoint.
                .ToDictionary(g => g.Key, g =>
                    new DijkstraWaypoint(g.Key) // Transform each group into a DijkstraWaypoint.
                    {
                        // The neighbors of the DijkstraWaypoint are the names of the destination waypoints in the group.
                        Neighbors = g.Select(x => x.b.Name).ToList()
                    });

            _gameStateService.DijkstraWaypoints = dijkstraWaypoints;
        }

        private void AttachWaypointPositionToDijkstraEntries()
        {
            // A lookup by key: the scan per waypoint (First) took 9-13 s in The Chronicles of Myrtana's 18000 waypoints.
            foreach (var waypoint in _gameStateService.DijkstraWaypoints)
            {
                if (!_gameStateService.WayPoints.TryGetValue(waypoint.Key, out var wayPoint))
                    throw new InvalidOperationException($"Way edge point {waypoint.Key} isn't a waypoint.");
                waypoint.Value.Position = wayPoint.Position;
            }
        }

        /// <summary>
        /// Needed for future calculations.
        /// </summary>
        private void CalculateDijkstraNeighbourDistances()
        {
            foreach (var waypoint in _gameStateService.DijkstraWaypoints.Values)
            {
                foreach (var neighbour in waypoint.Neighbors)
                {
                    if (waypoint.DistanceToNeighbors.ContainsKey(neighbour))
                    {
                        continue;
                    }

                    waypoint.DistanceToNeighbors.Add(neighbour,
                        Vector3.Distance(waypoint.Position, _gameStateService.DijkstraWaypoints[neighbour].Position));
                }
            }
        }

        private void CreateWaypoints(GameObject parent, WorldContainer world, bool debugDraw)
        {
            var waypointsObj = new GameObject("WayPoints");
            waypointsObj.SetParent(parent);

            foreach (var waypoint in world.WayNet.Points)
            {
                var wpObject = _resourceCacheService.TryGetPrefabObject(PrefabType.WayPoint)!;

                if (debugDraw)
                {
                    var rend = wpObject.AddComponent<MeshRenderer>();
                    var filter = wpObject.AddComponent<MeshFilter>();
                    filter.sharedMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
                    rend.sharedMaterial = Constants.DebugMaterial;
                }

                wpObject.name = waypoint.Name;
                wpObject.transform.position = waypoint.Position.ToUnityVector();

                wpObject.SetParent(waypointsObj);
            }
        }

        private void CreateWaypointEdges(GameObject parent, WorldContainer world, bool debugDraw)
        {
            var waypointEdgesObj = new GameObject("WayPointEdges");
            waypointEdgesObj.SetParent(parent);

            if (!debugDraw)
            {
                return;
            }

            foreach (var edge in world.WayNet.Edges)
            {
                var startPos = edge.A.Position.ToUnityVector();
                var endPos = edge.B.Position.ToUnityVector();
                var lineObj = new GameObject();

                lineObj.AddComponent<LineRenderer>();
                var lr = lineObj.GetComponent<LineRenderer>();
                lr.material = new Material(Constants.ShaderStandard);
                lr.startWidth = 0.1f;
                lr.endWidth = 0.1f;
                lr.SetPosition(0, startPos);
                lr.SetPosition(1, endPos);

                lineObj.name = $"{edge.A.Name}->{edge.B.Name}";
                lineObj.transform.position = startPos;
                lineObj.transform.parent = waypointEdgesObj.transform;
            }
        }

        /// <summary>
        /// Check within WayPoints and FreePoints if an entry exists.
        /// </summary>
        /// <param name="pointName"></param>
        /// <returns></returns>
        [CanBeNull]
        public WayNetPoint GetWayNetPoint(string pointName)
        {
            if (pointName == null)
                return null;

            UpdatePointIndexes();
            if (_wayPointsIgnoreCase.TryGetValue(pointName, out var wayPoint))
                return wayPoint;

            return _freePointsIgnoreCase.TryGetValue(pointName, out var freePoint) ? freePoint : null;
        }

        /// <summary>
        /// The points are only added (WayPoints here, FreePoints by the world's VOBs) or all cleared: a changed count
        /// means changed points. The index keeps the first point of a name, like the scan in the dictionary's
        /// order (the order they were added in) did.
        /// </summary>
        private void UpdatePointIndexes()
        {
            if (_wayPointsIndexed != _gameStateService.WayPoints.Count)
            {
                _wayPointsIgnoreCase.Clear();
                foreach (var pair in _gameStateService.WayPoints)
                    _wayPointsIgnoreCase.TryAdd(pair.Key, pair.Value);
                _wayPointsIndexed = _gameStateService.WayPoints.Count;
            }

            if (_freePointsIndexed != _gameStateService.FreePoints.Count)
            {
                _freePointsIgnoreCase.Clear();
                foreach (var pair in _gameStateService.FreePoints)
                    _freePointsIgnoreCase.TryAdd(pair.Key, pair.Value);
                _freePointsIndexed = _gameStateService.FreePoints.Count;
            }
        }

        public List<FreePoint> FindFreePointsWithName(Vector3 lookupPosition, string namePart, float maxDistance)
        {
            var matchingFreePoints = _gameStateService.FreePoints
                .Where(pair => pair.Key.Contains(namePart))
                .Where(pair => Vector3.Distance(lookupPosition, pair.Value.Position) <= maxDistance) // PF is in range
                .OrderBy(pair =>
                    Vector3.Distance(lookupPosition, pair.Value.Position)) // order from nearest to farthest
                .Select(pair => pair.Value);

            return matchingFreePoints.ToList();
        }

        // Same "blocked by walls, but ignore facing" semantic as NpcHelperService.CanSeeNpc's freeLOS
        // check — an NPC shouldn't need to be looking straight at a waypoint right behind it to
        // recognize it as reachable.
        private static readonly int _raycastLayersToUse = 1 << Constants.DefaultLayer;

        public WayPoint FindNearestWayPoint(Vector3 lookupPosition, bool findSecondNearest = false)
        {
            var orderedByDistance = _gameStateService.WayPoints
                .OrderBy(pair => Vector3.Distance(pair.Value.Position, lookupPosition));

            // Prefer a waypoint the NPC can actually walk to in a straight line — plain nearest-distance
            // can land on the other side of a wall, sending the NPC through geometry to "reach" it.
            // Checked lazily in distance order, so the common case (the nearest waypoint already has
            // clear LOS) costs exactly one raycast rather than one per waypoint in the world — this
            // project runs with a lot of NPCs, so that matters.
            var wayPoint = orderedByDistance
                .Where(pair => HasWalkableLineOfSight(lookupPosition, pair.Value.Position))
                .Skip(findSecondNearest ? 1 : 0)
                .FirstOrDefault();

            // Nothing had a clear line of sight (e.g. the NPC is in a small enclosed space with no
            // direct sight to any waynet node) — fall back to plain distance rather than returning null.
            if (wayPoint.Value == null)
            {
                wayPoint = orderedByDistance
                    .Skip(findSecondNearest ? 1 : 0)
                    .FirstOrDefault();
            }

            return wayPoint.Value;
        }

        private static bool HasWalkableLineOfSight(Vector3 from, Vector3 to)
        {
            var liftedFrom = from + Vector3.up;
            var liftedTo = to + Vector3.up;
            return !Physics.Linecast(liftedFrom, liftedTo, _raycastLayersToUse);
        }

        private const float _maxFreePointDistance = 8f;

        /// <summary>
        /// npcOnFp -> If the NPC already stands on an FP, we will use this one as return value. (e.g., after ZS_TALK goes back to ZS_SMALLTALK)
        /// </summary>
        [CanBeNull]
        public FreePoint FindNearestFreePoint(Vector3 lookupPosition, string fpNamePart, FreePoint npcOnFp)
        {
            // If the NPC already has a home FP and it's available, return it directly.
            // This prevents an NPC that woke up at the wrong position (e.g. after save/load or cull-in)
            // from grabbing a closer unlocked FP that belongs to another NPC's post.
            if (npcOnFp != null && npcOnFp.Name.ContainsIgnoreCase(fpNamePart) && !npcOnFp.IsLocked)
                return npcOnFp;

            // Like the engine (OpenGothic WayMatrix::findFreePoint), only within 8 m: the Chronicles' rats walked through
            // their ship's hull to a free point on the shore, 113 m away.
            return _gameStateService.FreePoints
                .Where(pair =>
                    pair.Value.Name.ContainsIgnoreCase(fpNamePart) &&
                    (pair.Value == npcOnFp || !pair.Value.IsLocked) &&
                    Vector3.Distance(pair.Value.Position, lookupPosition) <= _maxFreePointDistance)
                .OrderBy(pair => Vector3.Distance(pair.Value.Position, lookupPosition))
                .Select(pair => pair.Value)
                .FirstOrDefault();
        }


        // How far beside the way from the first to the second waypoint an NPC may stand and still count as on it (m).
        private const float _maxDistanceBesideWay = 1.5f;

        /// <summary>
        /// The route an NPC at position walks from startWaypoint to endWaypoint, the next waypoint on top - the one
        /// rule for GoToWp and GoToNpc. Null if there's no path.
        /// Like the engine (OpenGothic WayMatrix::wayTo measures from the NPC's own position), the start waypoint is
        /// left out when the NPC stands on the way to the second one already: past the start, beside the way by at
        /// most 1.5 m (seen from above). Before, an NPC stopped between two waypoints walked back first - a guide
        /// (ZS_Guide_Player waits with Npc_ClearAIQueue) ran back and forth whenever the hero fell behind. An NPC
        /// elsewhere (around a corner, behind a wall, before a door it hasn't passed) still walks to the start.
        /// </summary>
        [CanBeNull]
        public Stack<DijkstraWaypoint> FindRoute(Vector3 position, string startWaypoint, string endWaypoint)
        {
            var path = FindFastestPath(startWaypoint, endWaypoint);
            if (path == null || path.Length == 0)
                return null;

            var route = new Stack<DijkstraWaypoint>(path);
            if (route.Count < 2)
                return route;

            var first = route.Pop();
            if (IsOnWayPast(position, first.Position, route.Peek().Position))
                return route;

            route.Push(first);
            return route;
        }

        private static bool IsOnWayPast(Vector3 position, Vector3 from, Vector3 to)
        {
            var way = new Vector2(to.x - from.x, to.z - from.z);
            var offset = new Vector2(position.x - from.x, position.z - from.z);
            var lengthSquared = way.sqrMagnitude;
            if (lengthSquared < 0.0001f)
                return false;

            var along = Vector2.Dot(offset, way) / lengthSquared;
            if (along <= 0f || along >= 1f)
                return false;

            return (offset - way * along).magnitude <= _maxDistanceBesideWay;
        }

        /// <summary>
        /// The shortest way over the waynet, as waypoints from the end back to the start (GoToWp stacks them, so the
        /// start comes out first). Unreachable: only the end. Runs whenever an NPC starts walking, so it allocates
        /// nothing but the result.
        /// </summary>
        public DijkstraWaypoint[] FindFastestPath(string startWaypoint, string endWaypoint)
        {
            if (!_gameStateService.DijkstraWaypoints.TryGetValue(startWaypoint, out var start))
            {
                Logger.LogWarning($"FindFastestPath: start waypoint '{startWaypoint}' not found in WayNet.", LogCat.Npc);
                return null;
            }
            if (!_gameStateService.DijkstraWaypoints.TryGetValue(endWaypoint, out var end))
            {
                Logger.LogWarning($"FindFastestPath: end waypoint '{endWaypoint}' not found in WayNet.", LogCat.Npc);
                return null;
            }

            foreach (var waypoint in _gameStateService.DijkstraWaypoints.Values)
                waypoint.SummedDistance = double.MaxValue;

            _openWaypoints.Clear();
            _previousWaypoints.Clear();
            _visitedWaypoints.Clear();

            // Dijkstra with a binary heap. A shorter way to a waypoint adds it again instead of updating it, the
            // outdated entry is skipped when it comes up. The first time the end comes up, its way is the shortest.
            start.SummedDistance = 0;
            PushOpenWaypoint(0, start);
            while (_openWaypoints.Count > 0)
            {
                var (distance, current) = PopOpenWaypoint();
                if (!_visitedWaypoints.Add(current))
                    continue;

                if (current == end)
                    break;

                foreach (var neighbor in current.DistanceToNeighbors)
                {
                    if (!_gameStateService.DijkstraWaypoints.TryGetValue(neighbor.Key, out var next) ||
                        _visitedWaypoints.Contains(next))
                        continue;

                    var nextDistance = distance + neighbor.Value;
                    if (nextDistance >= next.SummedDistance)
                        continue;

                    next.SummedDistance = nextDistance;
                    _previousWaypoints[next] = current;
                    PushOpenWaypoint(nextDistance, next);
                }
            }

            var path = new List<DijkstraWaypoint>();
            for (var waypoint = end; waypoint != null;
                 waypoint = _previousWaypoints.TryGetValue(waypoint, out var previous) ? previous : null)
                path.Add(waypoint);

            return path.ToArray();
        }

        private void PushOpenWaypoint(double distance, DijkstraWaypoint waypoint)
        {
            _openWaypoints.Add((distance, waypoint));

            var index = _openWaypoints.Count - 1;
            while (index > 0)
            {
                var parent = (index - 1) / 2;
                if (_openWaypoints[parent].Distance <= _openWaypoints[index].Distance)
                    break;

                (_openWaypoints[parent], _openWaypoints[index]) = (_openWaypoints[index], _openWaypoints[parent]);
                index = parent;
            }
        }

        private (double Distance, DijkstraWaypoint Waypoint) PopOpenWaypoint()
        {
            var top = _openWaypoints[0];
            var lastIndex = _openWaypoints.Count - 1;
            _openWaypoints[0] = _openWaypoints[lastIndex];
            _openWaypoints.RemoveAt(lastIndex);

            var index = 0;
            while (true)
            {
                var left = index * 2 + 1;
                if (left >= _openWaypoints.Count)
                    break;

                var right = left + 1;
                var smaller = right < _openWaypoints.Count &&
                              _openWaypoints[right].Distance < _openWaypoints[left].Distance
                    ? right
                    : left;
                if (_openWaypoints[index].Distance <= _openWaypoints[smaller].Distance)
                    break;

                (_openWaypoints[index], _openWaypoints[smaller]) = (_openWaypoints[smaller], _openWaypoints[index]);
                index = smaller;
            }

            return top;
        }
    }
}
