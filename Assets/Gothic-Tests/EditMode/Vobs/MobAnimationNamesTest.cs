using Gothic.Core.Domain.Vobs;
using NUnit.Framework;

namespace Gothic.Tests.EditMode.Vobs
{
    /// <summary>
    /// The mob animation names as HUMANS.MDS and the mobs' own model scripts write them.
    /// </summary>
    public class MobAnimationNamesTest
    {
        [Test]
        public void UserTransition_StandIsMinusOne()
        {
            Assert.AreEqual("T_PILLAR_S1_2_Stand", MobAnimationNames.GetUserTransition("PILLAR", "_", 1, -1));
            Assert.AreEqual("T_Lever_Stand_2_S1", MobAnimationNames.GetUserTransition("Lever", "_", -1, 1));
            Assert.AreEqual("T_BED_FRONT_S0_2_S1", MobAnimationNames.GetUserTransition("BED", "_FRONT_", 0, 1));
        }

        [Test]
        public void UserLoop_WithPosition()
        {
            Assert.AreEqual("S_BED_BACK_S1", MobAnimationNames.GetUserLoop("BED", "_BACK_", 1));
            Assert.AreEqual("S_Lever_S1", MobAnimationNames.GetUserLoop("Lever", "_", 1));
        }

        [Test]
        public void Position_FromSlotName()
        {
            Assert.AreEqual(MobAnimationNames.FrontPosition, MobAnimationNames.GetPosition("ZS_POS0_FRONT"));
            Assert.AreEqual(MobAnimationNames.BackPosition, MobAnimationNames.GetPosition("zs_pos1_back"));
            Assert.AreEqual(MobAnimationNames.NoPosition, MobAnimationNames.GetPosition("ZS_POS0"));
        }

        [Test]
        public void MobOwnNames()
        {
            Assert.AreEqual("T_S0_2_S1", MobAnimationNames.GetMobTransition(0, 1));
            Assert.AreEqual("T_S1_2_Stand", MobAnimationNames.GetMobTransition(1, -1));
            Assert.AreEqual("S_S1", MobAnimationNames.GetMobLoop(1));
        }
    }
}
