using System.Collections.Generic;
using Gothic.Core.Const;
using Gothic.Core.Logging;
using Gothic.Core.Models.Vob;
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
    /// Light spell, spell projectiles). URP renders their cube shadow every frame, the shaders light everything
    /// with them from our own list (GothicShadowLightsFeature).
    /// The one set that decides whether a light is in the shadow list or goes through the pool: slot sign, renderer
    /// order and the renderer feature all ask IsShadowLight.
    /// Owned by StationaryLightsService, which knows the pool: it offers the candidates and follows ChangedLights.
    /// This class only sees Unity lights.
    /// </summary>
    public class StationaryLightShadowsDomain
    {
        /// <summary>
        /// A pooled light that may cast a shadow.
        /// </summary>
        public struct Candidate
        {
            public Light Light;
            public LampLight Lamp;
            public bool IsSpellLight;
            // Set by SelectLamps: closest first.
            internal float SortDistance;
        }

        private struct ShadowLight
        {
            public LampLight Lamp;
            public float NearPlane;
            public bool IsMoving;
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
        private const int _maxMovingLights = 4;

        /// <summary>
        /// Shadow casting lights at once. Same as GOTHIC_MAX_SHADOW_LIGHTS in GothicShadows.hlsl.
        /// </summary>
        public const int MaxShadowLights = _maxLamps + _maxMovingLights;

        private const float _movingLightNearPlane = 0.15f;
        // The torch's own stick and the hand would hide the flame - geometry closer than this casts nothing.
        private const float _heroLightNearPlane = 0.2f;

        // The chosen lamps and the moving lights. With shadows off the moving ones stay in here and wait for it.
        private readonly Dictionary<Light, ShadowLight> _shadowLights = new();
        // Oldest first.
        private readonly List<Light> _movingLights = new();
        // The hero light's Unity light (torch, Light spell) - one of the moving lights.
        private Light _heroLight;
        // Option the lights were last set up with - a quality level switch changes it without an event.
        private int _appliedOption = -1;
        // Reused by UpdateLamps() and PruneDestroyedLights().
        private readonly HashSet<Light> _wantedLamps = new();
        private readonly List<Light> _removedLights = new();
        private bool _isMovingCapLogged;
        private bool _isNoLightShadowsLogged;

        /// <summary>
        /// Lights that started or stopped casting a shadow. The owner updates what depends on it and clears the list.
        /// </summary>
        public List<Light> ChangedLights { get; } = new();

        public bool IsOptionChanged => Option != _appliedOption;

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

        public bool IsShadowLight(Light light)
        {
            // Not Unity's null check: a destroyed light is a valid key.
            return _appliedOption > 0 && light is not null && _shadowLights.ContainsKey(light);
        }

        /// <summary>
        /// New world: no light casts a shadow. The lamps are gone, but the hero's torch outlives the world - else it
        /// kept its shadow and ForcePixel without being in the list.
        /// </summary>
        public void Reset()
        {
            foreach (var light in _shadowLights.Keys)
                ResetLight(light);
            _shadowLights.Clear();
            _movingLights.Clear();
            ChangedLights.Clear();
            _isMovingCapLogged = false;
            _heroLight = null;
        }

        /// <summary>
        /// Before UpdateLamps: forgets destroyed lights, all others follow a changed option.
        /// False: shadows are off, no lamp gets one.
        /// </summary>
        public bool PrepareSelection()
        {
            PruneDestroyedLights();
            RefreshOption();
            return _appliedOption > 0;
        }

        /// <summary>
        /// The lamps SelectLamps picks from the candidates (it reduces the list) cast a shadow, all other lamps don't.
        /// </summary>
        public void UpdateLamps(List<Candidate> candidates, Vector3 cameraPosition)
        {
            SelectLamps(candidates, cameraPosition);
            _wantedLamps.Clear();
            foreach (var candidate in candidates)
                _wantedLamps.Add(candidate.Light);

            _removedLights.Clear();
            foreach (var (light, shadowLight) in _shadowLights)
                if (!shadowLight.IsMoving && !_wantedLamps.Contains(light))
                    _removedLights.Add(light);
            foreach (var light in _removedLights)
                RemoveLight(light);

            foreach (var candidate in candidates)
                if (!_shadowLights.ContainsKey(candidate.Light))
                    AddLight(candidate.Light, candidate.Lamp, _lampNearPlane, false);
        }

        /// <summary>
        /// The lamp was unloaded or lost its slot.
        /// </summary>
        public void RemoveLamp(Light light)
        {
            RemoveLight(light);
        }

        /// <summary>
        /// The light's values changed. Lights without a shadow are ignored.
        /// </summary>
        public void UpdateLamp(Light light, LampLight lamp)
        {
            if (light is null || !_shadowLights.TryGetValue(light, out var shadowLight))
                return;
            shadowLight.Lamp = lamp;
            _shadowLights[light] = shadowLight;
        }

        /// <summary>
        /// This frame's shadow casting lights for the shaders, into the caller's arrays (MaxShadowLights long):
        /// position (w = 1/range²) and LampLight.ShaderColor. Returns their count. Call it when a camera renders -
        /// URP's cube shadows follow the moving lights' transforms, so do the positions.
        /// </summary>
        public int FillShadowLights(Light[] lights, Vector4[] positions, Vector4[] colors)
        {
            if (_appliedOption <= 0)
                return 0;

            var count = 0;
            foreach (var (light, shadowLight) in _shadowLights)
            {
                if (count >= MaxShadowLights)
                    break;
                if (light == null || !light.isActiveAndEnabled)
                    continue;

                var lamp = shadowLight.Lamp;
                Vector4 position = shadowLight.IsMoving ? light.transform.position : lamp.Position;
                position.w = lamp.OneOverRangeSqr;
                lights[count] = light;
                positions[count] = position;
                colors[count] = lamp.ShaderColor;
                count++;
            }
            return count;
        }

        /// <summary>
        /// Every frame: forgets moving lights that were destroyed (a projectile that hit something).
        /// </summary>
        public void PruneMovingLights()
        {
            for (var i = _movingLights.Count - 1; i >= 0; i--)
                if (_movingLights[i] == null)
                    RemoveMovingLight(_movingLights[i]);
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
                var distance = Vector3.Distance(candidate.Lamp.Position, cameraPosition);
                if (distance - candidate.Lamp.Range > maxDistance)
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

        /// <summary>
        /// The hero's torch or Light spell, null: none. A moving light that always gets a place (AddMovingLight).
        /// </summary>
        public void SetHeroLight(Light light, LampLight lamp = default)
        {
            if (_heroLight is not null && !ReferenceEquals(_heroLight, light))
                RemoveMovingLight(_heroLight);
            _heroLight = light;
            if (light != null)
                AddMovingLight(light, lamp, _heroLightNearPlane);
        }

        public void AddMovingLight(Light light, LampLight lamp, float nearPlane = _movingLightNearPlane)
        {
            if (light == null || _movingLights.Contains(light))
                return;
            PruneMovingLights();
            RefreshOption();
            if (_movingLights.Count >= _maxMovingLights)
            {
                // The hero's torch / Light spell lights the hero's surroundings the whole time - it takes the place of
                // the oldest projectile. A 5th projectile stays a plain light.
                var evicted = light == _heroLight ? _movingLights[0] : null;
                if (evicted == null)
                {
                    if (!_isMovingCapLogged)
                        Logger.Log($"[StationaryLights] {_maxMovingLights} moving shadow lights already - " +
                                   $"'{light.name}' casts no shadow (logged once per world).", LogCat.Vob);
                    _isMovingCapLogged = true;
                    return;
                }
                RemoveMovingLight(evicted);
            }

            _movingLights.Add(light);
            AddLight(light, lamp, nearPlane, true);
        }

        private void RemoveMovingLight(Light light)
        {
            _movingLights.Remove(light);
            RemoveLight(light);
        }

        private void AddLight(Light light, LampLight lamp, float nearPlane, bool isMoving)
        {
            _shadowLights.Add(light, new ShadowLight { Lamp = lamp, NearPlane = nearPlane, IsMoving = isMoving });
            ApplyShadow(light, nearPlane);
            ChangedLights.Add(light);
        }

        private void RemoveLight(Light light)
        {
            if (light is null || !_shadowLights.Remove(light))
                return;
            if (light == null)
                return;
            ResetLight(light);
            ChangedLights.Add(light);
        }

        /// <summary>
        /// All lights follow the option "Shadows" (off: none).
        /// </summary>
        private void RefreshOption()
        {
            var option = Option;
            if (option == _appliedOption)
                return;
            _appliedOption = option;
            foreach (var (light, shadowLight) in _shadowLights)
            {
                if (light == null)
                    continue;
                ApplyShadow(light, shadowLight.NearPlane);
                ChangedLights.Add(light);
            }
        }

        /// <summary>
        /// Drops all destroyed lights, also lamps.
        /// </summary>
        private void PruneDestroyedLights()
        {
            _removedLights.Clear();
            foreach (var light in _shadowLights.Keys)
                if (light == null)
                    _removedLights.Add(light);
            foreach (var light in _removedLights)
                RemoveMovingLight(light);
        }

        private void ApplyShadow(Light light, float nearPlane)
        {
            if (_appliedOption <= 0)
            {
                ResetLight(light);
                return;
            }

            light.shadows = _appliedOption == 1 ? LightShadows.Hard : LightShadows.Soft;
            // URP's 8 lights per object: the shadow casting ones first.
            light.renderMode = LightRenderMode.ForcePixel;
            light.shadowNearPlane = nearPlane;
            light.GetUniversalAdditionalLightData().softShadowQuality =
                _appliedOption == 2 ? SoftShadowQuality.Low : SoftShadowQuality.High;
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
