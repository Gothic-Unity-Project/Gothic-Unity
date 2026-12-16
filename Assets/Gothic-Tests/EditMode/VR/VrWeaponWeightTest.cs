using Gothic.VR;
using Gothic.VR.Domain.Player;
using NUnit.Framework;

namespace Gothic.Tests.EditMode.VR
{
    /// <summary>
    /// A held weapon lags behind the hand, the less the more strength the hero has above what it needs
    /// (VrWeaponWeightDomain).
    /// </summary>
    public class VrWeaponWeightTest
    {
        private const float _tolerance = 0.0001f;

        [Test]
        public void JustStrongEnough_LagsMost()
        {
            Assert.AreEqual(VRConstants.Melee.OneHandedLagSeconds,
                VrWeaponWeightDomain.GetFollowLagSeconds(false, 1, 30, 30), _tolerance);
            Assert.AreEqual(VRConstants.Melee.TwoHandedLagSeconds,
                VrWeaponWeightDomain.GetFollowLagSeconds(true, 2, 30, 30), _tolerance);
        }

        [Test]
        public void TooWeak_LagsNoMoreThanJustStrongEnough()
        {
            Assert.AreEqual(VRConstants.Melee.OneHandedLagSeconds,
                VrWeaponWeightDomain.GetFollowLagSeconds(false, 1, 10, 80), _tolerance);
        }

        [Test]
        public void StrengthAboveTheRequirement_TakesTheLagOff()
        {
            var span = VRConstants.Melee.OneHandedLagStrengthSpan;
            Assert.AreEqual(VRConstants.Melee.OneHandedLagSeconds / 2f,
                VrWeaponWeightDomain.GetFollowLagSeconds(false, 1, 30 + span / 2, 30), _tolerance);
            Assert.AreEqual(0f, VrWeaponWeightDomain.GetFollowLagSeconds(false, 1, 30 + span, 30), _tolerance);
            Assert.AreEqual(0f, VrWeaponWeightDomain.GetFollowLagSeconds(false, 1, 200, 30), _tolerance);
        }

        [Test]
        public void TwoHandedWeaponInOneHand_LagsTwiceAsMuch()
        {
            Assert.AreEqual(2f * VrWeaponWeightDomain.GetFollowLagSeconds(true, 2, 50, 30),
                VrWeaponWeightDomain.GetFollowLagSeconds(true, 1, 50, 30), _tolerance);
        }

        [Test]
        public void OneHandedWeaponInBothHands_LagsTheSame()
        {
            Assert.AreEqual(VrWeaponWeightDomain.GetFollowLagSeconds(false, 1, 35, 30),
                VrWeaponWeightDomain.GetFollowLagSeconds(false, 2, 35, 30), _tolerance);
        }
    }
}
