using Gothic.Core.Models.Container;
using Gothic.VR.Domain.Player;
using NUnit.Framework;
using UnityEngine;

namespace Gothic.Tests.EditMode.VR
{
    /// <summary>
    /// "Enemies first" of one swing or punch (VrSparedContactHold): a held companion's contact lands after the hold
    /// time, an enemy hit by the same attack drops it and every companion touched after that, a new attack starts
    /// clean. Who is held at all is FightService.IsFriendInHeroFight's decision (FriendlyFireRuleTest).
    /// </summary>
    public class VrSparedContactHoldTest
    {
        private const float _holdSeconds = 0.15f;

        private VrSparedContactHold _hold;
        private NpcContainer _companion;

        [SetUp]
        public void SetUp()
        {
            _hold = new VrSparedContactHold();
            _companion = new NpcContainer();
        }

        [Test]
        public void HeldContact_LandsOnlyAfterTheHoldTime()
        {
            // The owner asks with "touched before now - hold time": 0.1 s after the touch it still waits, 0.2 s after
            // it lands.
            _hold.Hold(_companion, Vector3.one, 1f, isWeak: true);

            Assert.IsFalse(_hold.TryTakeDue(1.1f - _holdSeconds, out _, out _, out _));
            Assert.IsTrue(_hold.TryTakeDue(1.2f - _holdSeconds, out var npc, out var position, out var isWeak));
            Assert.AreSame(_companion, npc);
            Assert.AreEqual(Vector3.one, position);
            Assert.IsTrue(isWeak);
            Assert.IsTrue(_hold.IsEmpty);
        }

        [Test]
        public void AttackEnd_TakesEveryHeldContact()
        {
            _hold.Hold(_companion, Vector3.zero, 5f, isWeak: false);

            Assert.IsTrue(_hold.TryTakeDue(float.MaxValue, out var npc, out _, out _));
            Assert.AreSame(_companion, npc);
        }

        [Test]
        public void EnemyHit_DropsHeldAndLaterCompanions()
        {
            _hold.Hold(_companion, Vector3.zero, 1f, isWeak: false);
            _hold.OnEnemyHit();
            _hold.Hold(new NpcContainer(), Vector3.zero, 1.05f, isWeak: false);

            Assert.IsTrue(_hold.HasHitEnemy);
            Assert.IsTrue(_hold.IsEmpty);
            Assert.IsFalse(_hold.TryTakeDue(float.MaxValue, out _, out _, out _));
        }

        [Test]
        public void Clear_StartsANewAttack()
        {
            _hold.OnEnemyHit();
            _hold.Clear();
            _hold.Hold(_companion, Vector3.zero, 2f, isWeak: false);

            Assert.IsFalse(_hold.HasHitEnemy);
            Assert.IsFalse(_hold.IsEmpty);
        }
    }
}
