using Gothic.Core.Domain.Vobs;
using Gothic.Core.Models.Vm;
using NUnit.Framework;
using UnityEngine;
using ZenKit.Vobs;

namespace Gothic.Tests.EditMode.Vobs
{
    /// <summary>
    /// zCMover timing, moverState and continued moves like the engine (OpenGothic movetrigger.cpp).
    /// </summary>
    public class MoverMotionRulesTest
    {
        private const float _tolerance = 0.0001f;

        [TestCase("NW_HARBOUR_BOAT_01", true)]
        [TestCase("nw_harbour_boat_02", true)]
        [TestCase("Q308_MOVER_BOAT_01", true)]
        [TestCase("P17_BOAT_03", true)]
        [TestCase("NW_FARM1_MILL_01", false)]
        [TestCase(null, false)]
        public void IsBoat_ByNamePrefix(string name, bool expected)
        {
            Assert.AreEqual(expected, MoverMotionRules.IsBoat(name));
        }

        [Test]
        public void MovingSegment_LengthBySpeedInCmPerMs()
        {
            // 2 m = 200 cm at 0.1 cm/ms: 2000 ms.
            var seconds = MoverMotionRules.GetSegmentSeconds(Vector3.zero, Quaternion.identity,
                new Vector3(0f, 2f, 0f), Quaternion.identity, 0.1f, false);

            Assert.AreEqual(2f, seconds, _tolerance);
        }

        [Test]
        public void RotationSegment_SlowSpeedScaledUp_BoatLess()
        {
            var halfTurn = Quaternion.Euler(0f, 180f, 0f);

            var normal = MoverMotionRules.GetSegmentSeconds(Vector3.zero, Quaternion.identity, Vector3.zero, halfTurn,
                0.001f, false);
            var boat = MoverMotionRules.GetSegmentSeconds(Vector3.zero, Quaternion.identity, Vector3.zero, halfTurn,
                0.001f, true);

            // Half a turn at 0.001 * 300 = 0.3 rotations/s, a boat at 0.001 * 7 = 0.007.
            Assert.AreEqual(0.5f / 0.3f, normal, _tolerance);
            Assert.AreEqual(0.5f / 0.007f, boat, 0.01f);
        }

        [Test]
        public void NoSpeed_NoSegmentTime()
        {
            Assert.AreEqual(0f, MoverMotionRules.GetSegmentSeconds(Vector3.zero, Quaternion.identity, Vector3.one,
                Quaternion.identity, 0f, false));
        }

        [Test]
        public void MoverState_PerMoveAndBehavior()
        {
            Assert.AreEqual(VmGothicEnums.MoverState.Opening,
                MoverMotionRules.GetMoverState(MoverBehavior.Toggle, true, true));
            Assert.AreEqual(VmGothicEnums.MoverState.Closing,
                MoverMotionRules.GetMoverState(MoverBehavior.Toggle, true, false));
            Assert.AreEqual(VmGothicEnums.MoverState.Open,
                MoverMotionRules.GetMoverState(MoverBehavior.OpenTime, false, true));
            Assert.AreEqual(VmGothicEnums.MoverState.Closed,
                MoverMotionRules.GetMoverState(MoverBehavior.OpenTime, false, false));
            Assert.IsNull(MoverMotionRules.GetMoverState(MoverBehavior.Loop, true, true));
        }

        [Test]
        public void RunningMove_OnlyValidSegments()
        {
            Assert.IsTrue(MoverMotionRules.IsRunningMove(VmGothicEnums.MoverState.Opening, 1, 0, 1, 3));
            Assert.IsTrue(MoverMotionRules.IsRunningMove(VmGothicEnums.MoverState.Closing, -1, 0, 2, 3));
            Assert.IsFalse(MoverMotionRules.IsRunningMove(VmGothicEnums.MoverState.Open, 1, 0, 1, 3));
            Assert.IsFalse(MoverMotionRules.IsRunningMove(VmGothicEnums.MoverState.Opening, 1, 0, 2, 3));
            Assert.IsFalse(MoverMotionRules.IsRunningMove(VmGothicEnums.MoverState.Opening, 1, 0, 1, 1));
        }

        [Test]
        public void ResumeDestination_EndOfMove_SingleKeysSegmentEnd()
        {
            Assert.AreEqual(3, MoverMotionRules.GetResumeDestination(MoverBehavior.Toggle, true, 1, 4));
            Assert.AreEqual(0, MoverMotionRules.GetResumeDestination(MoverBehavior.Toggle, false, 1, 4));
            Assert.AreEqual(1, MoverMotionRules.GetResumeDestination(MoverBehavior.SingleKeys, true, 1, 4));
        }

        [Test]
        public void SpeedCurve_SlowTypesEaseOnlyEnds_SegmentTypesEvery()
        {
            Assert.AreEqual(0.5f, MoverMotionRules.ApplySpeedCurve(MoverSpeedType.SlowStartEnd, 0.5f, false, false));
            Assert.AreEqual(0.375f,
                MoverMotionRules.ApplySpeedCurve(MoverSpeedType.SegmentSlowStart, 0.5f, false, false), _tolerance);
            Assert.AreEqual(0.375f,
                MoverMotionRules.ApplySpeedCurve(MoverSpeedType.SlowStart, 0.5f, true, false), _tolerance);
        }

        [Test]
        public void KeepProgress_SameShareOfTheNewTime()
        {
            var (elapsed, duration) = MoverMotionRules.KeepProgress(1f, 4f, 8f);

            Assert.AreEqual(2f, elapsed, _tolerance);
            Assert.AreEqual(8f, duration, _tolerance);
        }
    }
}
