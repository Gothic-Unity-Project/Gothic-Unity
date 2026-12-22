using System;
using System.Collections.Generic;
using Gothic.Core.Const;
using Gothic.Core.Logging;
using Gothic.VR.Interaction.Backends.Xri;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Interaction.Simulation;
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
        private const string _hoverBoxName = "HoverBox";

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
        /// Hands right at the trigger touch this interactable too. Before its Start (Awake of a component next to it).
        /// </summary>
        public void SetGrabTrigger(Collider grabTrigger)
        {
            GetComponent<XriInteractableBridge>()?.SetGrabTriggers(grabTrigger);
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
        /// Makes a built Gothic object only hoverable by hand, near and far: nothing grabs or uses it (a signpost
        /// shows its name, VRFocus). Adds VrInteractable and the backend's hover-only interactable with its bridge - in
        /// this order, their Awake looks for each other. The bridge's Start collects the colliders below go.
        /// Without a solid collider of its own (Spacer's cdDyn=FALSE: most of The Chronicles Of Myrtana's signs) the
        /// object gets a hover box around its meshes on VobItemSocketedLayer: it collides with nothing, only the hands'
        /// casts find it. null (logged) if go has no mesh to hover.
        /// </summary>
        public static VrInteractable AddHoverOnly(GameObject go)
        {
            if (!HasSolidCollider(go) && !TryAddHoverBox(go))
                return null;

            var interactable = go.AddComponent<VrInteractable>();
            XriInteractableBridge.AddHoverOnly(go);
            return interactable;
        }

        private static bool HasSolidCollider(GameObject go)
        {
            foreach (var goCollider in go.GetComponentsInChildren<Collider>())
            {
                if (goCollider.enabled && !goCollider.isTrigger)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// A box around the object's meshes, in its own space (it turns with it).
        /// </summary>
        private static bool TryAddHoverBox(GameObject go)
        {
            var root = go.transform;
            var hasBounds = false;
            var bounds = new Bounds();
            foreach (var meshFilter in go.GetComponentsInChildren<MeshFilter>())
            {
                var mesh = meshFilter.sharedMesh;
                if (mesh == null)
                    continue;

                var meshBounds = mesh.bounds;
                for (var corner = 0; corner < 8; corner++)
                {
                    var point = meshBounds.center + Vector3.Scale(meshBounds.extents, new Vector3(
                        (corner & 1) == 0 ? -1f : 1f, (corner & 2) == 0 ? -1f : 1f, (corner & 4) == 0 ? -1f : 1f));
                    point = root.InverseTransformPoint(meshFilter.transform.TransformPoint(point));
                    if (hasBounds)
                        bounds.Encapsulate(point);
                    else
                        bounds = new Bounds(point, Vector3.zero);
                    hasBounds = true;
                }
            }

            if (!hasBounds)
            {
                Logger.LogWarning($"[VrInteractable] {go.name} has no collider and no mesh - it can't be hovered.",
                    LogCat.VR);
                return false;
            }

            var boxGo = new GameObject(_hoverBoxName) { layer = Constants.VobItemSocketedLayer };
            boxGo.transform.SetParent(root, false);
            var box = boxGo.AddComponent<BoxCollider>();
            box.center = bounds.center;
            box.size = bounds.size;
            return true;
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

        /// <summary>
        /// The item's weight in the hand: the grip stays in it, gravity and the item's momentum turn the item around it as
        /// far as the hand isn't strong enough. Also its hit-stop (HoldStill).
        /// </summary>
        public VrHeldItemWeight Weight => _weight ??= new VrHeldItemWeight();

        // Created on first use: of all the items in the world at most two are held.
        private VrHeldItemWeight _weight;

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
        }
    }
}
