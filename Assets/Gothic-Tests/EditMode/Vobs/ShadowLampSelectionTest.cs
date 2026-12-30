using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Domain.Meshes;
using Gothic.Core.Models.Vob;
using NUnit.Framework;
using UnityEngine;

namespace Gothic.Tests.EditMode.Vobs
{
    /// <summary>
    /// Which lamps cast a shadow: closest first, spells before lamps, at most 10 lights with the moving ones.
    /// The camera stands at 0, the lamps on the x axis.
    /// </summary>
    public class ShadowLampSelectionTest
    {
        private const float _maxDistance = 20f;

        [Test]
        public void ClosestFirst()
        {
            AssertSelected(10, new[] { 1f, 5f, 9f }, Lamp(9f), Lamp(1f), Lamp(5f));
        }

        [Test]
        public void SpellLightsBeforeLamps()
        {
            AssertSelected(10, new[] { 8f, 15f, 1f }, Lamp(1f), Lamp(15f, isSpellLight: true),
                Lamp(8f, isSpellLight: true));
        }

        [Test]
        public void MoreThanTheLimit_FarthestDropOut()
        {
            AssertSelected(2, new[] { 1f, 2f }, Lamp(3f), Lamp(2f), Lamp(4f), Lamp(1f));
        }

        [Test]
        public void TooFar_IsMeasuredToTheEdgeOfTheRange()
        {
            AssertSelected(10, new[] { 24f }, Lamp(24f, range: 5f), Lamp(26f, range: 5f));
        }

        [Test]
        public void TinyLamps_CastNoShadow()
        {
            AssertSelected(10, new[] { 2f }, Lamp(1f, range: 0.99f), Lamp(2f, range: 1f));
        }

        [Test]
        public void SpotLamps_CastNoShadow()
        {
            AssertSelected(10, new[] { 2f }, Lamp(1f, type: LightType.Spot), Lamp(2f));
        }

        [TestCase(0f, 0, 4)]
        [TestCase(0.75f, 0, 8)]
        [TestCase(1f, 0, 10)]
        [TestCase(1f, 1, 9)]
        [TestCase(1f, 4, 6)]
        [TestCase(0.75f, 2, 8)]
        [TestCase(0.75f, 4, 6)]
        [TestCase(0f, 4, 4)]
        public void MaxLampCount_LeavesPlacesForMovingLights(float shadowRange, int movingLights, int expected)
        {
            Assert.AreEqual(expected, StationaryLightShadowsDomain.GetMaxLampCount(shadowRange, movingLights));
        }

        private static StationaryLightShadowsDomain.Candidate Lamp(float x, float range = 5f,
            bool isSpellLight = false, LightType type = LightType.Point)
        {
            return new StationaryLightShadowsDomain.Candidate
            {
                Lamp = LampLight.Create(new Vector3(x, 0f, 0f), range, Color.white, 1f),
                Type = type,
                IsSpellLight = isSpellLight
            };
        }

        private static void AssertSelected(int maxCount, float[] expected,
            params StationaryLightShadowsDomain.Candidate[] lamps)
        {
            var candidates = new List<StationaryLightShadowsDomain.Candidate>(lamps);

            StationaryLightShadowsDomain.SelectLamps(candidates, Vector3.zero, _maxDistance, maxCount);

            CollectionAssert.AreEqual(expected, candidates.Select(candidate => candidate.Lamp.Position.x));
        }
    }
}
