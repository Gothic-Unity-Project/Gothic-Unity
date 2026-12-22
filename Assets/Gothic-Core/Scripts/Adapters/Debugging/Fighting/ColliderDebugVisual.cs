using UnityEngine;

namespace Gothic.Core.Adapters.Debugging.Fighting
{
    /// <summary>
    /// The see-through shape of a collider for the Marvin hitbox view: a child object with a mesh renderer, no
    /// collider of its own. Used for the NPCs' hit boxes, the hero's fists and his held weapon.
    /// </summary>
    public static class ColliderDebugVisual
    {
        private const string _materialPath = "Materials/NpcColliderDebug";

        private static Material _baseMaterial;

        /// <summary>
        /// The see-through debug material, loaded once. Callers make their own instance to color it.
        /// </summary>
        public static Material BaseMaterial => _baseMaterial ??= Resources.Load<Material>(_materialPath);

        /// <summary>
        /// The shape of collider under parent, which has to sit where the collider's object is (the collider's own
        /// object, or an object following it). Null for collider types it can't draw (terrain, wheel).
        /// </summary>
        public static MeshRenderer Create(Collider collider, Transform parent, Material material, string name)
        {
            var mesh = GetMesh(collider, out var center, out var scale, out var rotation);
            if (mesh == null)
                return null;

            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            go.transform.localRotation = rotation;
            go.transform.localScale = scale;

            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var meshRenderer = go.AddComponent<MeshRenderer>();
            meshRenderer.sharedMaterial = material;
            meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            meshRenderer.receiveShadows = false;
            return meshRenderer;
        }

        private static Mesh GetMesh(Collider collider, out Vector3 center, out Vector3 scale, out Quaternion rotation)
        {
            rotation = Quaternion.identity;
            switch (collider)
            {
                case BoxCollider box:
                    center = box.center;
                    scale = box.size;
                    return Resources.GetBuiltinResource<Mesh>("Cube.fbx");
                case SphereCollider sphere:
                    center = sphere.center;
                    scale = Vector3.one * (sphere.radius * 2f);
                    return Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
                case CapsuleCollider capsule:
                    // Unity's capsule mesh is 2 m high and 1 m wide along Y.
                    center = capsule.center;
                    var diameter = capsule.radius * 2f;
                    scale = new Vector3(diameter, Mathf.Max(capsule.height, diameter) / 2f, diameter);
                    rotation = capsule.direction switch
                    {
                        0 => Quaternion.Euler(0f, 0f, 90f),
                        2 => Quaternion.Euler(90f, 0f, 0f),
                        _ => Quaternion.identity
                    };
                    return Resources.GetBuiltinResource<Mesh>("Capsule.fbx");
                case MeshCollider meshCollider:
                    center = Vector3.zero;
                    scale = Vector3.one;
                    return meshCollider.sharedMesh;
                default:
                    center = Vector3.zero;
                    scale = Vector3.one;
                    return null;
            }
        }
    }
}
