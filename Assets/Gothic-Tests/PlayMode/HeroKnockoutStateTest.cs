using Gothic.Core.Domain.Npc;
using NUnit.Framework;
using ZenKit.Vobs;

namespace Gothic.Tests.PlayMode
{
    /// <summary>
    /// The hero's state in a save decides whether he lies knocked out after loading, in Gothic.exe and for us.
    /// </summary>
    public class HeroKnockoutStateTest
    {
        [Test]
        public void KnockedOutHeroIsSavedLikeGothic()
        {
            var hero = new Npc();

            NpcKnockoutDomain.SetUnconsciousState(hero);

            AssertState(hero, -4, "ZS_UNCONSCIOUS", true);
            Assert.IsTrue(NpcKnockoutDomain.IsUnconsciousState(hero));
        }

        [Test]
        public void HeroHasNoStateAfterGettingUp()
        {
            var hero = new Npc();
            NpcKnockoutDomain.SetUnconsciousState(hero);

            NpcKnockoutDomain.ClearUnconsciousState(hero);

            AssertState(hero, -1, "", false);
            Assert.IsFalse(NpcKnockoutDomain.IsUnconsciousState(hero));
        }

        [Test]
        public void StateNameWithoutValidStateIsNoKnockout()
        {
            var hero = new Npc();
            NpcKnockoutDomain.SetUnconsciousState(hero);
            // Gothic 2 saves the hero like this after he got up.
            hero.CurrentStateValid = false;

            Assert.IsFalse(NpcKnockoutDomain.IsUnconsciousState(hero));
        }

        [Test]
        public void GettingUpKeepsAnotherState()
        {
            var hero = new Npc { CurrentStateName = "ZS_MAGICSLEEP", CurrentStateIndex = 42, CurrentStateValid = true };

            NpcKnockoutDomain.ClearUnconsciousState(hero);

            Assert.AreEqual("ZS_MAGICSLEEP", hero.CurrentStateName);
            Assert.AreEqual(42, hero.CurrentStateIndex);
            Assert.IsTrue(hero.CurrentStateValid);
        }

        private static void AssertState(INpc hero, int index, string name, bool isValid)
        {
            Assert.AreEqual(index, hero.CurrentStateIndex);
            Assert.AreEqual(name, hero.CurrentStateName);
            Assert.AreEqual(isValid, hero.CurrentStateValid);
            Assert.IsFalse(hero.CurrentStateIsRoutine);
            Assert.AreEqual(index, hero.NextStateIndex);
            Assert.AreEqual(name, hero.NextStateName);
            Assert.IsFalse(hero.NextStateValid);
            Assert.IsFalse(hero.NextStateIsRoutine);
        }
    }
}
