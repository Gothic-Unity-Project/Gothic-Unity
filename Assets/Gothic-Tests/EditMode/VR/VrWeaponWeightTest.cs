using System;
using Gothic.VR.Domain.Player;
using Gothic.VR.Interaction.Components;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Models.Vob;
using NUnit.Framework;
using UnityEngine;

namespace Gothic.Tests.EditMode.VR
{
    /// <summary>
    /// A held weapon's weight: its mass from the mesh (VrWeaponShape), the hero's strength (VrWeaponWeightDomain) and
    /// how it hangs in the hand (VrItemWeightSimulation). Measured on G2's weapons: a sword needing 22 strength (1 kg,
    /// balanced 16 cm before the hand) and a rusty two-handed axe needing 40 (4 kg, 42 cm).
    /// </summary>
    public class VrWeaponWeightTest
    {
        private const float _step = 0.02f;
        private const float _maxTilt = 35f;
        private const float _swordLever = 0.16f;
        private const float _axeLever = 0.42f;

        private static VrItemWeight Sword(int strength)
        {
            return new VrItemWeight(1.05f, Vector3.zero, 0.15f, VrWeaponWeightDomain.GetHandTorque(1, strength, 22));
        }

        private static VrItemWeight Axe(int strength, int hands)
        {
            return new VrItemWeight(4.05f, Vector3.zero, 0.26f, VrWeaponWeightDomain.GetHandTorque(hands, strength, 40));
        }

        /// <summary>
        /// The hand turns the weapon up from -60 to +60 degrees within the seconds. The most the weapon stays behind.
        /// </summary>
        private static float GetLagOfLift(VrItemWeight weight, float lever, float seconds)
        {
            return Run(weight, lever, time => Mathf.Lerp(-60f, 60f, Mathf.SmoothStep(0f, 1f, time / seconds)), 2f,
                out _);
        }

        private static float Run(VrItemWeight weight, float lever, Func<float, float> handAngle, float seconds,
            out float endAngle)
        {
            var simulation = new VrItemWeightSimulation();
            var maxBehind = 0f;
            endAngle = 0f;
            for (var time = 0f; time <= seconds; time += _step)
            {
                var hand = GetDirection(handAngle(time));
                var direction = simulation.Step(weight, hand, lever, Vector3.zero, _maxTilt, false, _step);
                endAngle = Mathf.Asin(Mathf.Clamp(direction.y, -1f, 1f)) * Mathf.Rad2Deg;
                maxBehind = Mathf.Max(maxBehind, Vector3.Angle(hand, direction));
            }
            return maxBehind;
        }

        private static Vector3 GetDirection(float angle)
        {
            return new Vector3(0f, Mathf.Sin(angle * Mathf.Deg2Rad), Mathf.Cos(angle * Mathf.Deg2Rad));
        }

        [Test]
        public void SwordTheHeroCanUse_StaysInTheHand()
        {
            Assert.Less(GetLagOfLift(Sword(22), _swordLever, 0.25f), 3f);
        }

        [Test]
        public void HeavyAxeInOneWeakHand_SinksButDoesNotDangle()
        {
            Run(Axe(22, 1), _axeLever, _ => 0f, 3f, out var angle);
            Assert.Less(angle, -20f);
            Assert.GreaterOrEqual(angle, -_maxTilt - 0.1f);
        }

        [Test]
        public void HeavyAxeInBothHands_IsHeldLevel()
        {
            Run(Axe(22, 2), _axeLever, _ => 0f, 3f, out var angle);
            Assert.AreEqual(0f, angle, 1f);
        }

        [Test]
        public void HeavyAxe_FollowsASlowLiftButNotAFastOne()
        {
            Assert.Less(GetLagOfLift(Axe(40, 1), _axeLever, 1f), 5f);
            Assert.Greater(GetLagOfLift(Axe(40, 1), _axeLever, 0.25f), 25f);
        }

        [Test]
        public void MoreStrength_LessBehind()
        {
            Assert.Less(GetLagOfLift(Axe(100, 2), _axeLever, 0.25f), GetLagOfLift(Axe(40, 2), _axeLever, 0.25f));
            Assert.Less(GetLagOfLift(Axe(100, 2), _axeLever, 0.25f), 3f);
        }

        [Test]
        public void HeavyAxe_ComesToRestInTheHand()
        {
            Run(Axe(40, 1), _axeLever, time => Mathf.Lerp(60f, -20f, Mathf.SmoothStep(0f, 1f, time / 0.25f)), 2.5f,
                out var angle);
            Assert.AreEqual(-20f, angle, 2f);
        }

        [Test]
        public void Weightless_IsExactlyInTheHand()
        {
            Assert.AreEqual(0f, GetLagOfLift(default, _axeLever, 0.1f), 0.01f);
        }

        [Test]
        public void HandTorque_GrowsWithStrengthAndBothHands()
        {
            Assert.Greater(VrWeaponWeightDomain.GetHandTorque(1, 60, 40), VrWeaponWeightDomain.GetHandTorque(1, 40, 40));
            Assert.Greater(VrWeaponWeightDomain.GetHandTorque(1, 40, 40), VrWeaponWeightDomain.GetHandTorque(1, 22, 40));
            Assert.Greater(VrWeaponWeightDomain.GetHandTorque(2, 22, 40), VrWeaponWeightDomain.GetHandTorque(1, 22, 40));
        }

        [Test]
        public void Shape_MassAndCenterOfABox()
        {
            // A cube of one liter, 30 cm before the weapon's origin.
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                var toLocal = Matrix4x4.TRS(new Vector3(0.3f, 0f, 0f), Quaternion.identity, Vector3.one);
                var mesh = UnityEngine.Object.Instantiate(cube.GetComponent<MeshFilter>().sharedMesh);
                var vertices = mesh.vertices;
                for (var i = 0; i < vertices.Length; i++)
                    vertices[i] *= 0.1f;
                mesh.vertices = vertices;
                mesh.RecalculateBounds();

                var shape = VrWeaponShape.FromMesh(mesh, toLocal, 3f);
                Assert.AreEqual(3f, shape.Mass, 0.01f);
                Assert.AreEqual(0.3f, shape.CenterOfMass.x, 0.001f);
                UnityEngine.Object.DestroyImmediate(mesh);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cube);
            }
        }
    }
}
