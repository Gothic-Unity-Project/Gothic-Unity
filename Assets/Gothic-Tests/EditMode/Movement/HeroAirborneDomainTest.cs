using Gothic.Core.Domain.Movement;
using Gothic.Core.Models.Movement;
using NUnit.Framework;
using UnityEngine;

namespace Gothic.Tests.EditMode.Movement
{
    /// <summary>
    /// The hero's airborne phases and the drop of a landing (HeroAirborneDomain): measured from the highest point,
    /// no landing for steps and slow lifts, teleports dropped, falls flat (lying landing) deeper than 2 m - on his back
    /// when he went over the edge backwards. The damage isn't the domain's: only Height counts for it.
    /// </summary>
    public class HeroAirborneDomainTest
    {
        private const float _dt = 1f / 72f;
        private const float _gravity = 9.81f;
        private const float _maxFallSpeed = 20f;
        // FALLDOWN_HEIGHT of humans: a jump falls flat only this far below its take-off.
        private const float _safeHeight = 5f;
        // From this horizontal speed the hero runs (VR: halfway between walking and running).
        private const float _runSpeed = 2.5f;

        private HeroAirborneDomain _domain;
        // The platform's ground snap (the XRI rig's 0.3 m).
        private float _groundSnapHeight;
        private HeroLanding _landing;
        private int _landings;
        private int _falls;
        private int _lyingFalls;
        private int _teleports;
        // Horizontal movement per second while falling (walking off an edge), and where the hero faces.
        private Vector3 _moveVelocity;
        private Vector3 _forward;
        private Vector3 _feet;

        [SetUp]
        public void SetUp()
        {
            _domain = new HeroAirborneDomain();
            _groundSnapHeight = 0.3f;
            _landing = default;
            _landings = 0;
            _falls = 0;
            _lyingFalls = 0;
            _teleports = 0;
            _moveVelocity = Vector3.zero;
            _forward = Vector3.forward;
            _feet = Vector3.zero;
        }

        private void Tick(float feetY, bool isGrounded, bool isJumping = false, float dt = _dt)
        {
            _feet = new Vector3(_feet.x, feetY, _feet.z) + _moveVelocity * dt;
            var sample = new HeroBodySample(_feet, _forward, isGrounded, isJumping, false, false, _gravity,
                _maxFallSpeed, _groundSnapHeight, _runSpeed, dt, isGrounded, Vector3.up);
            switch (_domain.Tick(sample, _safeHeight, out var landing))
            {
                case HeroAirEvent.Landed:
                    _landings++;
                    _landing = landing;
                    break;
                case HeroAirEvent.FallStarted:
                    _falls++;
                    break;
                case HeroAirEvent.LyingFallStarted:
                    _lyingFalls++;
                    break;
                case HeroAirEvent.TeleportDetected:
                    _teleports++;
                    break;
            }
        }

        private void Stand(float feetY, int frames = 5)
        {
            for (var i = 0; i < frames; i++)
                Tick(feetY, true);
        }

        /// <summary>
        /// Free fall (terminal speed capped) from y with a start speed up, until the ground.
        /// </summary>
        private void FallTo(float y, float groundY, float velocityY = 0f, bool isJumping = false, float dt = _dt)
        {
            for (var i = 0; i < 100000 && y > groundY; i++)
            {
                velocityY = Mathf.Max(velocityY - _gravity * dt, -_maxFallSpeed);
                y = Mathf.Max(y + velocityY * dt, groundY);
                Tick(y, y <= groundY, isJumping && y > groundY, dt);
            }
            _moveVelocity = Vector3.zero;
            Stand(groundY, 2);
        }

        private static void AssertVector(Vector3 expected, Vector3 actual)
        {
            Assert.AreEqual(0f, Vector3.Distance(expected, actual), 0.01f, $"expected {expected}, was {actual}");
        }

        [Test]
        public void JumpOnFlatGroundLandsAsJumpWithItsOwnHeight()
        {
            Stand(0f);
            Tick(0f, true, true);
            Assert.AreEqual(HeroAirPhase.Jumping, _domain.Phase);
            FallTo(0f, 0f - 0.0001f, 3f, true);

            Assert.AreEqual(1, _landings);
            Assert.IsTrue(_landing.IsJump);
            Assert.IsFalse(_landing.IsLying);
            Assert.AreEqual(0, _falls);
            Assert.AreEqual(0.46f, _landing.Height, 0.05f);
        }

        /// <summary>
        /// Taken at running speed: Gothic's running jump (the leap) from the take-off until the landing, its take-off
        /// velocity (the leap's direction) as long.
        /// </summary>
        [Test]
        public void JumpAtRunningSpeedIsARunningJumpUntilTheLanding()
        {
            _moveVelocity = Vector3.forward * 4f;
            Stand(0f);
            Tick(0f, true, true);
            Assert.AreEqual(HeroAirPhase.Jumping, _domain.Phase);
            Assert.IsTrue(_domain.IsRunningJump);
            AssertVector(Vector3.forward * 4f, _domain.TakeOffVelocity);
            Tick(0.05f, false, true);
            Assert.IsTrue(_domain.IsRunningJump);
            AssertVector(Vector3.forward * 4f, _domain.TakeOffVelocity);
            FallTo(0.05f, 0f - 0.0001f, 3f, true);

            Assert.AreEqual(1, _landings);
            Assert.IsTrue(_landing.IsJump);
            Assert.IsFalse(_domain.IsRunningJump);
            AssertVector(Vector3.zero, _domain.TakeOffVelocity);
        }

        /// <summary>
        /// The leap goes where he ran at the take-off: turning the stick in the air doesn't change it.
        /// </summary>
        [Test]
        public void TakeOffVelocityIsTheRunAtTheTakeOff()
        {
            var run = new Vector3(3f, 0f, -3f);
            _moveVelocity = run;
            Stand(0f);
            Tick(0f, true, true);
            _moveVelocity = Vector3.left * 1f;
            Tick(0.05f, false, true);
            Tick(0.1f, false, true);

            Assert.IsTrue(_domain.IsRunningJump);
            AssertVector(run, _domain.TakeOffVelocity);
        }

        [Test]
        public void JumpAtWalkingSpeedIsNoRunningJump()
        {
            _moveVelocity = Vector3.forward * 1.2f;
            Stand(0f);
            Tick(0f, true, true);

            Assert.AreEqual(HeroAirPhase.Jumping, _domain.Phase);
            Assert.IsFalse(_domain.IsRunningJump);
            AssertVector(Vector3.forward * 1.2f, _domain.TakeOffVelocity);
        }

        [Test]
        public void RunningOffAnEdgeIsNoRunningJump()
        {
            _moveVelocity = Vector3.forward * 4f;
            Stand(3f);
            Tick(2.9f, false);
            Tick(2.6f, false);

            Assert.AreEqual(HeroAirPhase.Falling, _domain.Phase);
            Assert.IsFalse(_domain.IsRunningJump);
            AssertVector(Vector3.zero, _domain.TakeOffVelocity);
        }

        [Test]
        public void SmallFallLandsStanding()
        {
            Stand(1.5f);
            FallTo(1.5f, 0f);

            Assert.AreEqual(1, _falls);
            Assert.AreEqual(0, _lyingFalls);
            Assert.AreEqual(1, _landings);
            Assert.IsFalse(_landing.IsJump);
            Assert.IsFalse(_landing.IsLying);
            Assert.AreEqual(1.5f, _landing.Height, 0.01f);
        }

        /// <summary>
        /// Within FALLDOWN_HEIGHT (5 m) but deeper than 2 m: flat on his face and a lying landing - the damage, 0 here,
        /// is HeroFallService's from Height alone.
        /// </summary>
        [Test]
        public void ThreeMetersFallFlatAndLandLying()
        {
            Stand(3f);
            FallTo(3f, 0f);

            Assert.AreEqual(1, _lyingFalls);
            Assert.IsTrue(_landing.IsLying);
            Assert.IsFalse(_landing.IsBackwards);
            Assert.AreEqual(3f, _landing.Height, 0.01f);
        }

        [Test]
        public void WalkingBackwardsOffAnEdgeLandsOnTheBack()
        {
            Stand(3f);
            _moveVelocity = Vector3.back * 1.2f;
            Stand(3f);
            FallTo(3f, 0f);

            Assert.IsTrue(_landing.IsLying);
            Assert.IsTrue(_landing.IsBackwards);
        }

        [Test]
        public void WalkingForwardsOffAnEdgeLandsOnTheFace()
        {
            Stand(3f);
            _moveVelocity = Vector3.forward * 1.2f;
            Stand(3f);
            FallTo(3f, 0f);

            Assert.IsTrue(_landing.IsLying);
            Assert.IsFalse(_landing.IsBackwards);
        }

        [Test]
        public void FiftyMetersAtTerminalSpeedAreMeasuredNotCapped()
        {
            Stand(50f);
            FallTo(50f, 0f);

            Assert.AreEqual(0, _teleports);
            Assert.IsTrue(_landing.IsLying);
            Assert.AreEqual(50f, _landing.Height, 0.01f);
        }

        [Test]
        public void HitchesDontLookLikeTeleports()
        {
            Stand(30f);
            FallTo(30f, 0f, dt: 0.25f);

            Assert.AreEqual(0, _teleports);
            Assert.AreEqual(30f, _landing.Height, 0.01f);
        }

        /// <summary>
        /// The VR jump's rise (1 m) doesn't count for falling flat: 1.5 m below the take-off is 2.5 m below the top,
        /// but he lands on his feet - the damage height is still from the top.
        /// </summary>
        [Test]
        public void RunningJumpDownASlopeLandsOnHisFeet()
        {
            Stand(0f);
            Tick(0f, true, true);
            FallTo(0f, -1.5f, 4.43f, true);

            Assert.AreEqual(0, _falls);
            Assert.AreEqual(0, _lyingFalls);
            Assert.IsTrue(_landing.IsJump);
            Assert.IsFalse(_landing.IsLying);
            Assert.AreEqual(2.5f, _landing.Height, 0.05f);
        }

        /// <summary>
        /// A jump falls flat only deeper than FALLDOWN_HEIGHT below its take-off (OpenGothic): 3.5 m down a steep
        /// slope is a jump landing on his feet, though a walk off the same edge would land lying (2 m).
        /// </summary>
        [Test]
        public void JumpDownASteepSlopeLandsOnHisFeet()
        {
            Stand(0f);
            Tick(0f, true, true);
            FallTo(0f, -3.5f, 4.43f, true);

            Assert.AreEqual(0, _lyingFalls);
            Assert.IsTrue(_landing.IsJump);
            Assert.IsFalse(_landing.IsLying);
            Assert.AreEqual(4.5f, _landing.Height, 0.05f);
        }

        [Test]
        public void JumpOffASixMeterLedgeLandsLying()
        {
            Stand(6f);
            Tick(6f, true, true);
            FallTo(6f, 0f, 4.43f, true);

            Assert.AreEqual(1, _falls);
            Assert.AreEqual(1, _lyingFalls);
            Assert.IsFalse(_landing.IsJump);
            Assert.IsTrue(_landing.IsLying);
            Assert.AreEqual(7f, _landing.Height, 0.05f);
        }

        [Test]
        public void JumpOffALedgeBecomesAFallFromTheJumpsTop()
        {
            Stand(10f);
            Tick(10f, true, true);
            FallTo(10f, 0f, 3f, true);

            Assert.AreEqual(1, _falls);
            Assert.IsFalse(_landing.IsJump);
            Assert.IsTrue(_landing.IsLying);
            Assert.AreEqual(10.46f, _landing.Height, 0.05f);
        }

        /// <summary>
        /// A hitch: the fall begins and lands in the next step, 3 m lower - the air never checked the lying depth, the
        /// landing does (on his back, he went over the edge backwards).
        /// </summary>
        [Test]
        public void FallPastTheLyingDepthInOneStepLandsLying()
        {
            Stand(3f);
            _moveVelocity = Vector3.back * 1.2f;
            Stand(3f);
            Tick(2.5f, false, dt: 0.25f);
            Assert.AreEqual(HeroAirPhase.Falling, _domain.Phase);
            Tick(0f, true, dt: 0.25f);

            Assert.AreEqual(0, _teleports);
            Assert.AreEqual(0, _lyingFalls);
            Assert.AreEqual(1, _landings);
            Assert.IsTrue(_landing.IsLying);
            Assert.IsTrue(_landing.IsBackwards);
            Assert.AreEqual(3f, _landing.Height, 0.01f);
        }

        /// <summary>
        /// A jump that lands in one step deeper than FALLDOWN_HEIGHT below its take-off lands lying, not as a jump.
        /// </summary>
        [Test]
        public void JumpPastFalldownHeightInOneStepLandsLying()
        {
            Stand(6f);
            Tick(6f, true, true);
            Assert.AreEqual(HeroAirPhase.Jumping, _domain.Phase);
            Tick(0f, true, dt: 0.3f);

            Assert.AreEqual(0, _teleports);
            Assert.AreEqual(1, _landings);
            Assert.IsTrue(_landing.IsLying);
            Assert.IsFalse(_landing.IsJump);
            Assert.AreEqual(6f, _landing.Height, 0.01f);
        }

        /// <summary>
        /// A slide is no fall (HeroSlideService - the platform counts the sliding hero as grounded): 2 m down a steep
        /// slope and off its edge, the drop counts from the edge, not from where the slide began. The platform's
        /// grounded grace after the edge (XRI: 0.12 s) only lowers that start by the few cm fallen in it.
        /// </summary>
        [Test]
        public void SlideOffAnEdgeFallsFromTheEdge()
        {
            Stand(10f);
            // Down a 60 deg slope at 6 m/s, on the ground: 3 m/s across, 5.2 m/s down.
            _moveVelocity = Vector3.forward * 3f;
            var y = 10f;
            while (y > 8f)
            {
                y = Mathf.Max(y - 5.2f * _dt, 8f);
                Tick(y, true);
            }
            Assert.AreEqual(HeroAirPhase.Grounded, _domain.Phase);

            // Off the edge: the slide has ended, the grace still reports ground, then the fall 4 m down.
            var velocityY = 0f;
            for (var time = 0f; time < 0.12f; time += _dt)
            {
                velocityY -= _gravity * _dt;
                y += velocityY * _dt;
                Tick(y, true);
            }
            FallTo(y, 4f, velocityY);

            Assert.AreEqual(0, _teleports);
            Assert.AreEqual(1, _falls);
            Assert.AreEqual(1, _landings);
            Assert.IsTrue(_landing.IsLying);
            Assert.AreEqual(4f, _landing.Height, 0.1f);
        }

        [Test]
        public void SteppingOffASmallEdgeIsNoLanding()
        {
            Stand(0.2f);
            FallTo(0.2f, 0f);

            Assert.AreEqual(0, _falls);
            Assert.AreEqual(0, _landings);
        }

        /// <summary>
        /// The small edge is no step only by the platform's ground snap: without one the drop is a fall.
        /// </summary>
        [Test]
        public void WithoutGroundSnapASmallEdgeIsAFall()
        {
            _groundSnapHeight = 0f;
            Stand(0.2f);
            FallTo(0.2f, 0f);

            Assert.AreEqual(1, _falls);
            Assert.AreEqual(1, _landings);
            Assert.AreEqual(0.2f, _landing.Height, 0.01f);
        }

        [Test]
        public void SlowLiftIsNoFall()
        {
            Stand(10f);
            var y = 10f;
            for (var i = 0; i < 72 * 5; i++)
            {
                y -= 0.8f * _dt;
                Tick(y, false);
            }
            Stand(y);

            Assert.AreEqual(0, _falls);
            Assert.AreEqual(0, _landings);
        }

        [Test]
        public void TeleportMidAirDropsTheFall()
        {
            Stand(20f);
            for (var i = 0; i < 30; i++)
                Tick(20f - 0.5f * _gravity * Mathf.Pow(i * _dt, 2f), false);
            Assert.AreEqual(HeroAirPhase.Falling, _domain.Phase);
            Tick(-200f, false);
            Assert.AreEqual(1, _teleports);
            Assert.AreEqual(HeroAirPhase.Grounded, _domain.Phase);
        }

        [Test]
        public void HoldDropsTheFallAndStartsTheNextOneThere()
        {
            Stand(20f);
            for (var i = 0; i < 30; i++)
                Tick(20f - 0.5f * _gravity * Mathf.Pow(i * _dt, 2f), false);
            Assert.AreEqual(HeroAirPhase.Falling, _domain.Phase);

            // A ladder grabbed at 18 m, let go there.
            _feet = new Vector3(_feet.x, 18f, _feet.z);
            _domain.Hold(_feet);
            FallTo(18f, 16.5f);

            Assert.AreEqual(1, _landings);
            Assert.IsFalse(_landing.IsLying);
            Assert.AreEqual(1.5f, _landing.Height, 0.01f);
        }
    }
}
