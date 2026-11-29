using Gothic.Core.Const;
using Gothic.Core.Domain.Movement;
using Gothic.Core.Models.Movement;
using NUnit.Framework;
using UnityEngine;

namespace Gothic.Tests.EditMode.Movement
{
    /// <summary>
    /// Sliding down slopes (SlopeSlideDomain): which ground slides (SLIDE_ANGLE, SLIDE_ANGLE2), gravity along the
    /// slope, the start/stop debounce against single steep triangles, blocked slides and the end at an edge.
    /// </summary>
    public class SlopeSlideDomainTest
    {
        private const float _dt = 1f / 72f;
        private const float _gravity = 9.81f;

        private static readonly LedgeRules _human = LedgeRules.GothicHumanDefaults;

        private SlopeSlideState _state;
        private Vector3 _feet;

        [SetUp]
        public void SetUp()
        {
            _state = new SlopeSlideState();
            _feet = Vector3.zero;
        }

        /// <summary>
        /// The normal of ground sloping down towards +z by angle degrees.
        /// </summary>
        private static Vector3 Slope(float angle)
        {
            return Quaternion.Euler(angle, 0f, 0f) * Vector3.up;
        }

        /// <summary>
        /// One frame; the body moved by its slide velocity (moves = false: held in place).
        /// </summary>
        private SlopeSlideEvent Tick(Vector3 normal, bool hasGround = true, bool moves = true)
        {
            if (moves)
                _feet += _state.Velocity * _dt;
            return SlopeSlideDomain.Tick(_state, _feet, hasGround, normal, _human, _gravity, _dt);
        }

        private SlopeSlideEvent TickFor(float seconds, Vector3 normal, bool hasGround = true, bool moves = true)
        {
            var result = SlopeSlideEvent.None;
            for (var time = 0f; time < seconds; time += _dt)
            {
                var tick = Tick(normal, hasGround, moves);
                if (tick != SlopeSlideEvent.None)
                    result = tick;
            }
            return result;
        }

        [Test]
        public void SlidesOnlySteeperThanSlideAngle()
        {
            Assert.IsFalse(SlopeSlideDomain.IsSlideGround(Vector3.up, _human));
            Assert.IsFalse(SlopeSlideDomain.IsSlideGround(Slope(40f), _human));
            Assert.IsTrue(SlopeSlideDomain.IsSlideGround(Slope(50f), _human));
            Assert.IsTrue(SlopeSlideDomain.IsSlideGround(Slope(85f), _human));
            Assert.IsFalse(SlopeSlideDomain.IsSlideGround(Slope(90f), _human), "a vertical wall isn't ground");
        }

        [Test]
        public void SlideAngle2MakesNearVerticalGroundAWall()
        {
            var rules = _human;
            rules.SlideAngle2 = 10f;
            Assert.IsTrue(SlopeSlideDomain.IsSlideGround(Slope(75f), rules));
            Assert.IsFalse(SlopeSlideDomain.IsSlideGround(Slope(85f), rules));
        }

        [Test]
        public void MonsterGuildsSlideFromTheirOwnAngle()
        {
            var bloodfly = _human;
            bloodfly.SlideAngle = 75f;
            Assert.IsFalse(SlopeSlideDomain.IsSlideGround(Slope(60f), bloodfly));
            Assert.IsTrue(SlopeSlideDomain.IsSlideGround(Slope(80f), bloodfly));
        }

        [Test]
        public void GravityPullsDownTheSlope()
        {
            var acceleration = SlopeSlideDomain.GetAcceleration(Slope(60f), _gravity);
            Assert.AreEqual(_gravity * Mathf.Sin(60f * Mathf.Deg2Rad), acceleration.magnitude, 0.001f);
            Assert.Less(acceleration.y, 0f);
            Assert.Greater(acceleration.z, 0f, "downhill is +z");
            Assert.AreEqual(0f, Vector3.Dot(acceleration, Slope(60f)), 0.001f, "along the ground");
        }

        [Test]
        public void ShortSteepGroundDoesNotSlide()
        {
            Assert.AreEqual(SlopeSlideEvent.None, TickFor(SlopeSlideDomain.StartSeconds * 0.5f, Slope(60f)));
            Assert.IsTrue(_state.IsSteepGround, "steep at once - no take-off from it");
            Tick(Vector3.up);
            Assert.AreEqual(SlopeSlideEvent.None, TickFor(SlopeSlideDomain.StartSeconds * 0.5f, Slope(60f)));
            Assert.IsFalse(_state.IsSliding);
        }

        [Test]
        public void SteepGroundStartsASlideThatGetsFaster()
        {
            Assert.AreEqual(SlopeSlideEvent.Started, TickFor(SlopeSlideDomain.StartSeconds + _dt, Slope(60f)));
            var speed = _state.Velocity.magnitude;
            TickFor(0.5f, Slope(60f));
            Assert.Greater(_state.Velocity.magnitude, speed + 2f);
            Assert.Greater(_state.Velocity.z, 0f);
            Assert.Less(_feet.y, 0f, "slid downhill");
        }

        [Test]
        public void SlideSpeedIsCapped()
        {
            TickFor(10f, Slope(80f));
            Assert.IsTrue(_state.IsSliding);
            Assert.AreEqual(SlopeSlideDomain.MaxSpeed, _state.Velocity.magnitude, 0.01f);
        }

        [Test]
        public void WalkableGroundEndsTheSlide()
        {
            TickFor(1f, Slope(60f));
            Assert.AreEqual(SlopeSlideEvent.None, Tick(Vector3.up), "one flat triangle doesn't end it");
            Assert.AreEqual(SlopeSlideEvent.Stopped, TickFor(SlopeSlideDomain.StopSeconds + _dt, Vector3.up));
            Assert.IsFalse(_state.IsSliding);
            Assert.AreEqual(Vector3.zero, _state.Velocity);
        }

        [Test]
        public void NoGroundEndsTheSlideForAFall()
        {
            TickFor(1f, Slope(60f));
            Assert.AreEqual(SlopeSlideEvent.LostGround, Tick(Vector3.up, false));
            Assert.IsFalse(_state.IsSliding);
        }

        [Test]
        public void HeldBackSlideIsBlockedUntilMovedAway()
        {
            TickFor(SlopeSlideDomain.StartSeconds + _dt, Slope(60f));
            Assert.AreEqual(SlopeSlideEvent.Blocked, TickFor(1f, Slope(60f), moves: false));
            Assert.IsTrue(_state.IsBlocked);

            Assert.AreEqual(SlopeSlideEvent.None, TickFor(1f, Slope(60f), moves: false), "no new slide in place");

            _feet += Vector3.right * (SlopeSlideDomain.BlockedReleaseDistance + 0.1f);
            Assert.AreEqual(SlopeSlideEvent.Started, TickFor(SlopeSlideDomain.StartSeconds + 2f * _dt, Slope(60f)));
        }

        [Test]
        public void NoSlideWithoutGravity()
        {
            Assert.AreEqual(SlopeSlideEvent.None, TickWithGravity(1f, 0f));
            Assert.IsFalse(_state.IsSteepGround);
        }

        private SlopeSlideEvent TickWithGravity(float seconds, float gravity)
        {
            var result = SlopeSlideEvent.None;
            for (var time = 0f; time < seconds; time += _dt)
            {
                var tick = SlopeSlideDomain.Tick(_state, _feet, true, Slope(60f), _human, gravity, _dt);
                if (tick != SlopeSlideEvent.None)
                    result = tick;
            }
            return result;
        }

        [Test]
        public void HoldEndsTheSlide()
        {
            TickFor(1f, Slope(60f));
            Assert.IsTrue(SlopeSlideDomain.Hold(_state, _feet));
            Assert.IsFalse(_state.IsSliding);
            Assert.AreEqual(SlopeSlideEvent.None, TickFor(SlopeSlideDomain.StartSeconds * 0.5f, Slope(60f)),
                "the steep time starts again");
        }

        [Test]
        public void RestStartsTheSteepTimeAgain()
        {
            TickFor(SlopeSlideDomain.StartSeconds * 0.6f, Slope(60f));
            SlopeSlideDomain.Rest(_state, _feet);
            Assert.AreEqual(SlopeSlideEvent.None, TickFor(SlopeSlideDomain.StartSeconds * 0.6f, Slope(60f)),
                "two short bursts over steep ground don't add up");
            Assert.IsFalse(_state.IsSliding);
        }

        [Test]
        public void RestKeepsABlock()
        {
            TickFor(SlopeSlideDomain.StartSeconds + _dt, Slope(60f));
            Assert.AreEqual(SlopeSlideEvent.Blocked, TickFor(1f, Slope(60f), moves: false));
            SlopeSlideDomain.Rest(_state, _feet);
            Assert.IsTrue(_state.IsBlocked, "standing still at the wall doesn't start the slide into it again");
        }

        [Test]
        public void FacingDownhillSlidesForwardsElseBackwards()
        {
            var downhill = new Vector3(0f, -1f, 1f);
            Assert.AreEqual(DaedalusConst.AniSlide,
                SlopeSlideDomain.GetAnimation(downhill, Vector3.forward, true, true));
            Assert.AreEqual(DaedalusConst.AniSlideBack,
                SlopeSlideDomain.GetAnimation(downhill, Vector3.back, true, true));
        }

        [Test]
        public void ModelWithoutSlideBackwardsSlidesForwardsAlsoBackwards()
        {
            var downhill = new Vector3(0f, -1f, 1f);
            Assert.AreEqual(DaedalusConst.AniSlide,
                SlopeSlideDomain.GetAnimation(downhill, Vector3.back, false, true));
        }

        [Test]
        public void ModelWithoutSlideAnimationsGetsNone()
        {
            var downhill = new Vector3(0f, -1f, 1f);
            Assert.IsNull(SlopeSlideDomain.GetAnimation(downhill, Vector3.forward, true, false),
                "S_SLIDEB alone isn't used facing downhill");
            Assert.IsNull(SlopeSlideDomain.GetAnimation(downhill, Vector3.back, false, false));
        }

        [Test]
        public void StepsUpTheSlopeAreTakenBack()
        {
            var slide = new Vector3(0f, -2f, 2f);
            var correction = SlopeSlideDomain.RemoveUphill(new Vector3(0.3f, 0.1f, -0.05f), slide);
            Assert.AreEqual(0.05f, correction.z, 0.0001f, "the uphill part back downhill");
            Assert.AreEqual(0f, correction.x, 0.0001f, "the sideways step stays");
            Assert.AreEqual(0f, correction.y, 0.0001f, "no height");
        }

        [Test]
        public void StepsSidewaysAndDownhillStayFree()
        {
            var slide = new Vector3(0f, -2f, 2f);
            Assert.AreEqual(Vector3.zero, SlopeSlideDomain.RemoveUphill(Vector3.right * 0.1f, slide), "sideways");
            Assert.AreEqual(Vector3.zero, SlopeSlideDomain.RemoveUphill(Vector3.forward * 0.1f, slide), "downhill");
            Assert.AreEqual(Vector3.zero, SlopeSlideDomain.RemoveUphill(Vector3.back * 0.1f, Vector3.down),
                "a slide straight down has no uphill");
        }

        [Test]
        public void UphillIsAgainstTheDownhillDirection()
        {
            Assert.IsTrue(SlopeSlideDomain.IsMovingUphill(Vector3.back, Slope(60f)));
            Assert.IsFalse(SlopeSlideDomain.IsMovingUphill(Vector3.forward, Slope(60f)));
            Assert.IsFalse(SlopeSlideDomain.IsMovingUphill(Vector3.right, Slope(60f)), "sideways");
        }
    }
}
