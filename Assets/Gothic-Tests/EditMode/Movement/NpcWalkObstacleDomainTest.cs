using Gothic.Core.Domain.Npc;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Npc;
using NUnit.Framework;
using UnityEngine;

namespace Gothic.Tests.EditMode.Movement
{
    /// <summary>
    /// NPCs getting past obstacles (NpcWalkObstacleDomain): blocked only without progress, head-on climbs for
    /// waypoint/enemy walks, glancing and unclimbable obstacles are walked along, no way past stops and holds.
    /// </summary>
    public class NpcWalkObstacleDomainTest
    {
        private const float _dt = 1f / 72f;
        private const float _speed = 1.5f;

        private NpcWalkBlock _state;
        private FakeBody _body;
        private Vector3 _position;
        private float _now;

        private class FakeBody : INpcJumpFall, INpcWalkProbe
        {
            // The obstacle's normal while one is in front (null: nothing), and whether directions turned this many
            // degrees or more away from +z are free.
            public Vector3? ObstacleNormal;
            public float FreeFromAngle = float.MaxValue;
            public bool CanClimb;
            public int ClimbCalls;

            public bool IsBusy => false;

            public INpcWalkProbe Probe => this;

            public bool TryThrow(Vector3 velocityH, float velocityY) => false;

            public bool TryStartClimb(Vector3 direction, out float height)
            {
                ClimbCalls++;
                height = CanClimb ? 1f : 0f;
                return CanClimb;
            }

            public bool TryGetObstacleAhead(Vector3 direction, float distance, out Vector3 normal)
            {
                normal = ObstacleNormal ?? Vector3.zero;
                if (ObstacleNormal == null)
                    return false;
                return Vector3.Angle(Vector3.forward, direction) < FreeFromAngle;
            }

            // No doors here: a VobContainer needs a ZenKit VOB.
            public bool TryGetDoorAhead(Vector3 direction, float distance, out VobContainer door, out Vector3 point)
            {
                door = null;
                point = Vector3.zero;
                return false;
            }

            public bool TryStartLadder(Vector3 ladderStart, Vector3 ladderEnd) => false;

            public bool IsSafeDropAhead(Vector3 direction) => false;
        }

        [SetUp]
        public void SetUp()
        {
            _state = new NpcWalkBlock();
            _body = new FakeBody();
            _position = Vector3.zero;
            _now = 10f;
        }

        /// <summary>
        /// Walks towards +z for seconds; moves: how much of the walk speed it really makes. The last non-Free step.
        /// </summary>
        private NpcWalkObstacleDomain.Step WalkFor(float seconds, float moves, NpcGoToHint hint = NpcGoToHint.Way)
        {
            var result = NpcWalkObstacleDomain.Step.Free;
            for (var time = 0f; time < seconds; time += _dt)
            {
                _now += _dt;
                _position += Vector3.forward * (_speed * moves * _dt);
                var step = NpcWalkObstacleDomain.Tick(_state, _body, _body, hint, null, _position, Vector3.forward,
                    Vector3.forward, _speed, _now);
                if (step != NpcWalkObstacleDomain.Step.Free)
                    result = step;
                if (step is NpcWalkObstacleDomain.Step.Climbing or NpcWalkObstacleDomain.Step.Stopped)
                    break;
            }
            return result;
        }

        private bool IsHeld(NpcGoToHint hint, Vector3 position, Vector3 toGoal, float now)
        {
            return NpcWalkObstacleDomain.IsHeld(_state, hint, position, toGoal, now);
        }

        [Test]
        public void WalkingFreelyIsNeverBlocked()
        {
            _body.ObstacleNormal = Vector3.back;
            Assert.AreEqual(NpcWalkObstacleDomain.Step.Free, WalkFor(3f, 1f));
            Assert.AreEqual(NpcWalkObstacleDomain.Step.Free, WalkFor(3f, 0.5f), "a slow walk (a slope) is progress");
        }

        [Test]
        public void HeadOnWaypointWalkClimbs()
        {
            _body.ObstacleNormal = Vector3.back;
            _body.CanClimb = true;
            Assert.AreEqual(NpcWalkObstacleDomain.Step.Climbing, WalkFor(1f, 0f));
        }

        [Test]
        public void ItemAndFleeWalksNeverClimb()
        {
            _body.ObstacleNormal = Vector3.back;
            _body.CanClimb = true;
            _body.FreeFromAngle = 20f;
            Assert.AreEqual(NpcWalkObstacleDomain.Step.Sliding, WalkFor(1f, 0f, NpcGoToHint.Item));
            Assert.AreEqual(0, _body.ClimbCalls);
            Assert.GreaterOrEqual(Vector3.Angle(Vector3.forward, _state.SlideDirection), 20f);
        }

        [Test]
        public void GlancingHitSlidesToTheSideTheObstacleFaces()
        {
            // A wall ahead-left, facing back-right: walk along it to the right.
            _body.ObstacleNormal = new Vector3(0.7f, 0f, -0.7f).normalized;
            _body.CanClimb = true;
            _body.FreeFromAngle = 5f;
            Assert.AreEqual(NpcWalkObstacleDomain.Step.Sliding, WalkFor(1f, 0f));
            Assert.AreEqual(0, _body.ClimbCalls, "a glancing hit doesn't climb");
            Assert.Greater(_state.SlideDirection.x, 0f);
        }

        [Test]
        public void HeadOnNextFreePointWalkStops()
        {
            _body.ObstacleNormal = Vector3.back;
            Assert.AreEqual(NpcWalkObstacleDomain.Step.Stopped, WalkFor(1f, 0f, NpcGoToHint.NextFp));
        }

        [Test]
        public void NoClimbAndNoFreeSideStopsAndHolds()
        {
            _body.ObstacleNormal = Vector3.back;
            Assert.AreEqual(NpcWalkObstacleDomain.Step.Stopped, WalkFor(1f, 0f));
            var later = _now + 1f;
            Assert.IsTrue(IsHeld(NpcGoToHint.Way, _position, Vector3.forward, later));
            Assert.IsFalse(IsHeld(NpcGoToHint.Way, _position, Vector3.right, later),
                "the goal moved to the side: walk again");
            Assert.IsFalse(IsHeld(NpcGoToHint.Way, _position + Vector3.right, Vector3.forward, later),
                "pushed away from the stop: walk again");
            Assert.IsFalse(IsHeld(NpcGoToHint.Way, _position, Vector3.forward,
                _now + NpcWalkObstacleDomain.HeldSeconds + 0.1f), "tries again after a while");
            Assert.IsFalse(IsHeld(NpcGoToHint.Enemy, _position, Vector3.forward, later),
                "another kind of walk isn't held by it");
        }

        [Test]
        public void BlockedAgainAndAgainAtOneSpotStops()
        {
            // A glancing wall with a free side that doesn't help (the NPC doesn't get on).
            _body.ObstacleNormal = new Vector3(0.7f, 0f, -0.7f).normalized;
            _body.FreeFromAngle = 5f;
            Assert.AreEqual(NpcWalkObstacleDomain.Step.Stopped, WalkFor(10f, 0f));
        }

        [Test]
        public void NothingInFrontWalksOn()
        {
            // Another NPC or deep water: the probe sees nothing - no slide, no stop.
            Assert.AreEqual(NpcWalkObstacleDomain.Step.Free, WalkFor(10f, 0f));
        }

        [Test]
        public void FightRunClimbsAtAnyTargetHeight()
        {
            _body.ObstacleNormal = Vector3.back;
            _body.CanClimb = true;
            Assert.AreEqual(NpcWalkObstacleDomain.Step.Climbing, WalkFor(1f, 0f, NpcGoToHint.Enemy));
        }

        [Test]
        public void WorkingSlideCountsNoMoreTries()
        {
            _body.ObstacleNormal = new Vector3(0.7f, 0f, -0.7f).normalized;
            _body.FreeFromAngle = 5f;
            Assert.AreEqual(NpcWalkObstacleDomain.Step.Sliding, WalkFor(0.4f, 0f));
            // Turning into the slide: no progress for a moment, then it walks on.
            WalkFor(NpcWalkObstacleDomain.SlideSettleSeconds - 0.1f, 0f);
            WalkFor(2f, 1f);
            Assert.AreEqual(1, _state.Tries);
        }

        [Test]
        public void StandingMeanwhileStartsTheSamplingOver()
        {
            _body.ObstacleNormal = Vector3.back;
            WalkFor(0.2f, 1f);
            // Stood for a second (no ticks), then walks on from the same spot.
            _now += 1f;
            Assert.AreEqual(NpcWalkObstacleDomain.Step.Free, WalkFor(1f, 1f));
        }
    }
}
