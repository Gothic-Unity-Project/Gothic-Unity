using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Casters;

namespace Gothic.VR.Interaction.Backends.Xri
{
    /// <summary>
    /// The hands' far ray: XRI's caster stops at the first collider that can't be grabbed, this one goes on behind
    /// grates and nets (XriSeeThrough).
    /// </summary>
    public class XriSeeThroughCaster : CurveInteractionCaster
    {
        private const int _maxLayers = 4;
        private const float _step = 0.01f;

        private readonly RaycastHit[] _behind = new RaycastHit[10];

        /// <summary>
        /// Takes over from the prefab's caster, with its settings. On a child: XRI allows one caster per object.
        /// </summary>
        public static XriSeeThroughCaster Replace(CurveInteractionCaster original)
        {
            var go = new GameObject(nameof(XriSeeThroughCaster));
            // Wakes up with its settings.
            go.SetActive(false);
            go.transform.SetParent(original.transform, false);
            var caster = go.AddComponent<XriSeeThroughCaster>();
            caster.castOrigin = original.castOrigin;
            caster.enableStabilization = original.enableStabilization;
            caster.positionStabilization = original.positionStabilization;
            caster.angleStabilization = original.angleStabilization;
            caster.aimTarget = original.aimTarget;
            caster.raycastMask = original.raycastMask;
            caster.raycastTriggerInteraction = original.raycastTriggerInteraction;
            caster.raycastSnapVolumeInteraction = original.raycastSnapVolumeInteraction;
            caster.raycastUIDocumentTriggerInteraction = original.raycastUIDocumentTriggerInteraction;
            caster.targetNumCurveSegments = original.targetNumCurveSegments;
            caster.hitDetectionType = original.hitDetectionType;
            caster.castDistance = original.castDistance;
            caster.sphereCastRadius = original.sphereCastRadius;
            caster.coneCastAngle = original.coneCastAngle;
            original.enabled = false;
            go.SetActive(true);
            return caster;
        }

        protected override int CheckCollidersBetweenPoints(in XRInteractionManager interactionManager, Vector3 from,
            Vector3 to, Vector3 origin, RaycastHit[] raycastHits)
        {
            var count = base.CheckCollidersBetweenPoints(interactionManager, from, to, origin, raycastHits);
            var direction = (to - from).normalized;
            var start = from;
            for (var i = 0; i < _maxLayers; i++)
            {
                var blocker = FindBlocker(interactionManager, raycastHits, count);
                if (blocker < 0 || !XriSeeThrough.IsSeeThrough(raycastHits[blocker]))
                    break;

                // Cast again from behind the grate: XRI found nothing there, it ends its cone at the first blocker.
                start += direction * (Vector3.Dot(raycastHits[blocker].point - start, direction) + _step);
                var travelled = Vector3.Dot(start - from, direction);
                count = Remove(raycastHits, count, blocker);
                if (Vector3.Dot(to - start, direction) <= _step)
                    break;

                var behindCount = base.CheckCollidersBetweenPoints(interactionManager, start, to, origin, _behind);
                for (var j = 0; j < behindCount && count < raycastHits.Length; j++)
                {
                    var hit = _behind[j];
                    if (IsListed(raycastHits, count, hit.collider))
                        continue;
                    hit.distance += travelled;
                    raycastHits[count++] = hit;
                }
            }
            return count;
        }

        /// <summary>
        /// XRI adds at most one hit that can't be grabbed: what ends the ray.
        /// </summary>
        private static int FindBlocker(XRInteractionManager interactionManager, RaycastHit[] hits, int count)
        {
            var blocker = -1;
            for (var i = 0; i < count; i++)
            {
                if (interactionManager.IsColliderRegisteredToInteractable(hits[i].collider))
                    continue;
                if (blocker < 0 || hits[i].distance < hits[blocker].distance)
                    blocker = i;
            }
            return blocker;
        }

        private static int Remove(RaycastHit[] hits, int count, int index)
        {
            for (var i = index; i < count - 1; i++)
                hits[i] = hits[i + 1];
            return count - 1;
        }

        private static bool IsListed(RaycastHit[] hits, int count, Collider collider)
        {
            for (var i = 0; i < count; i++)
                if (hits[i].collider == collider)
                    return true;
            return false;
        }
    }
}
