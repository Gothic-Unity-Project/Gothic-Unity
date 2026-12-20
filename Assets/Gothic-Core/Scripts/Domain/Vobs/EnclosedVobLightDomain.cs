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
        private static readonly Vector3[] _wallDirections =
        {
            Vector3.forward, Vector3.back, Vector3.left, Vector3.right
        };
        private static readonly Color _light = new(0.5f, 0.46f, 0.42f);

        private readonly Queue<(GameObject Go, float Time, int Check)> _waiting = new();
        private readonly Action<GameObject, Color> _apply;
        private readonly Func<MeshRenderer, bool> _isWorldChunk;
        private bool _isRunning;
        // Loading takes longer than all checks together: they start when the world is there.
        private bool _isWorldLoaded;
        private float _worldLoadedTime;

        public EnclosedVobLightDomain(Action<GameObject, Color> apply, Func<MeshRenderer, bool> isWorldChunk)
        {
            GlobalEventDispatcher.LoadingSceneLoaded.AddListener(() => _isWorldLoaded = false);
            GlobalEventDispatcher.WorldSceneLoaded.AddListener(() =>
            {
                _isWorldLoaded = true;
                _worldLoadedTime = Time.time;
            });
            _apply = apply;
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
                        _apply(go, _light);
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
            if (!IsVobAt(top, Vector3.up, _maxRoofDistance))
                return false;
            foreach (var direction in _wallDirections)
                if (!IsVobAt(top, direction, _maxWallDistance))
                    return false;
            return true;
        }

        private bool IsVobAt(Vector3 from, Vector3 direction, float distance)
        {
            if (!Physics.Raycast(from, direction, out var hit, distance, 1 << Constants.DefaultLayer,
                    QueryTriggerInteraction.Ignore))
                return false;
            var renderer = hit.collider.GetComponentInParent<MeshRenderer>();
            return renderer == null || !_isWorldChunk(renderer);
        }
    }
}
