using System;
using Gothic.VR.Domain.Player;
using Gothic.VR.Interaction.Components;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Interaction.Simulation;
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
        private const float _headsetFrame = 1f / 72f;
        private const float _maxTilt = 35f;
        private const float _swordLever = 0.16f;
        private const float _axeLever = 0.42f;

        private static VrItemWeight Sword(int strength)
        {
            return new VrItemWeight(1.05f, Vector3.zero, 0.15f, VrWeaponWeightDomain.GetHandTorque(1, strength, 22, false));
        }

        private static VrItemWeight Axe(int strength, int hands)
        {
            return new VrItemWeight(4.05f, Vector3.zero, 0.26f, VrWeaponWeightDomain.GetHandTorque(hands, strength, 40, false));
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
            out float endAngle, float frame = _headsetFrame)
        {
            var simulation = new VrItemWeightSimulation();
            var maxBehind = 0f;
            endAngle = 0f;
            for (var time = 0f; time <= seconds; time += frame)
            {
                var hand = GetDirection(handAngle(time));
                var direction = simulation.Step(weight, hand, lever, Vector3.zero, _maxTilt, false, frame);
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
        public void FeelsTheSameAtEveryFrameRate()
        {
            float Lift(float fps)
            {
                return Run(Axe(40, 1), _axeLever,
                    time => Mathf.Lerp(-60f, 60f, Mathf.SmoothStep(0f, 1f, time / 0.5f)), 0.6f, out _, 1f / fps);
            }

            var atHeadsetRate = Lift(72f);
            Assert.AreEqual(atHeadsetRate, Lift(120f), 4f);
            Assert.AreEqual(atHeadsetRate, Lift(45f), 4f);
        }

        [Test]
        public void LongFrames_StayStable()
        {
            Run(Axe(22, 1), _axeLever, time => time < 1f ? 40f : -10f, 5f, out var axe, 0.1f);
            Assert.LessOrEqual(Mathf.Abs(axe + 10f), _maxTilt + 0.1f);
            Run(Sword(22), _swordLever, time => time < 1f ? 40f : -10f, 5f, out var sword, 0.1f);
            Assert.AreEqual(-10f, sword, 1f);
        }

        [Test]
        public void SteadyHand_DoesNotSwingTheWeapon()
        {
            // 3 m/s forward without turning, measured at the headset's rate.
            var simulation = new VrItemWeightSimulation();
            var hand = GetDirection(0f);
            var worst = 0f;
            for (var i = 0; i < 72; i++)
            {
                var grip = new Vector3(0f, 0f, 3f * i * _headsetFrame);
                var direction = simulation.Step(Axe(40, 2), hand, _axeLever, grip, _maxTilt, false, _headsetFrame);
                worst = Mathf.Max(worst, Vector3.Angle(hand, direction));
            }
            Assert.Less(worst, 1f);
        }

        [Test]
        public void HitStop_TakesTheMomentum()
        {
            var simulation = new VrItemWeightSimulation();
            var weight = Axe(40, 1);
            var direction = Vector3.zero;
            // A fast swing down, stopped in a body.
            for (var i = 0; i < 12; i++)
                direction = simulation.Step(weight, GetDirection(60f - i * 8f), _axeLever, Vector3.zero, _maxTilt, false,
                    _headsetFrame);
            var stopped = direction;
            for (var i = 0; i < 5; i++)
                direction = simulation.Step(weight, GetDirection(-28f), _axeLever, Vector3.zero, _maxTilt, true,
                    _headsetFrame);
            Assert.AreEqual(0f, Vector3.Angle(stopped, direction), 0.01f);

            // The first frame after it: no kick.
            direction = simulation.Step(weight, GetDirection(-28f), _axeLever, Vector3.zero, _maxTilt, false,
                _headsetFrame);
            Assert.Less(Vector3.Angle(stopped, direction), 2f);
        }

        [Test]
        public void SecondHand_TakesTheWeaponAsItHangs()
        {
            var weight = new VrHeldItemWeight();
            weight.Set(new VrItemWeight(4.05f, new Vector3(0f, 0f, 0.42f), 0.26f, 8f));
            weight.Begin(null);
            var hand = new Pose(Vector3.zero, Quaternion.identity);
            for (var i = 0; i < 216; i++)
                weight.Step(hand, Vector3.zero, Vector3.one, false, _headsetFrame);
            var hanging = weight.Turn(hand).rotation;
            Assert.Greater(Quaternion.Angle(hanging, Quaternion.identity), 20f);

            weight.Set(new VrItemWeight(4.05f, new Vector3(0f, 0f, 0.42f), 0.26f, 80f));
            weight.Step(hand, new Vector3(0f, 0f, 0.1f), Vector3.one, false, _headsetFrame);
            Assert.Less(Quaternion.Angle(hanging, weight.Turn(hand).rotation), 5f);
        }

        [Test]
        public void LettingGoWithOneHandInASwing_KeepsTheMomentum()
        {
            // Both hands swing the axe around the vertical axis, 300 degrees per second, while walking the hands forward.
            var axe = new Vector3(0f, 0f, 0.42f);
            var weight = new VrHeldItemWeight();
            weight.Set(new VrItemWeight(4.05f, axe, 0.26f, 72f));
            weight.Begin(null);
            var worst = 0f;
            for (var i = 0; i < 24; i++)
            {
                var hand = new Pose(new Vector3(0f, 0f, 2f * i * _headsetFrame),
                    Quaternion.Euler(0f, 300f * i * _headsetFrame, 0f));
                var isOneHand = i >= 14;
                if (i == 14)
                    weight.Set(new VrItemWeight(4.05f, axe, 0.26f, 24f));
                weight.Step(hand, isOneHand ? Vector3.zero : new Vector3(0f, 0f, 0.1f), Vector3.one, false,
                    _headsetFrame);
                if (isOneHand && i < 18)
                    worst = Mathf.Max(worst, Quaternion.Angle(weight.Tilt, Quaternion.identity));
            }
            Assert.Less(worst, 8f);
        }

        [Test]
        public void BlockedHand_TakesOffExactlyWhatTheWeightAdded()
        {
            var weight = new VrHeldItemWeight();
            weight.Set(new VrItemWeight(4.05f, new Vector3(0.05f, 0f, 0.42f), 0.26f, 8f));
            weight.Begin(null);
            var hand = new Pose(new Vector3(1f, 1.2f, 0.3f), Quaternion.Euler(10f, 40f, 5f));
            for (var i = 0; i < 72; i++)
                weight.Step(hand, new Vector3(0.01f, 0.02f, -0.1f), Vector3.one, false, _headsetFrame);
            Assert.IsTrue(weight.IsTilted);

            var body = weight.TurnBody(hand);
            // The next physics step: the body is where the last one put it.
            weight.TurnBody(hand);
            var handOfBody = weight.GetHandPoseOfBody(body);
            Assert.Less(Vector3.Distance(hand.position, handOfBody.position), 0.0005f);
            Assert.Less(Quaternion.Angle(hand.rotation, handOfBody.rotation), 0.1f);
        }

        [Test]
        public void BlockedWeapon_PressesBackTowardsTheHand()
        {
            var simulation = new VrItemWeightSimulation();
            var hand = GetDirection(0f);
            var direction = Vector3.zero;
            for (var i = 0; i < 144; i++)
            {
                direction = simulation.Step(Axe(40, 1), hand, _axeLever, Vector3.zero, _maxTilt, false, _headsetFrame);
                // Something holds the head 20 degrees up.
                simulation.Block(GetDirection(20f), 10f);
            }
            var angle = Mathf.Asin(direction.y) * Mathf.Rad2Deg;
            Assert.Less(angle, 11f);
            Assert.Greater(angle, 5f);
        }

        [Test]
        public void Hand_FollowsOnlyALittle()
        {
            var weight = new VrHeldItemWeight();
            weight.Set(new VrItemWeight(5f, new Vector3(0f, 0f, 0.5f), 0.3f, 5f));
            weight.Begin(null);
            var hand = new Pose(Vector3.zero, Quaternion.identity);
            for (var i = 0; i < 216; i++)
                weight.Step(hand, Vector3.zero, Vector3.one, false, _headsetFrame);

            var item = weight.Turn(hand);
            Assert.LessOrEqual(Quaternion.Angle(item.rotation, Quaternion.identity), _maxTilt + 0.1f);
            Assert.LessOrEqual(item.position.magnitude, 0.0301f);
            Assert.LessOrEqual(Quaternion.Angle(weight.GetHandItemRotation(item.rotation), Quaternion.identity), 10.1f);
        }

        [Test]
        public void Weightless_IsExactlyInTheHand()
        {
            Assert.AreEqual(0f, GetLagOfLift(default, _axeLever, 0.1f), 0.01f);
        }

        [Test]
        public void HandTorque_GrowsWithStrengthAndBothHands()
        {
            var enough = VrWeaponWeightDomain.GetHandTorque(1, 40, 40, false);
            var tooWeak = VrWeaponWeightDomain.GetHandTorque(1, 22, 40, false);
            Assert.Greater(VrWeaponWeightDomain.GetHandTorque(1, 60, 40, false), enough);
            Assert.Greater(enough, tooWeak);
            Assert.Greater(VrWeaponWeightDomain.GetHandTorque(2, 22, 40, false), tooWeak);
        }

        /// <summary>
        /// A light two-handed sword (Gothic 2, 1.8 kg) and the heaviest axe (6 kg), a strong hero: in one hand a fast
        /// swing leaves them behind, in both hands they follow.
        /// </summary>
        [TestCase(1.8f, 0.27f, 0.34f)]
        [TestCase(6f, 0.56f, 0.3f)]
        public void TwoHandedWeapon_IsHandierInBothHands(float mass, float lever, float spread)
        {
            var oneHand = new VrItemWeight(mass, Vector3.zero, spread,
                VrWeaponWeightDomain.GetHandTorque(1, 100, 70, true));
            var bothHands = new VrItemWeight(mass, Vector3.zero, spread,
                VrWeaponWeightDomain.GetHandTorque(2, 100, 70, true));

            Assert.Greater(GetLagOfLift(oneHand, lever, 0.3f), 15f);
            Assert.Less(GetLagOfLift(bothHands, lever, 0.3f), 5f);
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
