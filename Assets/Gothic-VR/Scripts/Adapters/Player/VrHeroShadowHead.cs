using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gothic.VR.Adapters.Player
{
    /// <summary>
    /// A copy of the VR hero body's head (and what sits on it - helmet, hood) that only casts the shadow: the head
    /// bone is scaled away so the camera never sees inside it, the shadow had no head. Follows the head bone every
    /// frame. A child of the body, destroyed with it.
    /// Worker of VRHeroBody (new(), Create per built body).
    /// </summary>
    public class VrHeroShadowHead
    {
        private Transform _shadowHead;

        /// <summary>
        /// Shadow-only copies of the renderers on the head bone (before it's scaled away), under an anchor that follows
        /// the bone (Update). The camera never draws them, the lights do. bodyRenderers: the originals are swapped for
        /// the copies.
        /// </summary>
        public void Create(Transform body, Transform headBone, List<Renderer> bodyRenderers)
        {
            var headRenderers = headBone.GetComponentsInChildren<MeshRenderer>(true);
            if (headRenderers.Length == 0)
                return;

            _shadowHead = new GameObject("_ShadowHead").transform;
            _shadowHead.SetParent(body, false);
            _shadowHead.SetPositionAndRotation(headBone.position, headBone.rotation);
            foreach (var headRenderer in headRenderers)
            {
                var meshFilter = headRenderer.GetComponent<MeshFilter>();
                if (meshFilter == null || meshFilter.sharedMesh == null)
                    continue;

                var copy = new GameObject(headRenderer.name);
                copy.transform.SetParent(_shadowHead, false);
                copy.transform.SetPositionAndRotation(headRenderer.transform.position, headRenderer.transform.rotation);
                copy.transform.localScale = headRenderer.transform.lossyScale;
                copy.AddComponent<MeshFilter>().sharedMesh = meshFilter.sharedMesh;
                var copyRenderer = copy.AddComponent<MeshRenderer>();
                copyRenderer.sharedMaterials = headRenderer.sharedMaterials;
                copyRenderer.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
                copyRenderer.allowOcclusionWhenDynamic = false;
                // The original sits on the scaled-away bone: off, also when the body's visibility switches back.
                headRenderer.enabled = false;
                bodyRenderers.Remove(headRenderer);
                bodyRenderers.Add(copyRenderer);
            }
        }

        public void Update(Transform headBone)
        {
            if (_shadowHead != null && headBone != null)
                _shadowHead.SetPositionAndRotation(headBone.position, headBone.rotation);
        }
    }
}
