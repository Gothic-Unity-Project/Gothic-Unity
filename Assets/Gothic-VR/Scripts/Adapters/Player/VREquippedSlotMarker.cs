using Gothic.Core.Logging;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.Player
{
    /// <summary>
    /// Vanilla equipped-slot background quad ("EquippedLabel.prefab"). Knows how it sits inside a slot ring, so the
    /// backpack and the NPC loot share one rule: it lies in the slot's ring and fills it like the item does, whatever
    /// way the ring is turned, however big it is and whatever a mod's texture looks like. Everything is in the slot's
    /// own space - the backpack changes its size between the shoulder and the hand.
    /// </summary>
    public class VREquippedSlotMarker : MonoBehaviour
    {
        // The ring of "VR Socket Slot.prefab": its mesh lies in its local XY plane.
        private const string _ringName = "Ring";

        private static bool _isRingMissingLogged;

        [Tooltip("Side of the quad as a share of the ring's outer diameter. 0.62: its corners touch the inside of the " +
                 "ring - in the backpack that is exactly the size items are scaled to.")]
        [SerializeField] private float _ringShare = 0.62f;

        /// <summary>
        /// Puts the quad into the slot's ring. Transparent queue: the opaque item in the same plane stays in front.
        /// </summary>
        public void Place(Transform slot, Material material)
        {
            GetComponent<MeshRenderer>().sharedMaterial = material;
            transform.SetParent(slot, false);

            var ring = slot.Find(_ringName);
            var mesh = ring != null && ring.TryGetComponent(out MeshFilter meshFilter) ? meshFilter.sharedMesh : null;
            if (mesh == null)
            {
                if (!_isRingMissingLogged)
                    Logger.LogWarning($"[VREquippedSlotMarker] {slot.name} has no {_ringName} with a mesh - no " +
                                      "equipped marker there.", LogCat.VR);
                _isRingMissingLogged = true;
                gameObject.SetActive(false);
                return;
            }

            transform.SetLocalPositionAndRotation(ring.localPosition, ring.localRotation);
            transform.localScale = ring.localScale * (mesh.bounds.size.x * _ringShare);
        }
    }
}
