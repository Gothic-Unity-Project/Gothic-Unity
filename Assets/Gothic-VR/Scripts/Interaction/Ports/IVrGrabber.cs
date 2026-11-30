using System;
using System.Collections.Generic;
using Gothic.VR.Interaction.Components;
using Gothic.VR.Interaction.Models;

namespace Gothic.VR.Interaction.Ports
{
    /// <summary>
    /// Something that grabs interactables: a hand, a distance grabber or a socket (see IVrSocket).
    /// Implemented by a backend bridge next to the backend's grabber.
    /// </summary>
    public interface IVrGrabber
    {
        VrGrabberKind Kind { get; }

        /// <summary>
        /// Only meaningful for Kind Hand and Distance.
        /// </summary>
        VrHandSide HandSide { get; }

        /// <summary>
        /// The currently held interactable or null.
        /// </summary>
        VrInteractable Held { get; }

        /// <summary>
        /// Raised before the backend moves the interactable (e.g. to turn its physics on).
        /// </summary>
        event Action<VrGrabArgs> BeforeGrabbed;

        event Action<VrGrabArgs> Grabbed;
        event Action<VrGrabArgs> Released;

        void ForceRelease();

        /// <summary>
        /// The interactables within the hand's direct grab range right now (a grab now would take one of them as
        /// Kind Hand), each once. Asked per frame only while needed (VrLedgeReach in a jump). Default: none, for
        /// grabbers without a direct range (sockets).
        /// </summary>
        void GetTouched(List<VrInteractable> results)
        {
            results.Clear();
        }
    }
}
