using Gothic.Core.Logging;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Adapters.Debugging.Fighting
{
    /// <summary>
    /// The see-through shape of a collider for the Marvin hitbox view: a child object with a mesh renderer, no
    /// collider of its own. Used for the NPCs' hit boxes, the hero's fists and his held weapon.
    /// </summary>
    public static class ColliderDebugVisual
    {
        private const string _materialPath = "Materials/NpcColliderDebug";

        // Alpha is the see-through strength; the legend only uses the RGB part.
        public static readonly Color ColorNpcOff = new(0.6f, 0.6f, 0.6f, 0.25f);
        public static readonly Color ColorNpcHittable = new(0f, 1f, 0f, 0.3f);
        public static readonly Color ColorNpcBeingHit = new(1f, 0f, 0f, 0.6f);
        public static readonly Color ColorReach = new(1f, 0.55f, 0f, 0.25f);
        public static readonly Color ColorReachHeroInside = new(1f, 0f, 0f, 0.4f);
        public static readonly Color ColorFist = new(1f, 0.2f, 0.2f, 0.35f);
        public static readonly Color ColorWeapon = new(0.2f, 0.6f, 1f, 0.35f);

        private static Material _baseMaterial;
        private static bool _isMaterialLoaded;

        /// <summary>
        /// The see-through debug material, loaded once. Callers make their own instance to color it.
        /// </summary>
        public static Material BaseMaterial
        {
            get
            {
                // A failed load is remembered too: callers ask every frame.
                if (_isMaterialLoaded)
                    return _baseMaterial;

                _isMaterialLoaded = true;
                _baseMaterial = Resources.Load<Material>(_materialPath);
                if (_baseMaterial == null)
                {
                    Logger.LogWarning($"Hitbox debug material 'Resources/{_materialPath}' is missing - the Marvin " +
                                      "hitbox view draws nothing.", LogCat.Fight);
                }
                return _baseMaterial;
            }
        }

        /// <summary>
        /// The legend of the hitbox view as TextMeshPro rich text, each color word in its own color - built from the
        /// colors above, so it can't drift from them.
        /// </summary>
        public static string BuildLegend()
        {
            return "Hitboxes: NPC bodies " + Paint("green", ColorNpcHittable) + " (hittable), " +
                   Paint("grey", ColorNpcOff) + " (off) or " + Paint("red", ColorNpcBeingHit) + " (being hit); " +
                   "NPC reach " + Paint("orange", ColorReach) + " (" + Paint("red", ColorReachHeroInside) +
                   ": you are inside); your fists " + Paint("red", ColorFist) + ", your weapons " +
                   Paint("blue", ColorWeapon) + ".";
        }

        private static string Paint(string word, Color color)
        {
            return $"<color=#{ColorUtility.ToHtmlStringRGB(color)}>{word}</color>";
        }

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
