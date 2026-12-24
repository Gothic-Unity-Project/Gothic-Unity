using System.Collections.Generic;
using Gothic.Core.Domain.Npc;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Gothic.Tests.PlayMode
{
    /// <summary>
    /// How far a fleeing NPC may run before a deep drop (NpcFallDomain.GetSafeRunDistance) against boxes: the NPC's
    /// root stands 0.9 m above the ground at the origin and runs along +z. A drop deeper than the safe fall height
    /// (5 m, like FALLDOWN_HEIGHT 500) ends the run. Runs without a Gothic installation.
    /// </summary>
    public class NpcFallDomainTest
    {
        private const float RestHeight = 0.9f;
        private const float SafeFallHeight = 5f;
        private const float MaxDistance = 6f;

        private static readonly Vector3 Root = new(0f, RestHeight, 0f);

        private readonly List<GameObject> _created = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var go in _created)
                Object.DestroyImmediate(go);

            _created.Clear();
        }

        [Test]
        public void FlatGroundIsSafeAllTheWay()
        {
            CreatePlateau(20f);

            Assert.AreEqual(MaxDistance, GetSafeRunDistance(SafeFallHeight), 0.001f);
        }

        [Test]
        public void CliffEndsTheRunBeforeTheEdge()
        {
            CreatePlateau(3.5f);
            CreateBox(new Vector3(0f, -10.1f, 0f), new Vector3(40f, 0.2f, 40f));

            Assert.AreEqual(3f, GetSafeRunDistance(SafeFallHeight), 0.001f);
        }

        [Test]
        public void EdgeRightAheadLeavesNoRun()
        {
            CreatePlateau(0.5f);

            Assert.AreEqual(0f, GetSafeRunDistance(SafeFallHeight), 0.001f);
        }

        [Test]
        public void SurvivableDropIsNoEdge()
        {
            CreatePlateau(3.5f);
            CreateBox(new Vector3(0f, -2.1f, 0f), new Vector3(40f, 0.2f, 40f));

            Assert.AreEqual(MaxDistance, GetSafeRunDistance(SafeFallHeight), 0.001f);
        }

        [Test]
        public void SlopeDownIsFollowedStepByStep()
        {
            // Stairs 0.4 m lower per meter: 2.4 m below the start after six steps, but never more than 0.5 m at once.
            for (var i = 0; i < 9; i++)
                CreateBox(new Vector3(0f, -0.4f * i - 0.1f, i), new Vector3(4f, 0.2f, 1f));

            Assert.AreEqual(MaxDistance, GetSafeRunDistance(0.5f), 0.001f);
        }

        [Test]
        public void WithoutSafeFallHeightNothingLimits()
        {
            CreatePlateau(0.5f);

            Assert.AreEqual(MaxDistance, GetSafeRunDistance(0f), 0.001f);
        }

        private static float GetSafeRunDistance(float safeFallHeight)
        {
            return NpcFallDomain.GetSafeRunDistance(safeFallHeight, Root, RestHeight, Vector3.forward, MaxDistance);
        }

        /// <summary>
        /// Ground at height 0 from behind the NPC to this far in front of it.
        /// </summary>
        private void CreatePlateau(float edgeZ)
        {
            const float back = 10f;
            CreateBox(new Vector3(0f, -0.1f, (edgeZ - back) / 2f), new Vector3(4f, 0.2f, edgeZ + back));
        }

        private void CreateBox(Vector3 center, Vector3 size)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.transform.position = center;
            box.transform.localScale = size;
            _created.Add(box);
            Physics.SyncTransforms();
        }
    }
}
