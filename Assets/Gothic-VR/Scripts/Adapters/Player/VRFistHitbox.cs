using System;
using Gothic.Core.Adapters.Debugging.Fighting;
using Gothic.Core.Adapters.Npc;
using Gothic.Core.Const;
using Gothic.VR.Interaction.Models;
using UnityEngine;

namespace Gothic.VR.Adapters.Player
{
    /// <summary>
    /// A trigger at the knuckles of an empty VR hand, active while it makes a fist
    /// (grip + trigger). Reports NPC hitboxes it enters - VrFistDomain decides if it's a punch.
    /// </summary>
    public class VRFistHitbox : MonoBehaviour
    {
        private const float _radius = 0.07f;
        private static readonly Vector3 _knuckleOffset = new(0f, 0f, 0.06f);

        public VrHandSide HandSide { get; private set; }
        public Action<VRFistHitbox, NpcLoader, Vector3> OnNpcEntered;

        private GameObject _debugSphere;
        private Material _debugMaterial;

        private void OnDestroy()
        {
            if (_debugMaterial != null)
                Destroy(_debugMaterial);
        }

        /// <summary>
        /// Marvin hitbox view (MarvinView.Hitboxes): the punch volume as a see-through sphere, to check where the fist
        /// hits. It only exists while the hand makes a fist.
        /// </summary>
        public void SetDebugVisible(bool isVisible)
        {
            if (isVisible && _debugSphere == null && ColliderDebugVisual.BaseMaterial != null)
            {
                _debugMaterial = new Material(ColliderDebugVisual.BaseMaterial)
                {
                    color = new Color(1f, 0.2f, 0.2f, 0.35f)
                };
                _debugSphere = ColliderDebugVisual.Create(GetComponent<SphereCollider>(), transform, _debugMaterial,
                    "FistHitboxDebug").gameObject;
            }
            if (_debugSphere != null && _debugSphere.activeSelf != isVisible)
                _debugSphere.SetActive(isVisible);
        }

        public static VRFistHitbox Create(Transform hand, VrHandSide side)
        {
            var go = new GameObject($"FistHitbox_{side}")
            {
                layer = Constants.VobItemLayer
            };
            go.transform.SetParent(hand, false);
            go.transform.localPosition = _knuckleOffset;

            var sphere = go.AddComponent<SphereCollider>();
            sphere.isTrigger = true;
            sphere.radius = _radius;

            // An own kinematic body - not part of the physics hand's compound collider.
            var body = go.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;

            var hitbox = go.AddComponent<VRFistHitbox>();
            hitbox.HandSide = side;
            go.SetActive(false);
            return hitbox;
        }

        private void OnTriggerEnter(Collider other)
        {
            if (other.gameObject.layer != Constants.VobHitbox)
                return;

            var npcLoader = other.GetComponentInParent<NpcLoader>();
            if (npcLoader != null)
                OnNpcEntered?.Invoke(this, npcLoader, transform.position);
        }
    }
}
