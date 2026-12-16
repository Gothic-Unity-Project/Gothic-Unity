using UnityEngine;

namespace Gothic.VR.Interaction.Models
{
    /// <summary>
    /// What a held item weighs and how strong the hand holding it is (VrInteractable.SetWeight). default: weightless,
    /// the item is always exactly in the hand.
    /// </summary>
    public readonly struct VrItemWeight
    {
        /// <summary>
        /// kg, 0: weightless.
        /// </summary>
        public readonly float Mass;

        /// <summary>
        /// In the item's local space.
        /// </summary>
        public readonly Vector3 CenterOfMass;

        /// <summary>
        /// Meters the mass is spread along the item around CenterOfMass: how hard it is to turn.
        /// </summary>
        public readonly float Spread;

        /// <summary>
        /// The most the hand(s) can turn the item with (Nm).
        /// </summary>
        public readonly float HandTorque;

        public bool IsWeightless => Mass <= 0f;

        public VrItemWeight(float mass, Vector3 centerOfMass, float spread, float handTorque)
        {
            Mass = mass;
            CenterOfMass = centerOfMass;
            Spread = spread;
            HandTorque = handTorque;
        }
    }
}
