using System;
using System.Collections.Generic;
using Gothic.Core.Logging;
using Gothic.VR.Interaction.Backends.Xri;
using Gothic.VR.Interaction.Models;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Interaction.Components
{
    /// <summary>
    /// Game-facing side of everything the player can grab or hover (items, mobs, NPCs, doors, backpack).
    /// Adapters subscribe to its C# events instead of the VR backend's events.
    /// The XriInteractableBridge on the same GameObject raises the events and does the work.
    ///
    /// Events are raised synchronously in the backend's order: HoverEntered, BeforeGrabbed, Grabbed, HoverExited,
    /// Released. BeforeGrabbed is only raised for grabbers with a bridge (player hands and sockets).
    /// </summary>
    public class VrInteractable : MonoBehaviour
    {
        public event Action<VrGrabArgs> HoverEntered;
        public event Action<VrGrabArgs> HoverExited;
        public event Action<VrGrabArgs> BeforeGrabbed;
        public event Action<VrGrabArgs> Grabbed;
        public event Action<VrGrabArgs> Released;

        private XriInteractableBridge _backend;

        /// <summary>
        /// Held by any grabber (hand, distance grabber, socket).
        /// </summary>
        public bool IsHeld => Backend != null && Backend.IsHeld;

        /// <summary>
        /// A grab only "uses" the object (talk, use a mob) and doesn't hold it.
        /// See XriInteractableBridge.IsSelectOnly.
        /// </summary>
        public bool IsSelectOnly => Backend != null && Backend.IsSelectOnly;

        /// <summary>
        /// Played by VrSocketSlot when this interactable is put into a slot (instead of the slot's fallback).
        /// </summary>
        public AudioClip SocketedSound { get; private set; }

        /// <summary>
        /// Played by VrSocketSlot when this interactable is taken out of a slot (instead of the slot's fallback).
        /// </summary>
        public AudioClip UnsocketedSound { get; private set; }

        public IReadOnlyList<Collider> Colliders => Backend != null ? Backend.Colliders : Array.Empty<Collider>();

        /// <summary>
        /// While a hand holds it: can another hand at this position grab it too? null = yes. VRBow: not at the string -
        /// that hand draws instead. Read by the XRI backend.
        /// </summary>
        public Func<Vector3, bool> CanSecondHandGrabAt { get; set; }

        /// <summary>
        /// May a hand take it now? null = yes. Asked by the XRI bridge while a hand tries to grab it (each frame
        /// then): answer from a cached state, without allocations. VRWaterPipe: not while an NPC smokes the pipe.
        /// </summary>
        public Func<bool> CanGrab { get; set; }

        /// <summary>
        /// See XriInteractableBridge.IsGrabEnabled.
        /// </summary>
        public bool IsGrabEnabled
        {
            get => Backend == null || Backend.IsGrabEnabled;
            set
            {
                if (Backend != null)
                    Backend.IsGrabEnabled = value;
            }
        }

        /// <summary>
        /// See XriInteractableBridge.IsOneHandOnly.
        /// </summary>
        public bool IsOneHandOnly
        {
            get => Backend != null && Backend.IsOneHandOnly;
            set
            {
                if (Backend != null)
                    Backend.IsOneHandOnly = value;
            }
        }

        /// <summary>
        /// See XriInteractableBridge.IsDistanceGrabbable.
        /// </summary>
        public bool IsDistanceGrabbable
        {
            get => Backend == null || Backend.IsDistanceGrabbable;
            set
            {
                if (Backend != null)
                    Backend.IsDistanceGrabbable = value;
            }
        }

        private XriInteractableBridge Backend
        {
            get
            {
                if (_backend == null)
                    _backend = GetComponent<XriInteractableBridge>();
                return _backend;
            }
        }

        /// <summary>
        /// The VrInteractable on this GameObject or (if none) the first one below it.
        /// </summary>
        public static VrInteractable Find(Component component)
        {
            var interactable = component.GetComponent<VrInteractable>();
            if (interactable == null)
                interactable = component.GetComponentInChildren<VrInteractable>(true);
            return interactable;
        }

        /// <summary>
        /// Makes a part of a Gothic model a handle that a hand grabs at runtime (a water pipe's mouthpiece). The grab
        /// holds it without moving it - the game moves it itself, like VrHinge a door - and only a hand right at it
        /// takes it, one hand at a time. The hands grab it by grabTrigger, a trigger collider on go, which a mob's own
        /// interactable above doesn't count.
        /// Adds VrInteractable, a GothicGrabInteractable set up as a handle (its Rigidbody comes with it) and the
        /// bridge - in this order, as their Awake (on activation) looks for each other. The XR interactable stays
        /// disabled until the bridge's Start has collected the grab trigger (like in the prefabs).
        /// go must be inactive: inject and activate it afterwards. null (logged) if it can't.
        /// </summary>
        public static VrInteractable AddHandle(GameObject go, Collider grabTrigger)
        {
            if (go == null || grabTrigger == null || go.activeSelf)
            {
                var goName = go != null ? go.name : "none";
                Logger.LogError($"[VrInteractable] AddHandle needs an inactive GameObject and a grab trigger " +
                                $"({goName}).", LogCat.VR);
                return null;
            }

            var interactable = go.AddComponent<VrInteractable>();
            var grab = go.AddComponent<GothicGrabInteractable>();
            grab.enabled = false;
            grab.SetUpAsHandle();
            go.AddComponent<XriInteractableBridge>().SetGrabTriggers(grabTrigger);
            return interactable;
        }

        /// <summary>
        /// Releases the interactable from all grabbers.
        /// </summary>
        public void ForceRelease()
        {
            Backend?.ForceRelease();
        }

        /// <summary>
        /// Releases the interactable from all grabbers without a throw: it falls from where it is (ForceRelease throws
        /// it with the hand's last movement, like letting go does).
        /// </summary>
        public void Drop()
        {
            Backend?.Drop();
        }

        private bool _hasWeight;

        /// <summary>
        /// The held item has a weight in the hand: the grip stays in it, gravity and the item's momentum turn the item
        /// around it as far as the hand isn't strong enough (VrItemWeightSimulation). default: weightless.
        /// </summary>
        public void SetWeight(VrItemWeight weight)
        {
            _hasWeight = !weight.IsWeightless;
            Backend?.SetWeight(weight);
        }

        /// <summary>
        /// How the weight turns the held item out of the hand's pose right now, in the item's own space.
        /// </summary>
        public Quaternion WeightTilt => _hasWeight && Backend != null ? Backend.WeightTilt : Quaternion.identity;

        /// <summary>
        /// How far the weight pulls the grip with this tilt, in the space of the hand's item pose (a few cm at most).
        /// </summary>
        public Vector3 GetWeightPull(Quaternion tilt)
        {
            return _hasWeight && Backend != null ? Backend.GetWeightPull(tilt) : Vector3.zero;
        }

        /// <summary>
        /// Something solid touches the held item (VrPhysicsHand).
        /// </summary>
        internal void RaiseBlocked()
        {
            if (_hasWeight)
                Backend?.SetBlocked();
        }

        /// <summary>
        /// The held item stays where it is for the seconds and is shown there (a hit-stop), then blends back into the
        /// hand over blendSeconds.
        /// </summary>
        public void HoldStill(float seconds, float blendSeconds)
        {
            Backend?.HoldStill(seconds);
            if (TryGetComponent<VrHeldItemVisual>(out var visual))
                visual.HoldStill(seconds, blendSeconds);
        }

        /// <summary>
        /// Re-collects the colliders (call after meshes/colliders were added at runtime).
        /// </summary>
        public void SetupColliders(bool isChildLinked = false)
        {
            Backend?.SetupColliders(isChildLinked);
        }

        /// <summary>
        /// Sounds played when this interactable is put into or taken out of a socket.
        /// </summary>
        public void SetSocketSounds(AudioClip socketed, AudioClip unsocketed)
        {
            SocketedSound = socketed;
            UnsocketedSound = unsocketed;
            Backend?.SetSocketSounds(socketed, unsocketed);
        }

        internal void RaiseHoverEntered(VrGrabArgs args)
        {
            HoverEntered?.Invoke(args);
        }

        internal void RaiseHoverExited(VrGrabArgs args)
        {
            HoverExited?.Invoke(args);
        }

        internal void RaiseBeforeGrabbed(VrGrabArgs args)
        {
            BeforeGrabbed?.Invoke(args);
        }

        internal void RaiseGrabbed(VrGrabArgs args)
        {
            Grabbed?.Invoke(args);
        }

        internal void RaiseReleased(VrGrabArgs args)
        {
            Released?.Invoke(args);
            // Whoever set it may not hear of this release (a weapon taken by a socket): the next grab is weightless
            // again.
            if (!IsHeld && _hasWeight)
                SetWeight(default);
        }
    }
}
