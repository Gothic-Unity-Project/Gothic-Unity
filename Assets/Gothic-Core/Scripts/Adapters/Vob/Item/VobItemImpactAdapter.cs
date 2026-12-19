using Gothic.Core.Const;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Services.Audio;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Adapters.Vob.Item
{
    /// <summary>
    /// On the item next to its Rigidbody: reports when it hits the world (layer Default: the level and VOBs) to
    /// ItemImpactService, which plays the sound. Only a moving item collides - lying and stored items are kinematic.
    /// </summary>
    public class VobItemImpactAdapter : MonoBehaviour
    {
        [Inject] private readonly ItemImpactService _itemImpactService;

        private static bool _warnedMissingService;

        private VobContainer _container;
        private float _nextImpactTime;

        private void OnCollisionEnter(Collision collision)
        {
            if (_itemImpactService == null)
            {
                if (!_warnedMissingService)
                {
                    _warnedMissingService = true;
                    Logger.LogWarning($"{name} has no ItemImpactService injected " +
                                      "(missing SceneScope/self-inspector), its impact sounds are silent",
                        LogCat.Audio);
                }

                return;
            }

            if (Time.time < _nextImpactTime || collision.collider.gameObject.layer != Constants.DefaultLayer ||
                collision.contactCount == 0)
                return;

            _container ??= GetComponentInParent<VobLoader>()?.Container;
            if (_container == null)
                return;

            var contact = collision.GetContact(0);
            // The speed towards the surface: sliding along it is quiet.
            var speed = Mathf.Abs(Vector3.Dot(collision.relativeVelocity, contact.normal));
            if (_itemImpactService.PlayItemHitsWorld(_container, collision.collider, contact.point, contact.normal,
                    speed))
                _nextImpactTime = Time.time + ItemImpactService.MinImpactInterval;
        }
    }
}
