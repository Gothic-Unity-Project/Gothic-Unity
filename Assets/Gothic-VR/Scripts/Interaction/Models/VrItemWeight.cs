using UnityEngine;

namespace Gothic.VR.Interaction.Models
{
    /// <summary>
    /// Where a held item's weight sits and how strong the hand holding it is (VrHeldItemWeight.Set). The item's mass
    /// cancels out of the simulation, so it has none: the hand's torque is HoldTorque * g * lever + inertia *
    /// SwingAcceleration per unit mass. Only default is weightless (the item is always exactly in the hand): the
    /// constructor keeps HoldTorque above a small minimum.
    /// </summary>
    public readonly struct VrItemWeight
    {
        // The smallest HoldTorque of a weight that was made: anything constructed weighs something.
        private const float _minHoldTorque = 0.01f;

        /// <summary>
        /// In the item's local space.
        /// </summary>
        public readonly Vector3 CenterOfMass;

        /// <summary>
        /// Meters the mass is spread along the item around CenterOfMass: how hard it is to turn.
        /// </summary>
        public readonly float Spread;

        /// <summary>
        /// The hand's hold against gravity in multiples of the item's pull at the current grip (g * lever per unit
        /// mass): 1 just holds it level, less and it sinks. 0 only for default (weightless).
        /// </summary>
        public readonly float HoldTorque;

        /// <summary>
        /// On top of the hold: how fast (rad/s²) the hand can still turn the item, whatever it is.
        /// </summary>
        public readonly float SwingAcceleration;

        public bool IsWeightless => HoldTorque <= 0f;

        public VrItemWeight(Vector3 centerOfMass, float spread, float holdTorque, float swingAcceleration = 0f)
        {
            CenterOfMass = centerOfMass;
            Spread = spread;
            HoldTorque = Mathf.Max(_minHoldTorque, holdTorque);
            SwingAcceleration = Mathf.Max(0f, swingAcceleration);
        }
    }
}
