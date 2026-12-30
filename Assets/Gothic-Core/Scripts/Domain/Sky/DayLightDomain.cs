using Gothic.Core.Extensions;
using Gothic.Core.Models.Sky;
using UnityEngine;

namespace Gothic.Core.Domain.Sky
{
    /// <summary>
    /// How bright the world is: only from the sky time, the clear sky's states and the rain window. Nothing is
    /// remembered between calls, so a time skip or another world can't leave an old value behind.
    /// Sky time: 0..1, 0 = noon.
    /// </summary>
    public class DayLightDomain
    {
        // The light of indoor worlds (no sun, no fog): dark - mines are lit by their lamps (lightmaps), fires and the
        // hero's torch/Light spell, not by a sky (0.25 lit the Old Mine's rock like a cloudy day).
        private static readonly Color _indoorLight = new(0.12f, 0.12f, 0.15f);

        // Darker nights, so lamps and fires stand out (GD3D11-like): the sky's polyColor (Gothic's day light) at night
        // (brightness ~0.43) lights the world at _nightLightFactor of it; day and dusk (from ~0.85) stay as they are.
        private const float _nightLightFactor = 0.5f;
        private const float _nightBrightness = 0.45f;
        private const float _duskBrightness = 0.85f;
        // Rain and thunderstorms: the world's light at full rain (clouds).
        private const float _rainLightFactor = 0.7f;


        /// <summary>
        /// 0 = dry, 1 = full rain: rises from the window's start, falls from its end, each over rampDuration.
        /// </summary>
        public float GetRainStrength(float skyTime, float start, float end, float rampDuration)
        {
            return Mathf.Clamp01(Mathf.Min(skyTime - start, end + rampDuration - skyTime) / rampDuration);
        }

        /// <summary>
        /// The clear sky's light (polyColor) while the sky changes from the previous to the current state.
        /// </summary>
        public Color GetClearSkyColor(SkyState previous, SkyState current, float skyTime)
        {
            return Color.Lerp(previous.PolyColor.ToUnityColor(255) / 255f, current.PolyColor.ToUnityColor(255) / 255f,
                (skyTime - current.Time) / current.LerpDuration);
        }

        /// <summary>
        /// The clear sky's light, darker at night and in rain. Indoor worlds (e.g. G1's Old Mine, Orc Temple) have no
        /// day, night or rain - like in Gothic.
        /// </summary>
        public Color GetDayLight(Color clearSkyColor, float rainStrength, bool isIndoorWorld)
        {
            if (isIndoorWorld)
                return _indoorLight;

            var nightFactor = Mathf.Lerp(_nightLightFactor, 1f,
                Mathf.InverseLerp(_nightBrightness, _duskBrightness, clearSkyColor.grayscale));
            var rainFactor = Mathf.Lerp(1f, _rainLightFactor, rainStrength);
            var dayLight = clearSkyColor * (nightFactor * rainFactor);
            dayLight.a = 1f;
            return dayLight;
        }
    }
}
