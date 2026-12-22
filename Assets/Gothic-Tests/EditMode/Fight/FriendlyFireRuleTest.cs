using Gothic.Core.Const;
using Gothic.Core.Domain.Fight;
using NUnit.Framework;

namespace Gothic.Tests.EditMode.Fight
{
    /// <summary>
    /// Friendly fire (FriendlyFireRule, Docs/adr/2026-12-22-vr-friendly-fire-companions-only.md): only the hero's party
    /// in a fight is spared. A friendly NPC (Fabio on the ship in The Chronicles Of Myrtana, a Gothic 2 mod), a guard
    /// or a monster (the ship's rats) always takes the full hit, in a fight too; the third hit on a companion within
    /// FriendlyFireDeliberateSeconds is deliberate.
    /// </summary>
    public class FriendlyFireRuleTest
    {
        [Test]
        public void NotInTheParty_OutsideAFight_FullHit()
        {
            Assert.IsNull(FriendlyFireRule.GetSparedKind(isOnHeroSide: false, isSummon: false, isFightingHero: false,
                isFightGoingOn: false));
        }

        [Test]
        public void NotInTheParty_InAFight_FullHit()
        {
            // Friendly attitude or NPCTYPE_FRIEND no longer counts: a friendly NPC next to the fight is hit.
            Assert.IsNull(FriendlyFireRule.GetSparedKind(isOnHeroSide: false, isSummon: false, isFightingHero: false,
                isFightGoingOn: true));
        }

        [Test]
        public void Companion_OutsideAFight_FullHit()
        {
            Assert.IsNull(FriendlyFireRule.GetSparedKind(isOnHeroSide: true, isSummon: false, isFightingHero: false,
                isFightGoingOn: false));
        }

        [Test]
        public void Companion_InAFight_Bump()
        {
            Assert.AreEqual(FriendlyFireRule.Companion, FriendlyFireRule.GetSparedKind(isOnHeroSide: true,
                isSummon: false, isFightingHero: false, isFightGoingOn: true));
        }

        [Test]
        public void Summon_InAFight_Bump()
        {
            Assert.AreEqual(FriendlyFireRule.Summon, FriendlyFireRule.GetSparedKind(isOnHeroSide: true,
                isSummon: true, isFightingHero: false, isFightGoingOn: true));
        }

        [Test]
        public void Summon_OutsideAFight_FullHit()
        {
            Assert.IsNull(FriendlyFireRule.GetSparedKind(isOnHeroSide: true, isSummon: true, isFightingHero: false,
                isFightGoingOn: false));
        }

        [Test]
        public void CompanionFightingTheHero_FullHit()
        {
            Assert.IsNull(FriendlyFireRule.GetSparedKind(isOnHeroSide: true, isSummon: false, isFightingHero: true,
                isFightGoingOn: true));
        }

        [Test]
        public void FirstAndSecondHit_AreBumps()
        {
            var times = FriendlyFireRule.NoHits;
            Assert.IsFalse(FriendlyFireRule.IsDeliberate(times, 10f));
            times = FriendlyFireRule.AddHit(times, 10f);
            Assert.IsFalse(FriendlyFireRule.IsDeliberate(times, 11f));
        }

        [Test]
        public void ThirdHitWithinTheWindow_IsDeliberate()
        {
            var times = FriendlyFireRule.AddHit(FriendlyFireRule.NoHits, 10f);
            times = FriendlyFireRule.AddHit(times, 11f);
            Assert.IsTrue(FriendlyFireRule.IsDeliberate(times, 10f + FightConst.FriendlyFireDeliberateSeconds));
        }

        [Test]
        public void ThirdHitAfterTheWindow_IsABump()
        {
            var times = FriendlyFireRule.AddHit(FriendlyFireRule.NoHits, 10f);
            times = FriendlyFireRule.AddHit(times, 14f);
            Assert.IsFalse(FriendlyFireRule.IsDeliberate(times,
                10f + FightConst.FriendlyFireDeliberateSeconds + 0.1f));
            // The window slides: the hits at 14 s and now make the next one within 5 s of 14 s deliberate.
            times = FriendlyFireRule.AddHit(times, 15.2f);
            Assert.IsTrue(FriendlyFireRule.IsDeliberate(times, 16f));
        }
    }
}
