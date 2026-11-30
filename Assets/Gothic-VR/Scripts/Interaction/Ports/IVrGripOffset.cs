using UnityEngine;

namespace Gothic.VR.Interaction.Ports
{
    /// <summary>
    /// A climbable whose grip from afar pulls the player's body (a ledge anchor in the jump reach, VrLedgeAnchor).
    /// Implemented by a component next to the VrInteractable, asked by the backend when a hand grips it directly:
    /// the backend moves the body by the offset, stopped by walls, before its climb holds the hand - so the climb
    /// starts with the hand where it should grip. Not while another hand already climbs (the move would tear that
    /// hand off its hold): that grip holds where it is.
    /// </summary>
    public interface IVrGripOffset
    {
        /// <summary>
        /// From the hand (the tracked controller, world space) to where it grips. Vector3.zero: it grips where it is.
        /// </summary>
        Vector3 GetGripOffset(Vector3 hand);
    }
}
