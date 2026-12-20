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
    /// like in the sun. A VOB with a roof and walls of other VOBs around it gets a dim light instead.
    /// Owned by StationaryLightsService.
    /// </summary>
    public class EnclosedVobLightDomain
    {
        [Inject] private readonly UnityMonoService _unityMonoService;

        // Walls and roof are built around the same time as what stands between them.
        private const float _delaySeconds = 4f;
        private const int _checksPerFrame = 10;
        private const float _maxRoofDistance = 12f;
        private const float _maxWallDistance = 20f;
        // Buildings themselves keep their light.
        private const float _maxVobSize = 6f;
        private static readonly Vector3[] _wallDirections =
        {
            Vector3.forward, Vector3.back, Vector3.left, Vector3.right
        };
        private static readonly Color _light = new(0.42f, 0.38f, 0.34f);

        private readonly Queue<(GameObject Go, float Time)> _waiting = new();
        private readonly Action<GameObject, Color> _apply;
        private readonly Func<MeshRenderer, bool> _isWorldChunk;
        private bool _isRunning;

        public EnclosedVobLightDomain(Action<GameObject, Color> apply, Func<MeshRenderer, bool> isWorldChunk)
        {
            _apply = apply;
            _isWorldChunk = isWorldChunk;
        }

        public void Add(GameObject vobGo)
        {
            _waiting.Enqueue((vobGo, Time.time + _delaySeconds));
            if (_isRunning)
                return;
            _isRunning = true;
            _unityMonoService.StartCoroutine(Run());
        }

        private IEnumerator Run()
        {
            while (_waiting.Count > 0)
            {
                for (var i = 0; i < _checksPerFrame && _waiting.Count > 0 && _waiting.Peek().Time <= Time.time; i++)
                {
                    var go = _waiting.Dequeue().Go;
                    if (go != null && IsEnclosed(go))
                        _apply(go, _light);
                }
                yield return null;
            }
            _isRunning = false;
        }

        private bool IsEnclosed(GameObject go)
        {
            var renderer = go.GetComponentInChildren<MeshRenderer>();
            if (renderer == null || renderer.bounds.size.magnitude > _maxVobSize)
                return false;

            // From the top: a pile of crates isn't its own roof.
            var bounds = renderer.bounds;
            var top = new Vector3(bounds.center.x, bounds.max.y + 0.05f, bounds.center.z);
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
