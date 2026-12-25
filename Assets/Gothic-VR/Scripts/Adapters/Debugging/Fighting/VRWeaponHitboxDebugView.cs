using System.Collections.Generic;
using Gothic.Core;
using Gothic.Core.Adapters.Debugging.Fighting;
using Gothic.Core.Adapters.Vob;
using Gothic.Core.Extensions;
using Gothic.Core.Manager;
using Gothic.Core.Models.Marvin;
using Gothic.VR.Interaction.Components;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Interaction.Ports;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Vobs;

namespace Gothic.VR.Adapters.Debugging.Fighting
{
    /// <summary>
    /// Marvin hitbox view (MarvinView.Hitboxes) of the melee weapons in the hero's hands: their colliders - what
    /// VRWeaponAttackAdapter reports NPC hits with - drawn see-through. On the player rig next to
    /// VRPlayerWeaponInteraction, listening to the same hand grabbers.
    ///
    /// The shapes don't become children of the item: item code looks for its own renderers and mesh filters. They
    /// follow the collider's object in LateUpdate instead, which only runs while a weapon is shown.
    /// </summary>
    public class VRWeaponHitboxDebugView : MonoBehaviour
    {
        [Inject] private readonly MarvinService _marvinService;

        private IVrRig _rig;
        private Material _material;
        // Per held weapon (one for both hands on it): the objects carrying its colliders and their followers.
        private readonly Dictionary<VrInteractable, List<(Transform source, Transform follower)>> _views = new();
        // Reused, so pruning allocates nothing.
        private readonly List<VrInteractable> _destroyed = new();

        private void Awake()
        {
            _rig = GetComponent<IVrRig>();
            foreach (var grabber in _rig.HandGrabbers)
            {
                if (grabber.Kind != VrGrabberKind.Hand)
                    continue;
                grabber.Grabbed += OnGrabbed;
                grabber.Released += OnReleased;
            }
            GlobalEventDispatcher.MarvinViewChanged.AddListener(OnViewChanged);
            enabled = false;
        }

        private void OnDestroy()
        {
            GlobalEventDispatcher.MarvinViewChanged.RemoveListener(OnViewChanged);
            if (_rig != null)
            {
                foreach (var grabber in _rig.HandGrabbers)
                {
                    grabber.Grabbed -= OnGrabbed;
                    grabber.Released -= OnReleased;
                }
            }
            foreach (var interactable in new List<VrInteractable>(_views.Keys))
                RemoveView(interactable);
            if (_material != null)
                Destroy(_material);
        }

        private void OnGrabbed(VrGrabArgs args)
        {
            if (_marvinService.IsViewOn(MarvinView.Hitboxes))
                TryAddView(args.Interactable);
        }

        /// <summary>
        /// The other hand may still hold it.
        /// </summary>
        private void OnReleased(VrGrabArgs args)
        {
            foreach (var grabber in _rig.HandGrabbers)
            {
                if (grabber.Kind == VrGrabberKind.Hand && grabber.HandSide != args.HandSide &&
                    grabber.Held == args.Interactable)
                    return;
            }
            RemoveView(args.Interactable);
        }

        private void OnViewChanged(MarvinView view, bool isOn)
        {
            if (view != MarvinView.Hitboxes)
                return;

            foreach (var grabber in _rig.HandGrabbers)
            {
                if (grabber.Kind != VrGrabberKind.Hand)
                    continue;
                if (isOn)
                    TryAddView(grabber.Held);
            }
            if (!isOn)
            {
                foreach (var interactable in new List<VrInteractable>(_views.Keys))
                    RemoveView(interactable);
            }
        }

        private void TryAddView(VrInteractable interactable)
        {
            if (interactable == null || _views.ContainsKey(interactable) || !IsMeleeWeapon(interactable) ||
                ColliderDebugVisual.BaseMaterial == null)
                return;

            _material ??= new Material(ColliderDebugVisual.BaseMaterial) { color = ColliderDebugVisual.ColorWeapon };
            var followers = new List<(Transform source, Transform follower)>();
            foreach (var itemCollider in interactable.Colliders)
            {
                if (itemCollider == null)
                    continue;

                var source = itemCollider.transform;
                var follower = GetFollower(followers, source, interactable.name);
                ColliderDebugVisual.Create(itemCollider, follower, _material, $"{itemCollider.GetType().Name}Debug");
            }

            if (followers.Count == 0)
                return;
            _views[interactable] = followers;
            enabled = true;
            LateUpdate();
        }

        private static Transform GetFollower(List<(Transform source, Transform follower)> followers, Transform source,
            string itemName)
        {
            foreach (var (existingSource, existingFollower) in followers)
            {
                if (existingSource == source)
                    return existingFollower;
            }
            var follower = new GameObject($"WeaponHitboxDebug_{itemName}").transform;
            followers.Add((source, follower));
            return follower;
        }

        private static bool IsMeleeWeapon(VrInteractable interactable)
        {
            var container = interactable.GetComponentInParent<VobLoader>()?.Container;
            return container?.Vob is IItem && container.GetItemInstance()?.IsMeleeWeapon() == true;
        }

        private void RemoveView(VrInteractable interactable)
        {
            if (interactable == null || !_views.Remove(interactable, out var followers))
                return;
            foreach (var (_, follower) in followers)
            {
                if (follower != null)
                    Destroy(follower.gameObject);
            }
            enabled = _views.Count > 0;
        }

        private void LateUpdate()
        {
            PruneDestroyed();
            foreach (var followers in _views.Values)
            {
                foreach (var (source, follower) in followers)
                {
                    if (source == null || follower == null)
                        continue;
                    follower.SetPositionAndRotation(source.position, source.rotation);
                    follower.localScale = source.lossyScale;
                }
            }
        }

        /// <summary>
        /// An item destroyed while held sends no Released event - its key is a dead object then.
        /// </summary>
        private void PruneDestroyed()
        {
            foreach (var interactable in _views.Keys)
            {
                if (interactable == null)
                    _destroyed.Add(interactable);
            }
            if (_destroyed.Count == 0)
                return;

            foreach (var interactable in _destroyed)
            {
                if (!_views.Remove(interactable, out var followers))
                    continue;
                foreach (var (_, follower) in followers)
                {
                    if (follower != null)
                        Destroy(follower.gameObject);
                }
            }
            _destroyed.Clear();
            enabled = _views.Count > 0;
        }
    }
}
