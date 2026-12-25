using Gothic.Core.Domain.Vobs;
using NUnit.Framework;

namespace Gothic.Tests.EditMode.Vobs
{
    /// <summary>
    /// One use by the hero moves a self-animating mob one state, like the engine's oCMobInter for the player.
    /// </summary>
    public class MobHeroUseDomainTest
    {
        [Test]
        public void AtRest_GoesUp()
        {
            Assert.AreEqual(0, MobHeroUseDomain.GetFromState(0));
            Assert.AreEqual(1, MobHeroUseDomain.GetTargetState(0, 1));
        }

        [Test]
        public void LeftByNpc_CountsAsRest()
        {
            Assert.AreEqual(0, MobHeroUseDomain.GetFromState(-1));
            Assert.AreEqual(1, MobHeroUseDomain.GetTargetState(-1, 1));
        }

        [Test]
        public void InUsedState_GoesBack()
        {
            // A used mob the hero can't leave there (not final): the engine starts the player's use in reverse.
            Assert.AreEqual(0, MobHeroUseDomain.GetTargetState(1, 1));
            Assert.AreEqual(1, MobHeroUseDomain.GetTargetState(2, 2));
        }

        [Test]
        public void SeveralStates_OneStepPerUse()
        {
            Assert.AreEqual(1, MobHeroUseDomain.GetTargetState(0, 3));
            Assert.AreEqual(1, MobHeroUseDomain.GetTargetState(0, 2));
            Assert.AreEqual(0, MobHeroUseDomain.GetTargetState(1, 2));
        }

        [Test]
        public void SeveralStates_GoingUpAboveOne_ComesBackWithoutWayOut()
        {
            Assert.IsTrue(MobHeroUseDomain.IsComingBack(1, 2, canHeroLeaveAtTarget: false));
            Assert.IsFalse(MobHeroUseDomain.IsComingBack(1, 2, canHeroLeaveAtTarget: true));
        }

        [Test]
        public void NoStateCount_CountsAsOne()
        {
            Assert.AreEqual(1, MobHeroUseDomain.GetTargetState(0, 0));
        }

        [Test]
        public void HeroCanLeaveAtTarget_Stays()
        {
            // T_PILLAR_S1_2_STAND: the pillar stays fallen.
            Assert.IsFalse(MobHeroUseDomain.IsComingBack(0, 1, canHeroLeaveAtTarget: true));
        }

        [Test]
        public void HeroCanNotLeaveAtTarget_ComesBack()
        {
            Assert.IsTrue(MobHeroUseDomain.IsComingBack(0, 1, canHeroLeaveAtTarget: false));
        }

        [Test]
        public void GoingBack_NeverComesBack()
        {
            Assert.IsFalse(MobHeroUseDomain.IsComingBack(1, 0, canHeroLeaveAtTarget: false));
        }

        [Test]
        public void UsedStateWithoutWayIn_IsFinal()
        {
            // The fallen pillar: no t_PILLAR_Stand_2_S1, it can't be lifted again.
            Assert.IsTrue(MobHeroUseDomain.IsFinal(1, canHeroStepInAtState: false));
            Assert.IsTrue(MobHeroUseDomain.IsFinal(2, canHeroStepInAtState: false));
        }

        [Test]
        public void UsedStateWithWayIn_IsNotFinal()
        {
            // A lever without a target (t_Lever_Stand_2_S1) can be pushed back.
            Assert.IsFalse(MobHeroUseDomain.IsFinal(1, canHeroStepInAtState: true));
        }

        [Test]
        public void AtRest_IsNeverFinal()
        {
            Assert.IsFalse(MobHeroUseDomain.IsFinal(0, canHeroStepInAtState: false));
            Assert.IsFalse(MobHeroUseDomain.IsFinal(-1, canHeroStepInAtState: false));
        }
    }
}
