using UnityEngine;

namespace Gothic.Core.Domain.Npc
{
    /// <summary>
    /// The way an NPC's body faces, from its root bone (BIP01) instead of its root transform - like the engine
    /// (OpenGothic MdlVisual::viewDirection). Mob animations can turn the body against the root: a bench's sit-down
    /// (t_Bench_S0_2_S1) turns it around, a chair's (t_Chair_S0_2_S1) doesn't.
    /// </summary>
    public static class NpcBodyDirection
    {
        /// <summary>
        /// Horizontal forward of the body. rootRotation: the NPC's root transform. boneLocalRotation: the root bone's
        /// current local rotation, boneRestLocalRotation: the same bone in the rest pose (facing the root's forward).
        /// </summary>
        public static Vector3 GetForward(Quaternion rootRotation, Quaternion boneLocalRotation,
            Quaternion boneRestLocalRotation)
        {
            // The animation turned the bone by this much against its rest pose, in the root's space.
            var turn = boneLocalRotation * Quaternion.Inverse(boneRestLocalRotation);
            var forward = rootRotation * turn * Vector3.forward;
            forward.y = 0f;

            // A bone pointing straight up or down has no horizontal direction: the root's then.
            if (forward.sqrMagnitude < 0.0001f)
            {
                forward = rootRotation * Vector3.forward;
                forward.y = 0f;
            }

            return forward.normalized;
        }
    }
}
