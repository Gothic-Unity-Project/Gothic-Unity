using System;
using System.Collections;
using System.Collections.Generic;
using Gothic.Core.Const;
using Gothic.Core.Manager;
using Reflex.Attributes;
using UnityEngine;

namespace Gothic.Core.Domain.Vobs
{
    /// <summary>
    /// Rooms made of VOBs (The Chronicles Of Myrtana: the ship of the intro) have no lightmaps: crates below deck shone
    /// like in the sun, and the lamps were dimmed by day like street lamps. A VOB with a roof and walls of other VOBs
    /// around it gets a dim light instead, a lamp there shines at full strength.
    /// The room's own walls, floor and ceiling (large VOBs around such a VOB, mostly facing inside) get the same light: in
    /// the full daylight a lamp next to them added nothing, the light stops at 1 (GothicClampLight).
    /// Owned by StationaryLightsService.
    /// </summary>
    public class EnclosedVobLightDomain
    {
        [Inject] private readonly UnityMonoService _unityMonoService;

        // Walls and roof can be built after what stands between them: looked again a few times.
        private const float _delaySeconds = 4f;
        private const int _maxChecks = 5;
        private const int _checksPerFrame = 10;
        private const float _maxRoofDistance = 12f;
        private const float _maxWallDistance = 20f;
        // Buildings themselves keep their light.
        private const float _maxVobSize = 6f;
        // Of a large VOB's polygons this many are looked at, this part of them has to be inside to call it a room.
        private const int _wallSamples = 40;
        private const float _minInsidePart = 0.75f;
        // The next rooms may still be loading (culled) at the first checks.
        private const int _maxWallChecks = 4;
        private static readonly Vector3[] _wallDirections =
        {
            Vector3.forward, Vector3.back, Vector3.left, Vector3.right
        };
        private static readonly Color _light = new(0.5f, 0.46f, 0.42f);

        private readonly Queue<(GameObject Go, float Time, int Check)> _waiting = new();
        private readonly Action<GameObject, Color> _apply;
        private readonly Action<MeshRenderer, Color> _applyWall;
        private readonly Func<MeshRenderer, bool> _isWorldChunk;
        // What the last check of a point hit: roof and walls.
        private readonly List<Collider> _surroundings = new();
        private readonly List<Collider> _roomSurroundings = new();
        private readonly Dictionary<Collider, int> _wallChecks = new();
        private readonly List<Vector3> _vertices = new();
        private bool _isRunning;
        // Loading takes longer than all checks together: they start when the world is there.
        private bool _isWorldLoaded;
        private float _worldLoadedTime;

        public EnclosedVobLightDomain(Action<GameObject, Color> apply, Action<MeshRenderer, Color> applyWall,
            Func<MeshRenderer, bool> isWorldChunk)
        {
            GlobalEventDispatcher.LoadingSceneLoaded.AddListener(() =>
            {
                _isWorldLoaded = false;
                _wallChecks.Clear();
            });
            GlobalEventDispatcher.WorldSceneLoaded.AddListener(() =>
            {
                _isWorldLoaded = true;
                _worldLoadedTime = Time.time;
            });
            _apply = apply;
            _applyWall = applyWall;
            _isWorldChunk = isWorldChunk;
        }

        public void Add(GameObject vobGo)
        {
            _waiting.Enqueue((vobGo, Time.time + _delaySeconds, 1));
            if (_isRunning)
                return;
            _isRunning = true;
            _unityMonoService.StartCoroutine(Run());
        }

        private IEnumerator Run()
        {
            while (_waiting.Count > 0)
            {
                var isReady = _isWorldLoaded && Time.time >= _worldLoadedTime + _delaySeconds;
                for (var i = 0; isReady && i < _checksPerFrame && _waiting.Count > 0 &&
                                _waiting.Peek().Time <= Time.time; i++)
                {
                    var (go, _, check) = _waiting.Dequeue();
                    if (go == null)
                        continue;
                    if (IsEnclosed(go))
                    {
                        _apply(go, _light);
                        CheckWalls();
                    }
                    else if (check < _maxChecks)
                        _waiting.Enqueue((go, Time.time + _delaySeconds, check + 1));
                }
                yield return null;
            }
            _isRunning = false;
        }

        private bool IsEnclosed(GameObject go)
        {
            // A lamp's light has no renderer.
            var top = go.transform.position;
            var renderer = go.GetComponentInChildren<MeshRenderer>();
            if (renderer != null)
            {
                if (renderer.bounds.size.magnitude > _maxVobSize)
                    return false;

                // From the top: a pile of crates isn't its own roof.
                var bounds = renderer.bounds;
                top = new Vector3(bounds.center.x, bounds.max.y + 0.05f, bounds.center.z);
            }
            return IsEnclosed(top);
        }

        private bool IsEnclosed(Vector3 point)
        {
            _surroundings.Clear();
            if (!IsVobAt(point, Vector3.up, _maxRoofDistance))
                return false;
            foreach (var direction in _wallDirections)
                if (!IsVobAt(point, direction, _maxWallDistance))
                    return false;
            return true;
        }

        /// <summary>
        /// The large VOBs around the last enclosed one, each a few times per world at most.
        /// </summary>
        private void CheckWalls()
        {
            _roomSurroundings.Clear();
            _roomSurroundings.AddRange(_surroundings);
            foreach (var wall in _roomSurroundings)
            {
                var checks = _wallChecks.GetValueOrDefault(wall);
                if (checks >= _maxWallChecks || wall is not MeshCollider { convex: false } meshCollider ||
                    !wall.TryGetComponent<MeshRenderer>(out var renderer) ||
                    renderer.bounds.size.magnitude <= _maxVobSize)
                    continue;

                var isRoom = IsRoom(meshCollider);
                _wallChecks[wall] = isRoom ? _maxWallChecks : checks + 1;
                if (isRoom)
                    _applyWall(renderer, _light);
            }
        }

        /// <summary>
        /// A room faces inside: in front of its polygons are a roof and walls. A hull or a house seen from outside doesn't.
        /// </summary>
        private bool IsRoom(MeshCollider wall)
        {
            var mesh = wall.sharedMesh;
            if (mesh == null || !mesh.isReadable)
                return false;

            mesh.GetVertices(_vertices);
            var triangles = mesh.triangles;
            var triangleCount = triangles.Length / 3;
            var step = Mathf.Max(1, triangleCount / _wallSamples);
            var transform = wall.transform;
            var samples = 0;
            var inside = 0;
            for (var i = 0; i < triangleCount; i += step)
            {
                var a = transform.TransformPoint(_vertices[triangles[i * 3]]);
                var b = transform.TransformPoint(_vertices[triangles[i * 3 + 1]]);
                var c = transform.TransformPoint(_vertices[triangles[i * 3 + 2]]);
                var normal = Vector3.Cross(b - a, c - a).normalized;
                if (normal == Vector3.zero)
                    continue;
                samples++;
                if (IsEnclosed((a + b + c) / 3f + normal * 0.2f))
                    inside++;
            }
            return samples > 0 && inside >= samples * _minInsidePart;
        }

        private bool IsVobAt(Vector3 from, Vector3 direction, float distance)
        {
            if (!Physics.Raycast(from, direction, out var hit, distance, 1 << Constants.DefaultLayer,
                    QueryTriggerInteraction.Ignore))
                return false;
            _surroundings.Add(hit.collider);
            var renderer = hit.collider.GetComponentInParent<MeshRenderer>();
            return renderer == null || !_isWorldChunk(renderer);
        }
    }
}
