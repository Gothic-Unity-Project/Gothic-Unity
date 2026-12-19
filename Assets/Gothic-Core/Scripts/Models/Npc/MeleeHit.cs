using UnityEngine;

namespace Gothic.Core.Models.Npc
{
    /// <summary>
    /// A melee hit that landed (GlobalEventDispatcher.MeleeHitLanded).
    /// </summary>
    public readonly struct MeleeHit
    {
        /// <summary>
        /// What it was made with - tells which of the hero's held weapons hit.
        /// </summary>
        public readonly MeleeStrike Strike;

        public readonly Vector3 Position;

        /// <summary>
        /// Gothic's roll won and the weapon's requirements are met (VR: strong pulse, longer hit-stop), else the weak
        /// hit (G2's near miss). A finishing move is full.
        /// </summary>
        public readonly bool IsFullHit;

        public MeleeHit(MeleeStrike strike, Vector3 position, bool isFullHit)
        {
            Strike = strike;
            Position = position;
            IsFullHit = isFullHit;
        }
    }
}
