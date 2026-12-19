using System.Collections.Generic;
using UnityEngine;

namespace Gothic.VR.Models.Vob
{
    /// <summary>
    /// Where a weapon's weight sits, from its colliders (pre-cached fitted boxes on blade, guard and grip): an axe's
    /// volume is in its head, a sword's close to the hilt. How heavy it is for the hero is its requirement's
    /// (VrWeaponWeightDomain), not the collider's.
    /// </summary>
    public readonly struct VrWeaponShape
    {
        /// <summary>
        /// One collider in the weapon's space: its center, the extent of its box (for a capsule or sphere the box around
        /// it) and its volume in m3 - the mass is volume-weighted.
        /// </summary>
        public readonly struct Part
        {
            public readonly Vector3 Center;
            public readonly Vector3 Size;
            public readonly float Volume;

            public Part(Vector3 center, Vector3 size, float volume)
            {
                Center = center;
                Size = size;
                Volume = volume;
            }
        }

        /// <summary>
        /// In the space of the parts.
        /// </summary>
        public readonly Vector3 CenterOfMass;

        /// <summary>
        /// Meters the mass is spread around CenterOfMass (root mean square distance, each part with its own extent).
        /// </summary>
        public readonly float Spread;

        /// <summary>
        /// False for default (no part with a volume): the weapon is weightless.
        /// </summary>
        public readonly bool IsValid;

        private VrWeaponShape(Vector3 centerOfMass, float spread)
        {
            CenterOfMass = centerOfMass;
            Spread = spread;
            IsValid = true;
        }

        /// <summary>
        /// The parts' volume-weighted center and spread. Pure: the parts come from the colliders (VrWeaponWeightDomain).
        /// </summary>
        public static VrWeaponShape FromParts(IReadOnlyList<Part> parts)
        {
            var volume = 0f;
            var center = Vector3.zero;
            for (var i = 0; i < parts.Count; i++)
            {
                if (parts[i].Volume <= 0f)
                    continue;
                volume += parts[i].Volume;
                center += parts[i].Center * parts[i].Volume;
            }

            if (volume <= 0f)
                return default;

            center /= volume;
            var spread = 0f;
            for (var i = 0; i < parts.Count; i++)
            {
                if (parts[i].Volume <= 0f)
                    continue;
                // A box's own variance around its center: size squared / 12 along each axis.
                var own = (parts[i].Size.x * parts[i].Size.x + parts[i].Size.y * parts[i].Size.y +
                           parts[i].Size.z * parts[i].Size.z) / 12f;
                spread += ((parts[i].Center - center).sqrMagnitude + own) * parts[i].Volume;
            }

            return new VrWeaponShape(center, Mathf.Sqrt(spread / volume));
        }
    }
}
