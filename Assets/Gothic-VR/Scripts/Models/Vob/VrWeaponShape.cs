using UnityEngine;

namespace Gothic.VR.Models.Vob
{
    /// <summary>
    /// Where a weapon's weight sits, from its mesh: an axe's volume is in its head, a sword's close to the hilt. How
    /// heavy it is for the hero is its requirement's (VrWeaponWeightDomain), not the mesh's.
    /// </summary>
    public readonly struct VrWeaponShape
    {
        // Liters below which the mesh isn't closed (single sided planes).
        private const float _minVolume = 0.02f;

        /// <summary>
        /// In the space of FromMesh's toLocal.
        /// </summary>
        public readonly Vector3 CenterOfMass;

        /// <summary>
        /// Meters the mass is spread around CenterOfMass.
        /// </summary>
        public readonly float Spread;

        /// <summary>
        /// False for default (a mesh without triangles): the weapon is weightless.
        /// </summary>
        public readonly bool IsValid;

        private VrWeaponShape(Vector3 centerOfMass, float spread)
        {
            CenterOfMass = centerOfMass;
            Spread = spread;
            IsValid = true;
        }

        /// <summary>
        /// toLocal: mesh space to the weapon's. Reads the mesh's triangles - once per mesh (VrWeaponWeightDomain caches
        /// it).
        /// </summary>
        public static VrWeaponShape FromMesh(Mesh mesh, Matrix4x4 toLocal)
        {
            var vertices = mesh.vertices;
            var triangles = mesh.triangles;
            var origin = mesh.bounds.center;

            var volume = 0f;
            var volumeCenter = Vector3.zero;
            var area = 0f;
            var areaCenter = Vector3.zero;
            for (var i = 0; i + 2 < triangles.Length; i += 3)
            {
                GetTriangle(vertices, triangles, i, origin, out var a, out var b, out var c);
                // Signed tetrahedra to the middle of the mesh: the outside parts cancel out.
                var tetrahedron = Vector3.Dot(a, Vector3.Cross(b, c)) / 6f;
                volume += tetrahedron;
                volumeCenter += (a + b + c) / 4f * tetrahedron;
                var triangleArea = Vector3.Cross(b - a, c - a).magnitude * 0.5f;
                area += triangleArea;
                areaCenter += (a + b + c) / 3f * triangleArea;
            }

            if (area <= 0f)
                return default;

            areaCenter /= area;
            var liters = Mathf.Abs(volume) * 1000f;
            var center = liters >= _minVolume ? volumeCenter / volume : areaCenter;
            // An open mesh's volume can be off: its center has to be within the mesh.
            if (!mesh.bounds.Contains(origin + center))
                center = areaCenter;

            var spread = 0f;
            for (var i = 0; i + 2 < triangles.Length; i += 3)
            {
                GetTriangle(vertices, triangles, i, origin, out var a, out var b, out var c);
                var triangleArea = Vector3.Cross(b - a, c - a).magnitude * 0.5f;
                spread += ((a + b + c) / 3f - center).sqrMagnitude * triangleArea;
            }

            return new VrWeaponShape(toLocal.MultiplyPoint3x4(origin + center), Mathf.Sqrt(spread / area));
        }

        private static void GetTriangle(Vector3[] vertices, int[] triangles, int index, Vector3 origin, out Vector3 a,
            out Vector3 b, out Vector3 c)
        {
            a = vertices[triangles[index]] - origin;
            b = vertices[triangles[index + 1]] - origin;
            c = vertices[triangles[index + 2]] - origin;
        }
    }
}
