using Gothic.Core.Domain.Npc;
using NUnit.Framework;
using UnityEngine;

namespace Gothic.Tests.EditMode.Npc
{
    /// <summary>
    /// A seated NPC sees the way his body faces: a bench's sit-down turns the root bone around, a chair's doesn't.
    /// Rest pose of a human's BIP01 (HUMANS.MDH): turned 90 degrees around Y, like the standing animations.
    /// </summary>
    public class NpcBodyDirectionTest
    {
        private static readonly Quaternion _rest = Quaternion.Euler(0f, 90f, 0f);
        private static readonly Quaternion _root = Quaternion.Euler(0f, 30f, 0f);

        [Test]
        public void RestPoseFacesTheRoot()
        {
            var forward = NpcBodyDirection.GetForward(_root, _rest, _rest);

            AssertDirection(_root * Vector3.forward, forward);
        }

        [Test]
        public void ChairKeepsTheDirection()
        {
            // t_Chair_S0_2_S1 ends 5 degrees off the rest yaw.
            var seated = Quaternion.Euler(0f, -5f, 0f) * _rest;

            var forward = NpcBodyDirection.GetForward(_root, seated, _rest);

            Assert.Less(Vector3.Angle(_root * Vector3.forward, forward), 10f);
        }

        [Test]
        public void BenchTurnsAround()
        {
            // t_Bench_S0_2_S1 turns BIP01 by about 190 degrees.
            var seated = Quaternion.Euler(0f, 190f, 0f) * _rest;

            var forward = NpcBodyDirection.GetForward(_root, seated, _rest);

            // A 190 degree turn leaves the body 170 degrees from the root's forward (an angle is at most 180).
            Assert.AreEqual(170f, Vector3.Angle(_root * Vector3.forward, forward), 1f);
        }

        [Test]
        public void LeaningBackStaysHorizontal()
        {
            // A body tilted backward (pitch) still faces forward, the result has no height.
            var leaning = Quaternion.Euler(-30f, 0f, 0f) * _rest;

            var forward = NpcBodyDirection.GetForward(Quaternion.identity, leaning, _rest);

            Assert.AreEqual(0f, forward.y, 0.0001f);
            Assert.Less(Vector3.Angle(Vector3.forward, forward), 1f);
        }

        private static void AssertDirection(Vector3 expected, Vector3 actual)
        {
            Assert.Less(Vector3.Angle(expected, actual), 0.1f);
        }
    }
}
