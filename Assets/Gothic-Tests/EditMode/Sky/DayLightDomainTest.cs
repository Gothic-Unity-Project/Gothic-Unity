using System;
using Gothic.Core.Domain.Sky;
using Gothic.Core.Models.Sky;
using NUnit.Framework;
using UnityEngine;

namespace Gothic.Tests.EditMode.Sky
{
    /// <summary>
    /// The world's light: the clear sky's color, darker at night and in rain.
    /// </summary>
    public class DayLightDomainTest
    {
        private const float _tolerance = 0.0001f;

        private const float _rainStart = 0.4f;
        private const float _rainEnd = 0.6f;
        private const float _rainRamp = 0.01f;

        private readonly DayLightDomain _dayLight = new();

        [TestCase(0.4f, 0f)]
        [TestCase(0.405f, 0.5f)]
        [TestCase(0.41f, 1f)]
        [TestCase(0.5f, 1f)]
        [TestCase(0.6f, 1f)]
        [TestCase(0.605f, 0.5f)]
        [TestCase(0.61f, 0f)]
        public void RainStrength_RampsUpAndDown(float skyTime, float expected)
        {
            Assert.AreEqual(expected, GetRainStrength(skyTime), _tolerance);
        }

        [TestCase(0f)]
        [TestCase(0.39f)]
        [TestCase(0.62f)]
        [TestCase(1f)]
        public void RainStrength_OutsideTheWindow_IsZero(float skyTime)
        {
            Assert.AreEqual(0f, GetRainStrength(skyTime));
        }

        [Test]
        public void SkippingOutOfRain_LeavesNoRain()
        {
            Assert.AreEqual(1f, GetRainStrength(0.5f), _tolerance);

            // Slept until the next morning.
            Assert.AreEqual(0f, GetRainStrength(0.8f));
        }

        [Test]
        public void ClearSkyColor_BlendsFromThePreviousState()
        {
            var evening = CreateState(state => state.PresetEvening());
            var night = CreateState(state => state.PresetNight0());

            AssertColor(new Color(1f, 185f / 255f, 170f / 255f),
                _dayLight.GetClearSkyColor(evening, night, night.Time));
            AssertColor(new Color(180f / 255f, 145f / 255f, 182.5f / 255f),
                _dayLight.GetClearSkyColor(evening, night, night.Time + night.LerpDuration / 2f));
            AssertColor(new Color(105f / 255f, 105f / 255f, 195f / 255f),
                _dayLight.GetClearSkyColor(evening, night, night.Time + night.LerpDuration * 2f));
        }

        [Test]
        public void ClearDay_KeepsTheSkyColor()
        {
            var day = GetDaySky();

            AssertColor(day, _dayLight.GetDayLight(day, 0f, false));
        }

        [Test]
        public void RainByDay_Is70PercentOfTheDay()
        {
            var day = GetDaySky();

            AssertColor(Scale(day, 0.7f), _dayLight.GetDayLight(day, 1f, false));
        }

        [Test]
        public void RainAtNight_Is70PercentOfTheClearNight()
        {
            var night = GetNightSky();
            var clearNight = _dayLight.GetDayLight(night, 0f, false);
            var rainyNight = _dayLight.GetDayLight(night, 1f, false);

            Assert.Less(rainyNight.grayscale, clearNight.grayscale);
            AssertColor(Scale(clearNight, 0.7f), rainyNight);
        }

        // Up to 0.45 it's night (half the light), from 0.85 on day (all of it).
        [TestCase(0.2f, 0.5f)]
        [TestCase(0.45f, 0.5f)]
        [TestCase(0.65f, 0.75f)]
        [TestCase(0.85f, 1f)]
        [TestCase(1f, 1f)]
        public void NightFactor_StaysWithinItsLimits(float brightness, float expectedFactor)
        {
            var sky = new Color(brightness, brightness, brightness);

            AssertColor(Scale(sky, expectedFactor), _dayLight.GetDayLight(sky, 0f, false));
        }

        [Test]
        public void IndoorWorld_IgnoresSkyAndRain()
        {
            var expected = new Color(0.12f, 0.12f, 0.15f);

            AssertColor(expected, _dayLight.GetDayLight(GetDaySky(), 0f, true));
            AssertColor(expected, _dayLight.GetDayLight(GetNightSky(), 1f, true));
        }

        private float GetRainStrength(float skyTime)
        {
            return _dayLight.GetRainStrength(skyTime, _rainStart, _rainEnd, _rainRamp);
        }

        private Color GetDaySky()
        {
            var day = CreateState(state => state.PresetDay1());
            return _dayLight.GetClearSkyColor(day, day, 0.1f);
        }

        private Color GetNightSky()
        {
            var night = CreateState(state => state.PresetNight1());
            return _dayLight.GetClearSkyColor(night, night, 0.6f);
        }

        private static SkyState CreateState(Action<SkyState> applyPreset)
        {
            var state = new SkyState();
            applyPreset(state);
            return state;
        }

        private static Color Scale(Color color, float factor)
        {
            return new Color(color.r * factor, color.g * factor, color.b * factor);
        }

        private static void AssertColor(Color expected, Color actual)
        {
            Assert.AreEqual(expected.r, actual.r, _tolerance);
            Assert.AreEqual(expected.g, actual.g, _tolerance);
            Assert.AreEqual(expected.b, actual.b, _tolerance);
            Assert.AreEqual(expected.a, actual.a, _tolerance);
        }
    }
}
