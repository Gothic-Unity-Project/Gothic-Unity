using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gothic.VR.Interaction.Backends.Xri
{
    /// <summary>
    /// Grates, nets, foliage and fully transparent polygons: they stop hands and bodies, but the hands' rays and line of
    /// sight go through - the player sees and talks to who is behind. Told by the hit polygon's material: Gothic's
    /// textures with alpha are drawn cutout (Lit/AlphaToCoverage), a solid wall's never are.
    /// </summary>
    public static class XriSeeThrough
    {
        private const string _cutoutShader = "Lit/AlphaToCoverage";
        // Behind a hit polygon the ray goes on - the same mesh may have a solid one there.
        private const float _step = 0.01f;
        private const int _maxPolygons = 8;
        private const int _maxCached = 512;

        // Per collider: which of its triangles are cutout, as ranges [start, end). Looked up once.
        private static readonly Dictionary<Collider, (int Start, int End)[]> _cutoutTriangles = new();
        private static readonly (int, int)[] _none = Array.Empty<(int, int)>();
        private static readonly List<Material> _materials = new();

        public static bool IsSeeThrough(in RaycastHit hit)
        {
            if (hit.collider is not MeshCollider { convex: false } meshCollider)
                return false;

            if (!_cutoutTriangles.TryGetValue(meshCollider, out var ranges))
            {
                // Destroyed colliders (another world) stay as keys.
                if (_cutoutTriangles.Count >= _maxCached)
                    _cutoutTriangles.Clear();
                ranges = GetCutoutTriangles(meshCollider);
                _cutoutTriangles.Add(meshCollider, ranges);
            }

            foreach (var (start, end) in ranges)
                if (hit.triangleIndex >= start && hit.triangleIndex < end)
                    return true;
            return false;
        }

        /// <summary>
        /// Whether the hit collider stops the ray, also with a solid polygon behind cutout ones (a ray reports a
        /// collider's first polygon only).
        /// </summary>
        /// <param name="distance">Length of the whole ray the hit comes from.</param>
        public static bool IsBlocking(RaycastHit hit, Vector3 direction, float distance)
        {
            var remaining = distance - hit.distance;
            for (var i = 0; i < _maxPolygons; i++)
            {
                if (!IsSeeThrough(hit))
                    return true;

                remaining -= _step;
                if (remaining <= 0f ||
                    !hit.collider.Raycast(new Ray(hit.point + direction * _step, direction), out hit, remaining))
                    return false;
                remaining -= hit.distance;
            }
            return true;
        }

        private static (int, int)[] GetCutoutTriangles(MeshCollider meshCollider)
        {
            if (meshCollider.sharedMesh == null || !meshCollider.TryGetComponent<MeshRenderer>(out var renderer))
                return _none;

            renderer.GetSharedMaterials(_materials);
            var cutoutCount = 0;
            foreach (var material in _materials)
                if (IsCutout(material))
                    cutoutCount++;
            if (cutoutCount == 0)
                return _none;
            if (cutoutCount == _materials.Count)
                return new[] { (0, int.MaxValue) };

            // One sub mesh per material. A collision mesh of its own (without the polygons that don't collide) has no sub
            // meshes: unknown which polygon was hit, it blocks.
            var mesh = meshCollider.sharedMesh;
            if (!meshCollider.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh != mesh ||
                mesh.subMeshCount != _materials.Count)
                return _none;

            var ranges = new List<(int, int)>(cutoutCount);
            for (var i = 0; i < _materials.Count; i++)
            {
                if (!IsCutout(_materials[i]))
                    continue;
                var subMesh = mesh.GetSubMesh(i);
                ranges.Add((subMesh.indexStart / 3, (subMesh.indexStart + subMesh.indexCount) / 3));
            }
            return ranges.ToArray();
        }

        private static bool IsCutout(Material material)
        {
            // The -Dynamic variant (a highlighted object) too.
            return material != null && material.shader.name.StartsWith(_cutoutShader, StringComparison.Ordinal);
        }
    }
}
