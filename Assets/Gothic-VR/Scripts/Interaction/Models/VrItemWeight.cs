using UnityEngine;

namespace Gothic.VR.Interaction.Models
{
    /// <summary>
    /// Where a held item's weight sits and how strong the hand holding it is (VrHeldItemWeight.Set). Only default is
    /// weightless (the item is always exactly in the hand): the constructor keeps HoldFactor above a small minimum.
    /// </summary>
    public readonly struct VrItemWeight
    {
        // The smallest HoldFactor of a weight that was made: anything constructed weighs something.
        private const float _minHoldFactor = 0.01f;

        /// <summary>
        /// In the item's local space.
        /// </summary>
        public readonly Vector3 CenterOfMass;

        /// <summary>
        /// Meters the mass is spread along the item around CenterOfMass: how hard it is to turn.
        /// </summary>
        public readonly float Spread;

        /// <summary>
        /// How strong the hand(s) are: multiples of the torque needed to hold the item level at the current grip
        /// (1: just holds it level, less: it sinks). The item's mass cancels out of the simulation, so it has none.
        /// 0 only for default (weightless).
        /// </summary>
        public readonly float HoldFactor;

        public bool IsWeightless => HoldFactor <= 0f;

        public VrItemWeight(Vector3 centerOfMass, float spread, float holdFactor)
        {
            CenterOfMass = centerOfMass;
            Spread = spread;
            HoldFactor = Mathf.Max(_minHoldFactor, holdFactor);
        }
    }
}
