using Gothic.Core.Models.Vob;
using NUnit.Framework;

namespace Gothic.Tests.EditMode.Vobs
{
    /// <summary>
    /// The mob state animation names as HUMANS.MDS and the mobs' own model scripts write them (lookups ignore case).
    /// </summary>
    public class MobStateNamesTest
    {
        [Test]
        public void UserTransition_StandIsMinusOne()
        {
            Assert.AreEqual("T_PILLAR_S1_2_STAND", MobStateNames.GetUserTransitionName("PILLAR", "_", 1, -1));
            Assert.AreEqual("T_Lever_STAND_2_S1", MobStateNames.GetUserTransitionName("Lever", "_", -1, 1));
            Assert.AreEqual("T_BED_FRONT_S0_2_S1", MobStateNames.GetUserTransitionName("BED", "_FRONT_", 0, 1));
        }

        [Test]
        public void UserLoop_WithPosition()
        {
            Assert.AreEqual("S_BED_BACK_S1", MobStateNames.GetUserLoopName("BED", "_BACK_", 1));
            Assert.AreEqual("S_Lever_S1", MobStateNames.GetUserLoopName("Lever", "_", 1));
        }

        [Test]
        public void PositionTag_FromSlotName()
        {
            Assert.AreEqual(MobStateNames.FrontPositionTag, MobStateNames.GetPositionTag("ZS_POS0_FRONT"));
            Assert.AreEqual(MobStateNames.BackPositionTag, MobStateNames.GetPositionTag("zs_pos1_back"));
            Assert.AreEqual(MobStateNames.NoPositionTag, MobStateNames.GetPositionTag("ZS_POS0"));
        }

        [Test]
        public void MobOwnNames()
        {
            Assert.AreEqual("T_S0_2_S1", MobStateNames.GetTransitionName(0, 1));
            Assert.AreEqual("T_S1_2_STAND", MobStateNames.GetTransitionName(1, -1));
            Assert.AreEqual("S_S1", MobStateNames.GetLoopName(1));
        }
    }
}
