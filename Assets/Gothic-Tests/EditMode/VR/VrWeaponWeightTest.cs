using System;
using Gothic.Core.Extensions;
using Gothic.VR.Domain.Player;
using Gothic.VR.Interaction.Components;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Interaction.Simulation;
using Gothic.VR;
using Gothic.VR.Models.Vob;
using NUnit.Framework;
using UnityEngine;

namespace Gothic.Tests.EditMode.VR
{
    /// <summary>
    /// A held weapon's weight: where it sits from its colliders (VrWeaponShape), how strong the hand is by the weapon's
    /// requirement against the hero's attribute (VrWeaponWeightDomain) and how it hangs in the hand
    /// (VrItemWeightSimulation). Balance measured on G2's weapons: a sword (balanced 16 cm before the hand) and a rusty
    /// two-handed axe (42 cm).
    /// </summary>
    public class VrWeaponWeightTest
    {
        private const float _headsetFrame = 1f / 72f;
        private const float _maxTilt = 35f;
        private const float _swordLever = 0.16f;
        private const float _axeLever = 0.42f;

        private static VrItemWeight Sword(float requirementShare)
        {
            return Weight(0.15f, 1, requirementShare, false);
        }

        /// <summary>
        /// isTwoHanded false: a one-handed weapon balanced like the axe, its head as far out.
        /// </summary>
        private static VrItemWeight Axe(float requirementShare, int hands, bool isTwoHanded = false)
        {
            return Weight(0.26f, hands, requirementShare, isTwoHanded);
        }

        private static VrItemWeight Weight(float spread, int hands, float requirementShare, bool isTwoHanded)
        {
            var (hold, swing) = VrWeaponWeightDomain.GetHandStrength(hands, requirementShare, isTwoHanded);
            return new VrItemWeight(Vector3.zero, spread, hold, swing);
        }

        /// <summary>
        /// The hand at rest, level: the lowest and highest angle in the last seconds of it.
        /// </summary>
        private static (float Lowest, float Highest) GetRestRange(VrItemWeight weight, float lever, float seconds,
            float lastSeconds)
        {
            var simulation = new VrItemWeightSimulation();
            var hand = GetDirection(0f);
            var lowest = float.MaxValue;
            var highest = float.MinValue;
            for (var time = 0f; time <= seconds; time += _headsetFrame)
            {
                var direction = simulation.Step(weight, hand, lever, Vector3.zero, _maxTilt, false, _headsetFrame);
                if (time < seconds - lastSeconds)
                    continue;
                var angle = Mathf.Asin(Mathf.Clamp(direction.y, -1f, 1f)) * Mathf.Rad2Deg;
                lowest = Mathf.Min(lowest, angle);
                highest = Mathf.Max(highest, angle);
            }
            return (lowest, highest);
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
        public void MetSwordAndAxe_FollowTheReferenceSwingAlike()
        {
            var sword = GetLagOfLift(Sword(1f), _swordLever, 0.25f);
            var axe = GetLagOfLift(Axe(1f, 1), _axeLever, 0.25f);
            Assert.Less(sword, 3f);
            Assert.Less(axe, 3f);
            Assert.AreEqual(sword, axe, 1.5f);
        }

        [Test]
        public void FasterSwing_LagsBoth()
        {
            Assert.Greater(GetLagOfLift(Sword(1f), _swordLever, 0.15f), 15f);
            Assert.Greater(GetLagOfLift(Axe(1f, 1), _axeLever, 0.15f), 15f);
        }

        [Test]
        public void HalfTheRequirementInOneHand_SinksToTheTiltLimit()
        {
            Run(Axe(0.5f, 1), _axeLever, _ => 0f, 3f, out var axe);
            Assert.AreEqual(-_maxTilt, axe, 1f);
            Run(Sword(0.5f), _swordLever, _ => 0f, 3f, out var sword);
            Assert.AreEqual(-_maxTilt, sword, 1f);
        }

        [Test]
        public void JustBelowTheRequirement_IsLevelButSlow()
        {
            Run(Axe(0.9f, 1), _axeLever, _ => 0f, 3f, out var angle);
            Assert.AreEqual(0f, angle, 1f);
            Assert.Greater(GetLagOfLift(Axe(0.9f, 1), _axeLever, 0.25f),
                GetLagOfLift(Axe(1f, 1), _axeLever, 0.25f) + 10f);
            // A slow lift it still follows.
            Assert.Less(GetLagOfLift(Axe(0.9f, 1), _axeLever, 1f), 3f);
        }

        [Test]
        public void SlightlyTooWeak_DoesNotBob()
        {
            var level = GetRestRange(Axe(0.95f, 1), _axeLever, 6f, 3f);
            Assert.Less(level.Highest - level.Lowest, 3f);
            // A hand just weaker than the pull (95 % of it): sags to where it holds it, without bobbing around there.
            foreach (var lever in new[] { _swordLever, _axeLever })
            {
                var (lowest, highest) = GetRestRange(new VrItemWeight(Vector3.zero, 0.2f, 0.95f), lever, 6f, 3f);
                Assert.Less(highest - lowest, 3f);
                Assert.Less(highest, -5f);
                Assert.GreaterOrEqual(lowest, -_maxTilt - 0.1f);
            }
        }

        [Test]
        public void HalfTheRequirementInBothHands_IsHeldLevelAndFollowsASlowLift()
        {
            Run(Axe(0.5f, 2, true), _axeLever, _ => 0f, 3f, out var angle);
            Assert.AreEqual(0f, angle, 1f);
            Assert.Less(GetLagOfLift(Axe(0.5f, 2, true), _axeLever, 1f), 3f);
        }

        [Test]
        public void SmallestHold_TwoHandedInOneHandAtTheFloor_DoesNotDangle()
        {
            var weight = Axe(VRConstants.Melee.MinStrengthShare, 1, true);
            Assert.AreEqual(VRConstants.Melee.MinStrengthShare * VRConstants.Melee.TwoHandedInOneHandShare,
                weight.HoldTorque, 0.0001f);
            Assert.AreEqual(0f, weight.SwingAcceleration, 0.0001f);
            Run(weight, _axeLever, _ => 0f, 3f, out var angle);
            Assert.AreEqual(-_maxTilt, angle, 1f);
            Assert.LessOrEqual(GetLagOfLift(weight, _axeLever, 0.25f), _maxTilt + 0.1f);
        }

        [Test]
        public void MetAxe_ComesToRestInTheHand()
        {
            Run(Axe(1f, 1), _axeLever, time => Mathf.Lerp(60f, -20f, Mathf.SmoothStep(0f, 1f, time / 0.25f)), 2.5f,
                out var angle);
            Assert.AreEqual(-20f, angle, 2f);
        }

        [Test]
        public void FeelsTheSameAtEveryFrameRate()
        {
            float Lift(float fps)
            {
                return Run(Axe(1f, 1), _axeLever,
                    time => Mathf.Lerp(-60f, 60f, Mathf.SmoothStep(0f, 1f, time / 0.5f)), 0.6f, out _, 1f / fps);
            }

            var atHeadsetRate = Lift(72f);
            Assert.AreEqual(atHeadsetRate, Lift(120f), 4f);
            Assert.AreEqual(atHeadsetRate, Lift(45f), 4f);
        }

        [Test]
        public void LongFrames_StayStable()
        {
            Run(Axe(0.55f, 1), _axeLever, time => time < 1f ? 40f : -10f, 5f, out var axe, 0.1f);
            Assert.LessOrEqual(Mathf.Abs(axe + 10f), _maxTilt + 0.1f);
            Run(Sword(1f), _swordLever, time => time < 1f ? 40f : -10f, 5f, out var sword, 0.1f);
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
                var direction = simulation.Step(Axe(1f, 2), hand, _axeLever, grip, _maxTilt, false, _headsetFrame);
                worst = Mathf.Max(worst, Vector3.Angle(hand, direction));
            }
            Assert.Less(worst, 1f);
        }

        [Test]
        public void HitStop_TakesTheMomentum()
        {
            var simulation = new VrItemWeightSimulation();
            var weight = Axe(1f, 1);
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
            weight.Set(new VrItemWeight(new Vector3(0f, 0f, 0.42f), 0.26f, 0.5f));
            weight.Begin(null);
            var hand = new Pose(Vector3.zero, Quaternion.identity);
            for (var i = 0; i < 216; i++)
                weight.Step(hand, Vector3.zero, Vector3.one, _headsetFrame);
            var hanging = weight.Turn(hand).rotation;
            Assert.Greater(Quaternion.Angle(hanging, Quaternion.identity), 20f);

            weight.Set(new VrItemWeight(new Vector3(0f, 0f, 0.42f), 0.26f, 4.8f));
            weight.Step(hand, new Vector3(0f, 0f, 0.1f), Vector3.one, _headsetFrame);
            Assert.Less(Quaternion.Angle(hanging, weight.Turn(hand).rotation), 5f);
        }

        [Test]
        public void LettingGoWithOneHandInASwing_KeepsTheMomentum()
        {
            // Both hands swing the axe around the vertical axis, 300 degrees per second, while walking the hands forward.
            var axe = new Vector3(0f, 0f, 0.42f);
            var weight = new VrHeldItemWeight();
            weight.Set(new VrItemWeight(axe, 0.26f, 4.3f));
            weight.Begin(null);
            var worst = 0f;
            for (var i = 0; i < 24; i++)
            {
                var hand = new Pose(new Vector3(0f, 0f, 2f * i * _headsetFrame),
                    Quaternion.Euler(0f, 300f * i * _headsetFrame, 0f));
                var isOneHand = i >= 14;
                if (i == 14)
                    weight.Set(new VrItemWeight(axe, 0.26f, 1.44f));
                weight.Step(hand, isOneHand ? Vector3.zero : new Vector3(0f, 0f, 0.1f), Vector3.one, _headsetFrame);
                if (isOneHand && i < 18)
                    worst = Mathf.Max(worst, Quaternion.Angle(weight.Tilt, Quaternion.identity));
            }
            Assert.Less(worst, 8f);
        }

        [Test]
        public void BlockedHand_TakesOffExactlyWhatTheWeightAdded()
        {
            var weight = new VrHeldItemWeight();
            weight.Set(new VrItemWeight(new Vector3(0.05f, 0f, 0.42f), 0.26f, 0.5f));
            weight.Begin(null);
            var hand = new Pose(new Vector3(1f, 1.2f, 0.3f), Quaternion.Euler(10f, 40f, 5f));
            for (var i = 0; i < 72; i++)
                weight.Step(hand, new Vector3(0.01f, 0.02f, -0.1f), Vector3.one, _headsetFrame);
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
                direction = simulation.Step(Axe(1f, 1), hand, _axeLever, Vector3.zero, _maxTilt, false, _headsetFrame);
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
            weight.Set(new VrItemWeight(new Vector3(0f, 0f, 0.5f), 0.3f, 0.2f));
            weight.Begin(null);
            var hand = new Pose(Vector3.zero, Quaternion.identity);
            for (var i = 0; i < 216; i++)
                weight.Step(hand, Vector3.zero, Vector3.one, _headsetFrame);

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
        public void HandStrength_FadesInTowardsTheRequirement()
        {
            var swing = VRConstants.Melee.RefSwingAcceleration * VRConstants.Melee.SwingMargin;
            var met = VrWeaponWeightDomain.GetHandStrength(1, 1f, false);
            Assert.AreEqual(1f, met.HoldTorque, 0.0001f);
            Assert.AreEqual(swing, met.SwingAcceleration, 0.0001f);
            // Continuous: just below the requirement almost the same.
            var almost = VrWeaponWeightDomain.GetHandStrength(1, 0.999f, false);
            Assert.AreEqual(met.HoldTorque, almost.HoldTorque, 0.002f);
            Assert.AreEqual(met.SwingAcceleration, almost.SwingAcceleration, swing * 0.01f);
            Assert.AreEqual(swing * 0.5f, VrWeaponWeightDomain.GetHandStrength(1, 0.9f, false).SwingAcceleration,
                0.0001f);
            var half = VrWeaponWeightDomain.GetHandStrength(1, 0.5f, false);
            Assert.AreEqual(0.5f, half.HoldTorque, 0.0001f);
            Assert.AreEqual(0f, half.SwingAcceleration, 0.0001f);
            var twoHands = VrWeaponWeightDomain.GetHandStrength(2, 1f, true);
            Assert.AreEqual(VRConstants.Melee.TwoHandsHoldFactor, twoHands.HoldTorque, 0.0001f);
            Assert.AreEqual(swing * VRConstants.Melee.TwoHandsHoldFactor, twoHands.SwingAcceleration, 0.0001f);
            var oneHand = VrWeaponWeightDomain.GetHandStrength(1, 1f, true);
            Assert.AreEqual(VRConstants.Melee.TwoHandedInOneHandShare, oneHand.HoldTorque, 0.0001f);
            Assert.AreEqual(swing * VRConstants.Melee.TwoHandedInOneHandShare, oneHand.SwingAcceleration, 0.0001f);
        }

        [Test]
        public void AttributeShare_CurrentOfRequired()
        {
            Assert.AreEqual(1f, ItemInstanceExtension.GetAttributeShare(40, 40), 0.0001f);
            // More than needed doesn't make it lighter than met.
            Assert.AreEqual(1f, ItemInstanceExtension.GetAttributeShare(100, 40), 0.0001f);
            Assert.AreEqual(0.5f, ItemInstanceExtension.GetAttributeShare(20, 40), 0.0001f);
            Assert.AreEqual(0.6f, ItemInstanceExtension.GetAttributeShare(24, 40), 0.0001f);
            Assert.AreEqual(0f, ItemInstanceExtension.GetAttributeShare(-5, 40), 0.0001f);
            // Nothing required: met.
            Assert.AreEqual(1f, ItemInstanceExtension.GetAttributeShare(0, 0), 0.0001f);
            // Just below is not met (the damage cap: share >= 1).
            Assert.Less(ItemInstanceExtension.GetAttributeShare(99, 100), 1f);
        }

        [Test]
        public void HoldShare_AtLeastTheFloor()
        {
            Assert.AreEqual(1f, VrWeaponWeightDomain.GetHoldShare(1f), 0.0001f);
            Assert.AreEqual(0.5f, VrWeaponWeightDomain.GetHoldShare(0.5f), 0.0001f);
            Assert.AreEqual(VRConstants.Melee.MinStrengthShare,
                VrWeaponWeightDomain.GetHoldShare(ItemInstanceExtension.GetAttributeShare(5, 40)), 0.0001f);
        }

        /// <summary>
        /// A light two-handed sword (Gothic 2) and the heaviest axe, a hero who meets their requirement: in one hand a
        /// fast swing leaves them behind, in both hands they follow.
        /// </summary>
        [TestCase(0.27f, 0.34f)]
        [TestCase(0.56f, 0.3f)]
        public void TwoHandedWeapon_IsHandierInBothHands(float lever, float spread)
        {
            var oneHand = Weight(spread, 1, 1f, true);
            var bothHands = Weight(spread, 2, 1f, true);

            Assert.Greater(GetLagOfLift(oneHand, lever, 0.3f), 15f);
            Assert.Less(GetLagOfLift(bothHands, lever, 0.3f), 5f);
        }

        private static VrWeaponShape.Part Box(Vector3 center, Vector3 size)
        {
            return new VrWeaponShape.Part(center, size, size.x * size.y * size.z);
        }

        /// <summary>
        /// A sword: blade, guard and grip along x. Its mass sits close to the hand.
        /// </summary>
        private static VrWeaponShape SwordShape()
        {
            return VrWeaponShape.FromParts(new[]
            {
                Box(new Vector3(0.45f, 0f, 0f), new Vector3(0.80f, 0.04f, 0.01f)),
                Box(new Vector3(0.03f, 0f, 0f), new Vector3(0.02f, 0.14f, 0.03f)),
                Box(new Vector3(-0.05f, 0f, 0f), new Vector3(0.14f, 0.03f, 0.03f))
            });
        }

        /// <summary>
        /// An axe: a long thin handle and a heavy head at its end.
        /// </summary>
        private static VrWeaponShape AxeShape()
        {
            return VrWeaponShape.FromParts(new[]
            {
                Box(new Vector3(0.5f, 0f, 0f), new Vector3(1.0f, 0.03f, 0.03f)),
                Box(new Vector3(0.95f, 0f, 0f), new Vector3(0.15f, 0.25f, 0.04f))
            });
        }

        [Test]
        public void Shape_AxeIsBalancedFarOutAndSwordNearTheHilt()
        {
            var sword = SwordShape();
            var axe = AxeShape();

            Assert.IsTrue(sword.IsValid);
            Assert.IsTrue(axe.IsValid);
            Assert.Less(sword.CenterOfMass.x, 0.3f);
            Assert.Greater(axe.CenterOfMass.x, 0.6f);
            Assert.Greater(axe.CenterOfMass.x, sword.CenterOfMass.x * 2f);
            Assert.AreEqual(0f, axe.CenterOfMass.y, 0.001f);
            Debug.Log($"Shape sword {sword.CenterOfMass.x:0.000} spread {sword.Spread:0.000}, " +
                      $"axe {axe.CenterOfMass.x:0.000} spread {axe.Spread:0.000}");
        }

        [Test]
        public void Shape_CenterOfABoxIsItsCenter()
        {
            var shape = VrWeaponShape.FromParts(new[] { Box(new Vector3(0.3f, 0f, 0f), Vector3.one * 0.1f) });

            Assert.IsTrue(shape.IsValid);
            Assert.AreEqual(0.3f, shape.CenterOfMass.x, 0.001f);
            // 3 * 0.1^2 / 12
            Assert.AreEqual(Mathf.Sqrt(0.0025f), shape.Spread, 0.001f);
        }

        [Test]
        public void Shape_WithoutVolumeIsWeightless()
        {
            Assert.IsFalse(VrWeaponShape.FromParts(new VrWeaponShape.Part[0]).IsValid);
        }
    }
}
