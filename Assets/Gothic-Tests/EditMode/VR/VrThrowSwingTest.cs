using Gothic.VR.Domain.Player;
using NUnit.Framework;
using UnityEngine;

namespace Gothic.Tests.EditMode.VR
{
    /// <summary>
    /// A thrown spell's swing (VrThrowSwingDomain) at 90 frames per second.
    /// </summary>
    public class VrThrowSwingTest
    {
        private const float _frame = 1f / 90f;
        private const float _window = 0.1f;

        [Test]
        public void TrackedSwing_HasTheHandsVelocity()
        {
            var swing = new VrThrowSwingDomain(_window);
            for (var i = 0; i < 30; i++)
                swing.Add(i * _frame, new Vector3(0f, 0f, 4f * i * _frame), true);

            Assert.IsTrue(swing.TryGetVelocity(out var velocity));
            Assert.AreEqual(4f, velocity.z, 0.01f);
        }

        [Test]
        public void OldMovement_DoesNotCount()
        {
            var swing = new VrThrowSwingDomain(_window);
            for (var i = 0; i < 30; i++)
                swing.Add(i * _frame, new Vector3(0f, 0f, 4f * Mathf.Min(i, 10) * _frame), true);

            Assert.IsTrue(swing.TryGetVelocity(out var velocity));
            Assert.AreEqual(0f, velocity.magnitude, 0.01f);
        }

        [Test]
        public void LostController_IsNoSwing()
        {
            var swing = new VrThrowSwingDomain(_window);
            for (var i = 0; i < 30; i++)
                swing.Add(i * _frame, Vector3.zero, i < 10);

            Assert.IsFalse(swing.TryGetVelocity(out _));
        }

        /// <summary>
        /// Found again the controller jumps to where the hand is now: no swing of 100 m/s. A moment later it counts.
        /// </summary>
        [Test]
        public void JumpWhenFoundAgain_IsNoSwing()
        {
            var swing = new VrThrowSwingDomain(_window);
            for (var i = 0; i < 20; i++)
                swing.Add(i * _frame, Vector3.zero, false);
            swing.Add(20 * _frame, Vector3.forward, true);
            Assert.IsFalse(swing.TryGetVelocity(out _));

            for (var i = 21; i < 40; i++)
                swing.Add(i * _frame, Vector3.forward, true);
            Assert.IsTrue(swing.TryGetVelocity(out var velocity));
            Assert.AreEqual(0f, velocity.magnitude, 0.01f);
        }

        /// <summary>
        /// The other hand, or the same one after a pause, is somewhere else: no swing from one place to the other.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void OtherHandOrPause_StartsOver(bool isPause)
        {
            var swing = new VrThrowSwingDomain(_window);
            for (var i = 0; i < 20; i++)
                swing.Add(i * _frame, Vector3.zero, true);
            if (!isPause)
                swing.Clear();
            var start = 20 * _frame + (isPause ? 1f : 0f);
            swing.Add(start, Vector3.right, true);
            swing.Add(start + _frame, Vector3.right, true);

            Assert.IsTrue(swing.TryGetVelocity(out var velocity));
            Assert.AreEqual(0f, velocity.magnitude, 0.01f);
        }

        [Test]
        public void NothingMeasured_IsNoMovement()
        {
            Assert.IsTrue(new VrThrowSwingDomain(_window).TryGetVelocity(out var velocity));
            Assert.AreEqual(Vector3.zero, velocity);
        }
    }
}
