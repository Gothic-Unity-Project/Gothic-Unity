using Gothic.Core.Models.Vob;
using NUnit.Framework;
using UnityEngine;

namespace Gothic.Tests.EditMode.Vobs
{
    /// <summary>
    /// A lamp's light: 1.4 times its own strength, only outdoor lamps dim by day.
    /// </summary>
    public class LampLightTest
    {
        private const float _tolerance = 0.0001f;
        private static readonly Color _color = new(1f, 0.6f, 0.3f);

        [TestCase(0f, 1f)]
        [TestCase(0.35f, 1f)]
        [TestCase(0.675f, 0.6f)]
        [TestCase(1f, 0.2f)]
        public void DayFactor_FullAtNight_LowAtNoon(float brightness, float expected)
        {
            Assert.AreEqual(expected, LampLight.GetDayFactor(brightness), _tolerance);
        }

        [TestCase(LampPlace.Outdoor, 0.28f)]
        [TestCase(LampPlace.Indoor, 1.4f)]
        [TestCase(LampPlace.Everywhere, 1.4f)]
        public void Intensity_OnlyOutdoorDimsByDay(LampPlace place, float expected)
        {
            var lamp = LampLight.Create(Vector3.zero, 5f, _color, 1f, place, 0.2f);

            Assert.AreEqual(expected, lamp.Intensity, _tolerance);
        }

        [TestCase(1f, 1.4f)]
        [TestCase(1.5f, 2.1f)]
        [TestCase(2f, 2.8f)]
        public void Intensity_ScalesWithTheOwnStrength(float strength, float expected)
        {
            Assert.AreEqual(expected, LampLight.Create(Vector3.zero, 5f, _color, strength).Intensity, _tolerance);
        }

        [Test]
        public void LinearColor_IsTheLinearColorTimesIntensity()
        {
            var lamp = LampLight.Create(Vector3.zero, 5f, _color, 1.5f);

            Assert.AreEqual(_color.linear.r * 2.1f, lamp.LinearColor.r, _tolerance);
            Assert.AreEqual(_color.linear.g * 2.1f, lamp.LinearColor.g, _tolerance);
            Assert.AreEqual(_color.linear.b * 2.1f, lamp.LinearColor.b, _tolerance);
        }

        [TestCase(LampPlace.Outdoor, 0f)]
        [TestCase(LampPlace.Indoor, 1f)]
        [TestCase(LampPlace.Everywhere, 0f)]
        public void ShaderColor_AlphaMarksIndoorLamps(LampPlace place, float expected)
        {
            var lamp = LampLight.Create(Vector3.zero, 5f, _color, 1f, place);

            Assert.AreEqual(expected, lamp.ShaderColor.a, _tolerance);
            Assert.AreEqual(lamp.LinearColor.r, lamp.ShaderColor.r, _tolerance);
        }

        [TestCase(5f, 0.04f)]
        [TestCase(0f, 100f)]
        public void OneOverRangeSqr_IsLimitedForTinyRanges(float range, float expected)
        {
            Assert.AreEqual(expected, LampLight.Create(Vector3.zero, range, _color, 1f).OneOverRangeSqr, _tolerance);
        }

        [Test]
        public void ApplyTo_GivesTheUnityLightTheSameValues()
        {
            var go = new GameObject("LampLightTest");
            try
            {
                var light = go.AddComponent<Light>();
                var lamp = LampLight.Create(Vector3.zero, 5f, _color, 1.5f);

                lamp.ApplyTo(light);

                Assert.AreEqual(lamp.Color, light.color);
                Assert.AreEqual(lamp.Intensity, light.intensity, _tolerance);
                Assert.AreEqual(5f, light.range, _tolerance);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
