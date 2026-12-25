using System;
using UnityEngine;

namespace Gothic.VR.Interaction.Ports
{
    /// <summary>
    /// A physically rotating door or chest lid. Find it with VrHinges.Find.
    /// </summary>
    public interface IVrHinge
    {
        /// <summary>
        /// Raised once when the hinge leaves the closed position.
        /// </summary>
        event Action Opened;

        /// <summary>
        /// Raised once when the hinge is back in the closed position.
        /// </summary>
        event Action Closed;

        Transform Transform { get; }
        Rigidbody Rigidbody { get; }

        /// <summary>
        /// Stops the hinge from rotating (locked door/chest). A leaf open already (an NPC opened it) is held once shut.
        /// </summary>
        void Lock();

        void Unlock();

        /// <summary>
        /// Opens the leaf completely without sound and Opened event, e.g. a door which was open in a save game.
        /// </summary>
        void OpenInstantly();

        /// <summary>
        /// An NPC opens or shuts the leaf: it swings there at its own speed, with the sounds and the Opened/Closed
        /// events. A hand taking or pushing the leaf stops it. A locked leaf opens too (the NPC may open it) and is
        /// held by its lock again once it is shut.
        /// </summary>
        void SwingTo(bool isOpen);

        /// <summary>
        /// Sounds played by the hinge when it reaches its opened or closed position.
        /// </summary>
        void SetSounds(AudioClip opened, AudioClip closed);
    }
}
