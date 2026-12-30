using UnityEngine;

namespace Gothic.Core.Models.Vob
{
    /// <summary>
    /// The light of a lamp, fire, torch or spell, worked out in this one place: its Unity light (objects, NPCs, shadow)
    /// and its shader slot (world, plants) both take their values from here.
    /// </summary>
    public readonly struct LampLight
    {
        // A bit stronger than the Gothic color - the light sum stops at 1 (GothicClampLight), so pools next to each
        // other don't burn out.
        private const float _strengthFactor = 1.4f;

        // Gothic's lights burn all day, but its bright vertex light hid them. Ours are stronger and the sun's shadow
        // leaves 40% - lamps glowed red on shaded walls at noon.
        private const float _dayFactor = 0.2f;
        // Up to this sky brightness (night) outdoor lamps have their full strength.
        private const float _fullStrengthBrightness = 0.35f;

        public readonly Vector3 Position;
        public readonly float Range;
        // Gamma space, like Unity's Light.color.
        public readonly Color Color;
        public readonly float Intensity;
        public readonly LampPlace Place;

        /// <summary>
        /// What URP makes of Color and Intensity (GraphicsSettings: lights use linear intensity).
        /// </summary>
        public Color LinearColor => Color.linear * Intensity;

        /// <summary>
        /// 1/range², what the shaders' falloff takes.
        /// </summary>
        public float OneOverRangeSqr => 1f / Mathf.Max(0.01f, Range * Range);

        /// <summary>
        /// The color the shaders take: LinearColor, alpha 1 = an indoor light, it doesn't light outdoor surfaces.
        /// </summary>
        public Color ShaderColor
        {
            get
            {
                var color = LinearColor;
                color.a = Place == LampPlace.Indoor ? 1f : 0f;
                return color;
            }
        }

        private LampLight(Vector3 position, float range, Color color, float intensity, LampPlace place)
        {
            Position = position;
            Range = range;
            Color = color;
            Intensity = intensity;
            Place = place;
        }

        /// <summary>
        /// strength: the lamp's own, 1 = a Gothic lamp. dayFactor (GetDayFactor): only outdoor lamps dim by it.
        /// </summary>
        public static LampLight Create(Vector3 position, float range, Color color, float strength,
            LampPlace place = LampPlace.Everywhere, float dayFactor = 1f)
        {
            var intensity = strength * _strengthFactor;
            if (place == LampPlace.Outdoor)
                intensity *= dayFactor;
            return new LampLight(position, range, color, intensity, place);
        }

        /// <summary>
        /// How strong outdoor lamps are at this sky brightness (0..1): 1 at night, 0.2 at noon.
        /// </summary>
        public static float GetDayFactor(float brightness)
        {
            return Mathf.Lerp(1f, _dayFactor, Mathf.InverseLerp(_fullStrengthBrightness, 1f, brightness));
        }

        /// <summary>
        /// The position stays the light's transform.
        /// </summary>
        public void ApplyTo(Light light)
        {
            light.color = Color;
            light.intensity = Intensity;
            light.range = Range;
        }
    }
}
