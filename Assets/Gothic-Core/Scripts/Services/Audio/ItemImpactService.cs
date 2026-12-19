using Gothic.Core.Domain.Fight;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Services.Audio
{
    /// <summary>
    /// An item hitting the world makes Gothic's sound for its material on the surface (CS_IHL_[item]_[surface]), like
    /// the engine (OpenGothic DynamicWorld's item hit callback): from a speed change of 0.9 m/s, louder up to 10 m/s.
    /// A dropped sword clanks on stone, a potion clinks on wood, a held blade knocks against a wall. Reported by
    /// VobItemImpactAdapter.
    /// </summary>
    public class ItemImpactService
    {
        [Inject] private readonly GroundSoundService _groundSoundService;

        /// <summary>
        /// Seconds an item stays quiet after a sound: a bouncing or scraping item doesn't rattle.
        /// </summary>
        public const float MinImpactInterval = 0.15f;

        private const float _minImpactSpeed = 0.9f;
        private const float _fullVolumeSpeed = 10f;

        // All items together make at most this many sounds in the time: a dropped pile is one crash, not twenty.
        private const int _maxImpactsPerWindow = 4;
        private const float _impactWindowSeconds = 0.1f;
        private float _windowStart = float.NegativeInfinity;
        private int _windowImpacts;

        // Created on the first impact: items are built while the world loads, the effect's services may not be yet.
        private HitEffectDomain _hitEffectDomain;

        /// <summary>
        /// The item touched the world (surface) with this speed change. Returns whether a sound played.
        /// </summary>
        public bool PlayItemHitsWorld(VobContainer item, Collider surface, Vector3 point, Vector3 normal, float speed)
        {
            if (speed < _minImpactSpeed)
                return false;

            var instance = item?.GetItemInstance();
            if (instance == null || !TryCountImpact())
                return false;

            var material = _groundSoundService.GetSurfaceMaterial(surface, point, normal);
            var volume = Mathf.Clamp01(speed / _fullVolumeSpeed);
            Logger.LogEditor($"[ItemImpact] {item.Vob.Name} hits {material} at {speed:0.0} m/s " +
                             $"(volume {volume:0.00})", LogCat.Audio);

            _hitEffectDomain ??= new HitEffectDomain().Inject();
            _hitEffectDomain.PlayItemHitsLevel(instance.Material, material, point, volume);
            return true;
        }

        private bool TryCountImpact()
        {
            if (Time.time - _windowStart > _impactWindowSeconds)
            {
                _windowStart = Time.time;
                _windowImpacts = 0;
            }

            if (_windowImpacts >= _maxImpactsPerWindow)
                return false;

            _windowImpacts++;
            return true;
        }
    }
}
