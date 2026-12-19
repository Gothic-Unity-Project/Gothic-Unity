using System.Collections.Generic;
using UnityEngine;

namespace Gothic.VR.Domain.Player
{
    /// <summary>
    /// The swing of a throwing hand: its velocity over the last moment, from where the controller is tracked - not from
    /// the shown hand, which stops at walls. Knows when the swing can't be trusted: the headset lost the controller (a
    /// hand behind the head), it stands still meanwhile and jumps when it is found again.
    /// Not IVrInput.GetControllerVelocity: that is one moment's, a throw needs the average of the flick at the release.
    /// No Unity objects - the caller feeds it once per frame. Worker of VRSpellThrow.
    /// </summary>
    public class VrThrowSwingDomain
    {
        private readonly float _windowSeconds;
        private readonly Queue<(float time, Vector3 position, bool isTracked)> _samples = new();
        private (float time, Vector3 position, bool isTracked) _newest;

        /// <summary>
        /// windowSeconds: the hand movement the velocity is averaged over.
        /// </summary>
        public VrThrowSwingDomain(float windowSeconds)
        {
            _windowSeconds = windowSeconds;
        }

        /// <summary>
        /// The controller this frame: time in s, position in the tracking space (walking doesn't throw).
        /// </summary>
        public void Add(float time, Vector3 position, bool isTracked)
        {
            // Not measured for a while (no free hand): what was before isn't this swing.
            if (_samples.Count > 0 && time - _newest.time > _windowSeconds)
                _samples.Clear();

            _newest = (time, position, isTracked);
            _samples.Enqueue(_newest);
            while (_samples.Count > 2 && time - _samples.Peek().time > _windowSeconds)
                _samples.Dequeue();
        }

        /// <summary>
        /// Another hand throws now.
        /// </summary>
        public void Clear()
        {
            _samples.Clear();
        }

        /// <summary>
        /// Velocity (m/s) in the tracking space. false: the controller wasn't tracked all the time, it says nothing.
        /// </summary>
        public bool TryGetVelocity(out Vector3 velocity)
        {
            velocity = Vector3.zero;
            foreach (var sample in _samples)
            {
                if (!sample.isTracked)
                    return false;
            }

            if (_samples.Count < 2)
                return true;

            var oldest = _samples.Peek();
            var deltaTime = _newest.time - oldest.time;
            if (deltaTime > 0f)
                velocity = (_newest.position - oldest.position) / deltaTime;
            return true;
        }
    }
}
