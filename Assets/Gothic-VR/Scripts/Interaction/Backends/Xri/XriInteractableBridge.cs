using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Logging;
using Gothic.VR.Interaction.Components;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Interaction.Ports;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Filtering;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Climbing;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Interaction.Backends.Xri
{
    /// <summary>
    /// Sits next to an XRI interactable (GothicGrabInteractable for items, XRSimpleInteractable for mobs and NPCs)
    /// and its VrInteractable. Forwards XRI's hover/select events synchronously to the VrInteractable and executes
    /// its commands on the interactable.
    ///
    /// The XRI interactable is disabled in the prefab and enabled by this bridge in Start, once the colliders of the
    /// Gothic mesh exist.
    ///
    /// A climbable with an IVrGripOffset next to it (a ledge anchor in the jump reach) pulls the body when a hand
    /// grips it directly, before XRI's ClimbProvider holds the hand (PullToGrip).
    /// </summary>
    public class XriInteractableBridge : MonoBehaviour
    {
        // A grip offset shorter than this (m) grips where the hand is.
        private const float GripMinPull = 0.01f;

        // A pulled hand this far (m) from its grip a frame later is off its hold: warned.
        private const float GripPullTolerance = 0.05f;

        // Once per session for all bridges: the cause is the same each time.
        private static bool _isGripPullWarned;

        // Hover-only interactables (AddHoverOnly): no interactor may select them.
        private static readonly XRSelectFilterDelegate _noSelect = new((_, _) => false);

        [Tooltip("Trigger colliders that count for hovering and grabbing by hand anyway (XRI ignores triggers). " +
                 "E.g. the backpack's grab volume, which HVR used, as its hull alone is hard to grab.")]
        [SerializeField]
        private Collider[] _grabTriggers;

        private readonly Dictionary<IXRInteractor, VrGrabArgs> _selectArgs = new();
        private readonly HashSet<IXRInteractor> _handHovers = new();
        private readonly List<Collider> _colliderBuffer = new();
        private readonly List<Collider> _previousColliders = new();
        // The colliders changed, but the interaction manager still maps the ones of the last registration.
        private bool _isMappingStale;

        private XRBaseInteractable _xrInteractable;
        private VrInteractable _interactable;
        // Climbables only: asked how far a hand's grip pulls the body, null for most.
        private IVrGripOffset _gripOffset;
        private bool _isSubscribed;
        private float _lastHandReleaseTime = float.NegativeInfinity;
        private bool _isGrabEnabled = true;
        private bool _isStarted;

        public bool IsHeld => _xrInteractable != null && _xrInteractable.isSelected;

        /// <summary>
        /// True if a grab only "uses" the object (talk to an NPC, use a mob): nothing moves, nothing follows the hand
        /// and no BeforeGrabbed is raised. Mobs and NPCs carry an XRSimpleInteractable (select = use/talk), items a
        /// GothicGrabInteractable.
        /// </summary>
        public bool IsSelectOnly => _xrInteractable != null && _xrInteractable is not XRGrabInteractable;

        /// <summary>
        /// Selected by a player hand (XriGrabberBridge).
        /// </summary>
        public bool IsHeldByHand
        {
            get
            {
                if (_xrInteractable == null)
                    return false;

                foreach (var interactor in _xrInteractable.interactorsSelecting)
                {
                    if (interactor is Component component && component.TryGetComponent(out XriGrabberBridge _))
                        return true;
                }

                return false;
            }
        }

        public IReadOnlyList<Collider> Colliders => _xrInteractable != null
            ? _xrInteractable.colliders
            : System.Array.Empty<Collider>();

        /// <summary>
        /// false: no hand or socket can hover or grab it (e.g. a spell's invisible rune riding on the hand).
        /// The XR interactable is enabled in Start (runtime colliders), only if grabbing is enabled by then.
        /// </summary>
        public bool IsGrabEnabled
        {
            get => _isGrabEnabled;
            set
            {
                _isGrabEnabled = value;
                if (_isSubscribed && _isStarted)
                    _xrInteractable.enabled = value;
            }
        }

        /// <summary>
        /// true: while one hand holds it, the other hand can't grab it (a throwable spell's rune: the other hand
        /// throws).
        /// </summary>
        public bool IsOneHandOnly
        {
            get => _xrInteractable is GothicGrabInteractable grab && grab.IsOneHandOnly;
            set
            {
                if (_xrInteractable is GothicGrabInteractable grab)
                    grab.IsOneHandOnly = value;
            }
        }

        /// <summary>
        /// false: only a hand right at it grabs it, no distance grab (the favorites ring's items).
        /// </summary>
        public bool IsDistanceGrabbable
        {
            get => _xrInteractable is not GothicGrabInteractable grab || grab.IsDistanceGrabbable;
            set
            {
                if (_xrInteractable is GothicGrabInteractable grab)
                    grab.IsDistanceGrabbable = value;
            }
        }

        private void Awake()
        {
            _interactable = GetComponent<VrInteractable>();
            _xrInteractable = GetComponent<XRBaseInteractable>();
            if (_interactable == null || _xrInteractable == null)
            {
                Logger.LogError($"[XRI] {name} needs a VrInteractable and an XR interactable next to " +
                                $"{nameof(XriInteractableBridge)}.", LogCat.VR);
                return;
            }

            if (_xrInteractable is ClimbInteractable)
                _gripOffset = GetComponent<IVrGripOffset>();

            _xrInteractable.hoverEntered.AddListener(OnHoverEntered);
            _xrInteractable.hoverExited.AddListener(OnHoverExited);
            _xrInteractable.selectEntered.AddListener(OnSelectEntered);
            _xrInteractable.selectExited.AddListener(OnSelectExited);
            _isSubscribed = true;
        }

        private void Start()
        {
            if (!_isSubscribed)
                return;

            // Gothic meshes and their colliders are created at runtime, after XRI collected the colliders in Awake.
            CollectColliders();

            // The climb range (ClimbInteractable.maxInteractionDistance) is measured to the ladder's body.
            if (_xrInteractable is ClimbInteractable)
                _xrInteractable.getDistanceOverride = GetDistanceToBounds;

            _isStarted = true;
            _xrInteractable.enabled = _isGrabEnabled;
        }

        private void OnDestroy()
        {
            if (!_isSubscribed || _xrInteractable == null)
                return;

            _xrInteractable.hoverEntered.RemoveListener(OnHoverEntered);
            _xrInteractable.hoverExited.RemoveListener(OnHoverExited);
            _xrInteractable.selectEntered.RemoveListener(OnSelectEntered);
            _xrInteractable.selectExited.RemoveListener(OnSelectExited);
        }

        public void ForceRelease()
        {
            if (IsHeld && _xrInteractable.interactionManager != null)
                _xrInteractable.interactionManager.CancelInteractableSelection((IXRSelectInteractable)_xrInteractable);
        }

        /// <summary>
        /// Like ForceRelease, but a grabbable isn't thrown with the hand's last movement.
        /// </summary>
        public void Drop()
        {
            if (_xrInteractable is GothicGrabInteractable grab)
                grab.DropWithoutThrow();
            else
                ForceRelease();
        }

        /// <summary>
        /// Re-collects the colliders. The interaction manager maps colliders to interactables on registration only,
        /// therefore an enabled interactable is registered again (not while it's held or hovered).
        /// </summary>
        /// <param name="isChildLinked">Colliders on child GameObjects grab this interactable too (XRI maps every
        /// collected collider anyway).</param>
        public void SetupColliders(bool isChildLinked = false)
        {
            if (!_isSubscribed)
                return;

            _previousColliders.Clear();
            _previousColliders.AddRange(_xrInteractable.colliders);
            CollectColliders();
            if (_previousColliders.Count != _xrInteractable.colliders.Count ||
                !_previousColliders.SequenceEqual(_xrInteractable.colliders))
                _isMappingStale = true;
            _previousColliders.Clear();

            // A disabled interactable registers the current colliders when it's enabled.
            if (!_xrInteractable.isActiveAndEnabled)
            {
                _isMappingStale = false;
                return;
            }

            // Unchanged since the last registration (most mobs on load): the manager's mapping is still right. Held
            // or hovered: stays stale, the next call registers it again.
            if (!_isMappingStale || _xrInteractable.isSelected || _xrInteractable.isHovered)
                return;

            _xrInteractable.enabled = false;
            _xrInteractable.enabled = true;
            _isMappingStale = false;
        }

        public void SetSocketSounds(AudioClip socketed, AudioClip unsocketed)
        {
            // Nothing to do: VrInteractable keeps the clips and VrSocketSlot plays them (backend-neutral).
        }

        /// <summary>
        /// A player hand released this interactable within the last seconds (XriSocketBridge takes such items).
        /// </summary>
        public bool IsJustReleasedByHand(float seconds)
        {
            return Time.time - _lastHandReleaseTime <= seconds;
        }

        /// <summary>
        /// For VrInteractable.AddHoverOnly, next to its VrInteractable: an XRSimpleInteractable no one can select (a
        /// grip on it grabs nothing, like a plain mob in Gothic) and this bridge. The interactable is enabled in Start,
        /// with the colliders found by then (like in the prefabs).
        /// </summary>
        internal static void AddHoverOnly(GameObject go)
        {
            var simple = go.AddComponent<XRSimpleInteractable>();
            simple.enabled = false;
            simple.selectFilters.Add(_noSelect);
            go.AddComponent<XriInteractableBridge>();
        }

        /// <summary>
        /// The trigger colliders hands grab it by, for a bridge added at runtime (VrInteractable.AddHandle) - before Start.
        /// </summary>
        internal void SetGrabTriggers(params Collider[] grabTriggers)
        {
            _grabTriggers = grabTriggers;
        }

        /// <summary>
        /// Called by GothicGrabInteractable before XRI moves the interactable (BeforeGrabbed of HVR).
        /// </summary>
        internal void OnSelectEntering(SelectEnterEventArgs args)
        {
            if (!_isSubscribed)
                return;

            var grabArgs = CreateSelectArgs(args.interactorObject);
            _selectArgs[args.interactorObject] = grabArgs;

            if (args.interactorObject is Component component && component.TryGetComponent(out XriGrabberBridge grabber))
                grabber.RaiseBeforeGrabbed(grabArgs);

            _interactable.RaiseBeforeGrabbed(grabArgs);
        }

        private void CollectColliders()
        {
            GetComponentsInChildren(_colliderBuffer);
            _xrInteractable.colliders.Clear();
            foreach (var itemCollider in _colliderBuffer)
            {
                // Same as XRI: triggers are usually snap volumes and don't count.
                if (!itemCollider.isTrigger)
                    _xrInteractable.colliders.Add(itemCollider);
            }

            _colliderBuffer.Clear();

            // Only the near casters of the hands see them (XriGrabberBridge), the far ray ignores triggers.
            if (_grabTriggers != null)
            {
                foreach (var grabTrigger in _grabTriggers)
                {
                    if (grabTrigger != null && !_xrInteractable.colliders.Contains(grabTrigger))
                        _xrInteractable.colliders.Add(grabTrigger);
                }
            }

            if (_xrInteractable.colliders.Count == 0)
                Logger.LogWarning($"[XRI] {name} has no colliders. It can't be grabbed or hovered.", LogCat.VR);
        }

        /// <summary>
        /// Distance to the colliders' bounds. XRI's own modes measure to the collider's transform (the ladder's base)
        /// or need Collider.ClosestPoint, which Gothic's concave mesh colliders don't support.
        /// </summary>
        private DistanceInfo GetDistanceToBounds(IXRInteractable interactable, Vector3 position)
        {
            var result = new DistanceInfo { distanceSqr = float.MaxValue, point = position };
            foreach (var itemCollider in interactable.colliders)
            {
                if (itemCollider == null || !itemCollider.enabled)
                    continue;

                var distanceSqr = itemCollider.bounds.SqrDistance(position);
                if (distanceSqr >= result.distanceSqr)
                    continue;

                result.distanceSqr = distanceSqr;
                result.point = itemCollider.bounds.ClosestPoint(position);
                result.collider = itemCollider;
            }

            return result;
        }

        private VrGrabArgs CreateSelectArgs(IXRInteractor interactor)
        {
            if (interactor is Component component && component.TryGetComponent(out XriGrabberBridge grabber))
                return grabber.CreateSelectArgs(_interactable, _xrInteractable);

            return CreateOtherArgs(interactor);
        }

        private VrGrabArgs CreateOtherArgs(IXRInteractor interactor)
        {
            var kind = interactor is XRSocketInteractor ? VrGrabberKind.Socket : VrGrabberKind.Other;
            var grabberGo = interactor is Component component ? component.gameObject : null;
            return new VrGrabArgs(kind, VrHandSide.Left, _interactable, grabberGo);
        }

        /// <summary>
        /// Only hands hover (focus label, highlight). With both hands on one object, HoverEntered is raised for the
        /// first and HoverExited for the last hand, so that the label doesn't vanish while one hand still hovers.
        /// Near-Far hovers only its closest target, so overlapping objects don't flicker.
        /// </summary>
        private void OnHoverEntered(HoverEnterEventArgs args)
        {
            if (args.interactorObject is not Component component ||
                !component.TryGetComponent(out XriGrabberBridge grabber))
                return;

            if (_handHovers.Add(args.interactorObject) && _handHovers.Count == 1)
                _interactable.RaiseHoverEntered(grabber.CreateHoverArgs(_interactable, _xrInteractable));
        }

        private void OnHoverExited(HoverExitEventArgs args)
        {
            if (args.interactorObject is not Component component ||
                !component.TryGetComponent(out XriGrabberBridge grabber))
                return;

            if (_handHovers.Remove(args.interactorObject) && _handHovers.Count == 0)
                _interactable.RaiseHoverExited(grabber.CreateHoverArgs(_interactable, _xrInteractable));
        }

        private void OnSelectEntered(SelectEnterEventArgs args)
        {
            if (!_selectArgs.TryGetValue(args.interactorObject, out var grabArgs))
            {
                // Interactables without GothicGrabInteractable (e.g. XRSimpleInteractable) have no OnSelectEntering.
                grabArgs = CreateSelectArgs(args.interactorObject);
                _selectArgs[args.interactorObject] = grabArgs;
            }

            if (_gripOffset != null && grabArgs.Kind == VrGrabberKind.Hand)
                PullToGrip(args.interactorObject, grabArgs);

            _interactable.RaiseGrabbed(grabArgs);
        }

        /// <summary>
        /// Moves the body by the climbable's grip offset (IVrGripOffset), so that the climb starts with the hand on
        /// its hold. XRI 3.6.1: ClimbInteractable.OnSelectEntered raises selectEntered (this listener) before
        /// ClimbProvider.StartClimbGrab, which anchors the hand at its world position then - with all
        /// allowFree*Movement on, moving the anchor afterwards changes nothing. So the move happens here, within the
        /// select event; CheckPulledGrip warns once if that order ever changes. Not while a hand already climbs: the
        /// move would tear that hand off its hold, this one grips where it is.
        /// </summary>
        private void PullToGrip(IXRSelectInteractor interactor, VrGrabArgs grabArgs)
        {
            var rig = interactor is Component component ? component.GetComponentInParent<XriRig>() : null;
            if (rig == null)
                return;

            var hand = grabArgs.HandSide == VrHandSide.Left ? rig.LeftHand : rig.RightHand;
            var start = hand.position;
            var offset = _gripOffset.GetGripOffset(start);
            if (offset.sqrMagnitude < GripMinPull * GripMinPull)
                return;

            if (rig.IsClimbing)
            {
                Logger.Log($"[XRI] Grip pull: the {grabArgs.HandSide} hand grips {name} at {transform.position} " +
                           $"{offset.magnitude:F2} m off, where it is - another hand climbs already.", LogCat.VR);
                return;
            }

            rig.PullBody(offset);
            var pulled = Vector3.Distance(start, hand.position);
            Logger.Log($"[XRI] Grip pull: the {grabArgs.HandSide} hand gripped {name} at {transform.position} from " +
                       $"{offset.magnitude:F2} m, the body was pulled {pulled:F2} m.", LogCat.VR);

            if (!_isGripPullWarned && offset.magnitude > GripPullTolerance)
                StartCoroutine(CheckPulledGrip(hand, start + offset));
        }

        /// <summary>
        /// A frame after a pulled grip, once XRI's climb held the hand: it should be at its grip. If not, a wall
        /// stopped the body, or XRI's climb no longer anchors after selectEntered (an XRI upgrade, see
        /// Docs/ledge-climbing.md > Pitfalls) - then every pulled grip hangs off its hold.
        /// </summary>
        private IEnumerator CheckPulledGrip(Transform hand, Vector3 grip)
        {
            yield return null;

            var distance = Vector3.Distance(hand.position, grip);
            if (_isGripPullWarned || !IsHeld || distance <= GripPullTolerance)
                yield break;

            _isGripPullWarned = true;
            Logger.LogWarning($"[XRI] Grip pull: the hand holding {name} is {distance:F2} m off its grip - a wall " +
                              "stopped the body, or XRI's ClimbProvider anchored the hand before the pull " +
                              "(Docs/ledge-climbing.md > Pitfalls). Warned once.", LogCat.VR);
        }

        private void OnSelectExited(SelectExitEventArgs args)
        {
            if (!_selectArgs.Remove(args.interactorObject, out var grabArgs))
                grabArgs = CreateOtherArgs(args.interactorObject);

            if (args.interactorObject is Component component && component.TryGetComponent(out XriGrabberBridge _))
                _lastHandReleaseTime = Time.time;

            _interactable.RaiseReleased(grabArgs);
        }
    }
}
