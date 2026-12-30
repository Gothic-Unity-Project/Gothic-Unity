using System.Collections.Generic;
using Gothic.Core.Const;
using Gothic.Core.Logging;
using Gothic.Core.Services.Config;
using Reflex.Attributes;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Meshes
{
    /// <summary>
    /// Dynamic point light shadows (GD3D11-like): which lights cast one, and their Unity light's shadow settings.
    /// Two kinds: the lamps and fires closest to the camera (SelectLamps) and the moving lights (the hero's torch or
    /// Light spell, spell projectiles). URP renders their cube shadow every frame, the shaders light the world with
    /// them through URP (GothicShadowLightsFeature).
    /// Owned by StationaryLightsService, which knows the pool: it offers the candidates and marks the slots of the
    /// chosen ones (w &lt; 0). This class only sees Unity lights.
    /// </summary>
    public class StationaryLightShadowsDomain
    {
        /// <summary>
        /// A pooled light that may cast a shadow. Id is the caller's, SelectLamps hands it back.
        /// </summary>
        public struct Candidate
        {
            public int Id;
            public Vector3 Position;
            public float Range;
            public bool IsSpellLight;
            // Set by SelectLamps: closest first.
            internal float SortDistance;
        }

        [Inject] private readonly ConfigService _configService;

        // Option "Shadow range" (slider): from 4 lights within 20 m to 12 within 50 m. Every one draws its surroundings
        // 6 times per frame - with 40 the frame rate tanked.
        private const int _minLamps = 4;
        private const int _maxLamps = 12;
        private const float _minLampDistance = 20f;
        private const float _maxLampDistance = 50f;
        // Geometry closer to the light than this casts no shadow: the lamp's cage casts its bars, not the flame's own
        // mesh around the light.
        private const float _lampNearPlane = 0.05f;

        /// <summary>
        /// Moving lights that cast shadows at once, more stay plain lights.
        /// </summary>
        private const int _maxDynamicLights = 4;
        public const float DynamicLightNearPlane = 0.15f;
        // The torch's own stick and the hand would hide the flame - geometry closer than this casts nothing.
        private const float _heroLightNearPlane = 0.2f;

        // Every light casting a shadow now, lamps and moving ones - GothicShadowLightsFeature finds them among URP's
        // visible lights every frame.
        private readonly HashSet<Light> _shadowLights = new();
        private readonly List<Light> _dynamicLights = new();
        private readonly Dictionary<Light, float> _dynamicNearPlanes = new();
        // The hero light's Unity light (torch, Light spell) - one of the moving lights.
        private Light _heroLight;
        // The Option the moving lights were last set up with - a quality level switch changes it without an event.
        private int _appliedDynamicOption = -1;
        private bool _isDynamicCapLogged;
        private bool _isNoLightShadowsLogged;

        public bool HasShadowLights => _shadowLights.Count > 0;

        public bool IsHeroLightShadowed => _heroLight != null && _shadowLights.Contains(_heroLight);

        private float ShadowRange => Mathf.Clamp01(_configService.GetGothicOption(Constants.IniNames.ShadowRange,
            Constants.IniNames.ShadowRangeDefaultValue));

        /// <summary>
        /// Option "Shadows" (0 off, 1 hard, 2 medium, 3 soft) - 0 while the active URP asset renders no point light
        /// shadows (Quest's Performant, Balanced): the shaders then compile GothicShadowedLights away, a light picked
        /// for a shadow anyway went dark (the pool skips it, nothing else lit it).
        /// </summary>
        private int Option
        {
            get
            {
                var pipeline = UniversalRenderPipeline.asset;
                if (pipeline == null || !pipeline.supportsAdditionalLightShadows)
                {
                    if (!_isNoLightShadowsLogged)
                        Logger.Log($"[StationaryLights] No lamp shadows: '{(pipeline ? pipeline.name : "none")}' " +
                                   "renders no additional light shadows.", LogCat.Vob);
                    _isNoLightShadowsLogged = true;
                    return 0;
                }
                _isNoLightShadowsLogged = false;
                return _configService.Gothic.GetInt(Constants.IniNames.Shadows, Constants.IniNames.ShadowsDefaultValue);
            }
        }

        public bool IsShadowLight(Light light) => _shadowLights.Contains(light);

        /// <summary>
        /// New world: no light casts a shadow. The lamps are gone, but the hero's torch outlives the world - else it
        /// kept its shadow and ForcePixel without being in the list.
        /// </summary>
        public void Reset()
        {
            _shadowLights.Clear();
            foreach (var light in _dynamicLights)
                ResetLight(light);
            _dynamicLights.Clear();
            _dynamicNearPlanes.Clear();
            _isDynamicCapLogged = false;
            _heroLight = null;
        }

        /// <summary>
        /// Before SelectLamps: forgets destroyed lights, the moving ones follow a changed option.
        /// False: shadows are off, no lamp gets one.
        /// </summary>
        public bool PrepareSelection()
        {
            _shadowLights.RemoveWhere(light => light == null);
            PruneDynamicLights();
            var option = Option;
            if (option != _appliedDynamicOption)
                RefreshDynamicLights();
            return option > 0;
        }

        /// <summary>
        /// Reduces the candidates to the lamps that cast a shadow, closest first: as many and as far as the option
        /// "Shadow range" allows.
        /// </summary>
        public void SelectLamps(List<Candidate> candidates, Vector3 cameraPosition)
        {
            var shadowRange = ShadowRange;
            var maxDistance = Mathf.Lerp(_minLampDistance, _maxLampDistance, shadowRange);
            var maxCount = Mathf.RoundToInt(Mathf.Lerp(_minLamps, _maxLamps, shadowRange));

            // Compacted in place, without a lambda: it would capture (allocate) with every rebalance.
            var count = 0;
            for (var i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                var distance = Vector3.Distance(candidate.Position, cameraPosition);
                if (distance - candidate.Range > maxDistance)
                    continue;
                // Spell effects (summoning, fire rain) before lamps - they're short and right next to the hero.
                candidate.SortDistance = candidate.IsSpellLight ? distance - maxDistance : distance;
                candidates[count++] = candidate;
            }
            candidates.RemoveRange(count, candidates.Count - count);
            candidates.Sort((a, b) => a.SortDistance.CompareTo(b.SortDistance));
            if (candidates.Count > maxCount)
                candidates.RemoveRange(maxCount, candidates.Count - maxCount);
        }

        public void SetLampShadow(Light light, bool isOn)
        {
            ApplyShadow(light, isOn, _lampNearPlane);
        }

        /// <summary>
        /// The hero's torch or Light spell, null: none. A moving light that always gets a place (AddDynamicLight).
        /// </summary>
        public void SetHeroLight(Light light)
        {
            if (_heroLight != null && _heroLight != light)
                RemoveDynamicLight(_heroLight);
            _heroLight = light;
            if (light != null)
                AddDynamicLight(light, _heroLightNearPlane);
        }

        public void AddDynamicLight(Light light, float nearPlane)
        {
            if (light == null || _dynamicLights.Contains(light))
                return;
            PruneDynamicLights();
            if (_dynamicLights.Count >= _maxDynamicLights)
            {
                // The hero's torch / Light spell lights the hero's surroundings the whole time - it takes the place of
                // the oldest projectile. A 5th projectile stays a plain light.
                var evicted = light == _heroLight ? _dynamicLights.Find(other => other != _heroLight) : null;
                if (evicted == null)
                {
                    if (!_isDynamicCapLogged)
                        Logger.Log($"[StationaryLights] {_maxDynamicLights} moving shadow lights already - " +
                                   $"'{light.name}' casts no shadow (logged once per world).", LogCat.Vob);
                    _isDynamicCapLogged = true;
                    return;
                }
                RemoveDynamicLight(evicted);
            }

            _dynamicLights.Add(light);
            _dynamicNearPlanes[light] = nearPlane;
            ApplyShadow(light, Option > 0, nearPlane);
        }

        public void RemoveDynamicLight(Light light)
        {
            if (light == null || !_dynamicLights.Remove(light))
                return;
            _dynamicNearPlanes.Remove(light);
            _shadowLights.Remove(light);
            ResetLight(light);
        }

        /// <summary>
        /// The moving lights follow the option "Shadows" (off: none).
        /// </summary>
        public void RefreshDynamicLights()
        {
            _appliedDynamicOption = Option;
            PruneDynamicLights();
            foreach (var light in _dynamicLights)
                ApplyShadow(light, _appliedDynamicOption > 0, _dynamicNearPlanes[light]);
        }

        /// <summary>
        /// Drops destroyed lights (a projectile that hit something) and their near planes.
        /// </summary>
        private void PruneDynamicLights()
        {
            for (var i = _dynamicLights.Count - 1; i >= 0; i--)
            {
                var light = _dynamicLights[i];
                if (light != null)
                    continue;
                // A destroyed light equals null, but it's still a valid dictionary key.
                _dynamicNearPlanes.Remove(light);
                _dynamicLights.RemoveAt(i);
            }
        }

        private void ApplyShadow(Light light, bool isOn, float nearPlane)
        {
            var option = Option;
            light.shadows = !isOn ? LightShadows.None : option == 1 ? LightShadows.Hard : LightShadows.Soft;
            // URP's 8 lights per object: the shadow casting ones first.
            light.renderMode = isOn ? LightRenderMode.ForcePixel : LightRenderMode.Auto;
            light.shadowNearPlane = nearPlane;
            if (isOn)
            {
                light.GetUniversalAdditionalLightData().softShadowQuality =
                    option == 2 ? SoftShadowQuality.Low : SoftShadowQuality.High;
                _shadowLights.Add(light);
            }
            else
            {
                _shadowLights.Remove(light);
            }
        }

        private static void ResetLight(Light light)
        {
            if (light == null)
                return;
            light.shadows = LightShadows.None;
            light.renderMode = LightRenderMode.Auto;
        }
    }
}
