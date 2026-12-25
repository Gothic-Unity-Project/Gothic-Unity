using Gothic.Core.Domain.Vobs;
using Gothic.Core.Models.Vob;
using NUnit.Framework;
using UnityEngine;

namespace Gothic.Tests.EditMode.Vobs
{
    /// <summary>
    /// A cutscene camera's path goes through its keys at their times and stays at its ends.
    /// </summary>
    public class CutsceneCameraPathDomainTest
    {
        private const float _tolerance = 0.001f;

        private static CutsceneCameraKey Key(float time, float x, float z = 0f)
        {
            return new CutsceneCameraKey(time, new Vector3(x, 0f, z), Quaternion.identity);
        }

        private static void AssertNear(Vector3 expected, Vector3 actual)
        {
            Assert.Less(Vector3.Distance(expected, actual), _tolerance, $"expected {expected}, got {actual}");
        }

        [Test]
        public void Position_AtKeys_IsTheKey()
        {
            var keys = new[] { Key(0f, 0f), Key(2f, 4f, 1f), Key(5f, 3f, 6f), Key(6f, 0f, 2f) };

            foreach (var key in keys)
                AssertNear(key.Position, CutsceneCameraPathDomain.GetPosition(keys, key.Time));
        }

        [Test]
        public void Position_BeforeAndAfterThePath_StaysAtItsEnds()
        {
            var keys = new[] { Key(0f, 1f), Key(2f, 4f) };

            AssertNear(keys[0].Position, CutsceneCameraPathDomain.GetPosition(keys, -1f));
            AssertNear(keys[1].Position, CutsceneCameraPathDomain.GetPosition(keys, 99f));
        }

        [Test]
        public void Position_EvenKeysOnALine_IsEven()
        {
            var keys = new[] { Key(0f, 0f), Key(1f, 1f), Key(2f, 2f), Key(3f, 3f) };

            for (var time = 0f; time <= 3f; time += 0.25f)
                AssertNear(new Vector3(time, 0f, 0f), CutsceneCameraPathDomain.GetPosition(keys, time));
        }

        [Test]
        public void Position_AroundAKey_DoesNotJump()
        {
            var keys = new[] { Key(0f, 0f), Key(2f, 4f, 1f), Key(5f, 3f, 6f) };

            var before = CutsceneCameraPathDomain.GetPosition(keys, 2f - 0.0001f);
            var after = CutsceneCameraPathDomain.GetPosition(keys, 2f + 0.0001f);
            Assert.Less(Vector3.Distance(before, after), _tolerance);
        }

        [Test]
        public void FixTimes_UnusableTimes_AreSpreadByDistance()
        {
            var keys = new[] { Key(-1f, 0f), Key(-1f, 1f), Key(-1f, 4f) };

            CutsceneCameraPathDomain.FixTimes(keys, 8f);

            Assert.AreEqual(0f, keys[0].Time, _tolerance);
            Assert.AreEqual(2f, keys[1].Time, _tolerance);
            Assert.AreEqual(8f, keys[2].Time, _tolerance);
        }

        [Test]
        public void FixTimes_UsableTimes_Stay()
        {
            var keys = new[] { Key(0f, 0f), Key(1f, 5f), Key(8f, 6f) };

            CutsceneCameraPathDomain.FixTimes(keys, 8f);

            Assert.AreEqual(1f, keys[1].Time, _tolerance);
        }

        [Test]
        public void FixTimes_KeysAtOnePlace_AreStillRising()
        {
            var keys = new[] { Key(0f, 1f), Key(0f, 1f), Key(0f, 1f) };

            CutsceneCameraPathDomain.FixTimes(keys, 4f);

            Assert.Less(keys[0].Time, keys[1].Time);
            Assert.Less(keys[1].Time, keys[2].Time);
        }

        [Test]
        public void Look_TargetBeforeFocusBeforeHero()
        {
            var shot = new CutsceneCameraShot { PositionKeys = new[] { Key(0f, 0f) } };
            var hero = new Vector3(0f, 0f, -5f);
            AssertNear(Vector3.back, CutsceneCameraPathDomain.GetLookDirection(shot, 0f, hero));

            shot.FocusPosition = new Vector3(0f, 3f, 0f);
            AssertNear(Vector3.up, CutsceneCameraPathDomain.GetLookDirection(shot, 0f, hero));

            shot.TargetKeys = new[] { Key(0f, 7f) };
            AssertNear(Vector3.right, CutsceneCameraPathDomain.GetLookDirection(shot, 0f, hero));
        }

        [Test]
        public void Look_TurnedKeys_AreUsedWithoutTarget()
        {
            var key = Key(0f, 0f);
            key.Rotation = Quaternion.Euler(0f, 90f, 0f);
            var shot = new CutsceneCameraShot { PositionKeys = new[] { key } };

            AssertNear(Vector3.right, CutsceneCameraPathDomain.GetLookDirection(shot, 0f, Vector3.back));
        }
    }
}
