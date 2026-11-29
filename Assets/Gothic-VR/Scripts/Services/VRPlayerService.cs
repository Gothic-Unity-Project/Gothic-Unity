using System;
using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Adapters.Vob;
using Gothic.Core.Const;
using Gothic.Core.Logging;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Player;
using Gothic.Core.Services.Vobs;
using Gothic.VR.Services.Context;
using Gothic.Core;
using Gothic.Core.Services;
using Gothic.Core.Services.Config;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Npc;
using Gothic.VR.Domain.Player;
using Gothic.VR.Interaction.Components;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Interaction.Ports;
using Gothic.VR.Models;
using Reflex.Attributes;
using Gothic.Core.Adapters.Npc;
using Gothic.Core.Extensions;
using UnityEngine;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Services
{
    /// <summary>
    /// Contains global states about the VR player (items in hands).
    /// </summary>
    public class VRPlayerService
    {
        [Inject] private readonly ContextInteractionService _contextInteractionService;
        [Inject] private readonly PlayerService _playerService;
        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly VobService _vobService;
        [Inject] private readonly NpcService _npcService;

        // Gothic.ini heroFallMode, read on first use and again when the menu changes it.
        private VrHeroFallMode? _heroFallMode;
        // Gothic.ini heroLandingView, the same way.
        private VrHeroLandingView? _heroLandingView;
        private bool _hasHeroFallBody;

        public VRPlayerService()
        {
            GlobalEventDispatcher.PlayerPrefUpdated.AddListener(OnPlayerPrefUpdated);
            // The world's objects are gone: nothing held in them any more.
            GlobalEventDispatcher.UnloadGameStart.AddListener(_heldItems.Clear);
            GlobalEventDispatcher.WorldSceneLoaded.AddListener(_heldItems.Clear);
        }

        /// <summary>
        /// The items in a hand right now (VobContainer.IsHeldByPlayer) - kept instead of scanning every VOB. Added on
        /// grab, removed on release, when the object is destroyed (ForgetPlayerCollision) and with the world.
        /// </summary>
        public IReadOnlyCollection<VobContainer> HeldItems => _heldItems;
        private readonly HashSet<VobContainer> _heldItems = new();

        public VRContextInteractionService VRContextInteractionService =>
            _contextInteractionService.GetImpl<VRContextInteractionService>();

        /// <summary>
        /// The player body of the active VR backend. null before the VR player is set up.
        /// </summary>
        public IVrRig Rig => VRContextInteractionService?.Rig;

        /// <summary>
        /// The direct grabbers of both hands (a distance grab ends in the hand too).
        /// </summary>
        public IEnumerable<IVrGrabber> GetHandGrabbers()
        {
            var rig = Rig;
            return rig == null
                ? Enumerable.Empty<IVrGrabber>()
                : rig.HandGrabbers.Where(i => i.Kind == VrGrabberKind.Hand);
        }

        /// <summary>
        /// The hand that holds the item right now - a direct grabber (Kind Hand), not a distance pull still flying it
        /// in. No allocations: asked every physics step (stab finish).
        /// </summary>
        public bool TryGetHoldingHand(VrInteractable interactable, out IVrGrabber hand)
        {
            hand = null;
            var rig = Rig;
            if (interactable == null || rig == null)
                return false;

            var grabbers = rig.HandGrabbers;
            for (var i = 0; i < grabbers.Count; i++)
            {
                if (grabbers[i].Kind != VrGrabberKind.Hand || grabbers[i].Held != interactable)
                    continue;
                hand = grabbers[i];
                return true;
            }
            return false;
        }

        /// <summary>
        /// The Gothic object (VOB, e.g. an item) the grabber holds. null: it holds nothing or no VOB.
        /// </summary>
        public VobContainer GetHeldContainer(IVrGrabber grabber)
        {
            var held = grabber?.Held;
            return held != null ? held.GetComponentInParent<VobLoader>()?.Container : null;
        }

        /// <summary>
        /// Puts an item from the hands into the hero's inventory - like putting it into the backpack - and removes the
        /// world item. Also fine for an item that isn't (or no longer) held.
        /// </summary>
        /// <returns>false if the container isn't an item - nothing changed.</returns>
        public bool StoreHeldItem(VobContainer container)
        {
            if (container?.Vob is not IItem item)
            {
                Logger.LogWarning($"[VRPlayerService] StoreHeldItem: {container?.Vob?.Name ?? "null"} is no item.",
                    LogCat.VR);
                return false;
            }

            // Items held in a hand already count as inventory (SetGrab/UnsetGrab). Release it first, which takes it out
            // of the inventory again - otherwise AddItem() below would duplicate it (x1 -> x2 -> x4).
            var interactable = container.Go != null ? container.Go.GetComponentInChildren<VrInteractable>(true) : null;
            if (interactable != null && interactable.IsHeld)
                interactable.ForceRelease();

            _playerService.AddItem(item.GetSymbolName(), Mathf.Max(1, item.Amount));
            _vobService.RemoveWorldItem(container);
            return true;
        }

        /// <summary>
        /// The backend's hand visual (the VR hand model) - VRHeroBody's arms reach for it.
        /// </summary>
        public GameObject GetHandModelGo(VrHandSide side)
        {
            var hand = VRContextInteractionService?.Rig?.GetHandVisual(side);
            return hand != null ? hand.gameObject : null;
        }

        // True during any active spell (telekinesis, combat targeting or a locked target) - blocks NPC dialog.
        public bool IsSpellActive => IsTelekinesisActive || IsSpellTargetingActive || IsSpellLockActive;
        public bool IsSpellTargetingActive { get; private set; }

        /// <summary>
        /// A thrown spell's target is locked - the far reach is off again, but dialogs stay blocked.
        /// </summary>
        public bool IsSpellLockActive => SpellLockTarget != null;

        /// <summary>
        /// The NPC a thrown spell is locked on (VrSpellLockDomain), null if none - the one place holding the lock:
        /// VRRuneCaster's throw target, VRFocus' highlight.
        /// </summary>
        public NpcContainer SpellLockTarget => _spellLock?.Target;

        // Created on the first throwable rune held (its services live in the VR scene scope).
        private VrSpellLockDomain _spellLock;

        /// <summary>
        /// Every frame while a throwable rune is held and the other hand is free to throw: the rune hand's trigger
        /// locks the NPC it points at, keeps it while held and breaks it (down, out of range or sight).
        /// range: how far the spell flies (VRSpellThrow.Range). true the frame the target got locked.
        /// </summary>
        public bool TickSpellLock(VrHandSide runeHandSide, float range)
        {
            _spellLock ??= new VrSpellLockDomain().Inject();
            return _spellLock.Tick(runeHandSide, range);
        }

        /// <summary>
        /// Unlocks quietly (no free throwing hand). A lock lost by itself still waits for the trigger's release.
        /// </summary>
        public void ClearSpellLock() => _spellLock?.Clear();

        /// <summary>
        /// The rune is gone: unlocks quietly, the next rune starts fresh.
        /// </summary>
        public void EndSpellLock() => _spellLock?.End();

        // Telekinesis state - lives here so it survives VRRuneCaster destruction when one hand releases.
        public bool IsTelekinesisActive { get; private set; }
        public event Action TelekinesisDeactivated;

        // Spell targeting state (combat spells and the lock-on) - the rune hand and how far it aims.
        private VrHandSide _spellTargetingSide;
        private float _spellTargetingRange = VRConstants.DistanceGrabMaxDistance;
        private readonly RaycastHit[] _spellTargetHits = new RaycastHit[16];
        private static readonly VrHandSide[] _hands = { VrHandSide.Left, VrHandSide.Right };

        /// <summary>
        /// Spells aim with the rune hand's aim ray up to the spell's range (GetSpellTarget). The hand's distance grab
        /// is extended as well, so a free hand (ring spells) still highlights what it points at (VRFocus).
        /// </summary>
        public void ActivateSpellTargeting(VrHandSide runeHandSide, float range)
        {
            if (IsSpellTargetingActive || Rig == null)
                return;
            _spellTargetingSide = runeHandSide;
            _spellTargetingRange = range;
            Rig.SetDistanceGrabRange(runeHandSide, range);
            Logger.Log($"[SpellTarget] {runeHandSide} hand distance grab extended to {range} m", LogCat.VR);
            IsSpellTargetingActive = true;
        }

        public void DeactivateSpellTargeting()
        {
            if (!IsSpellTargetingActive)
                return;
            // Telekinesis may still use the longer range.
            if (!IsTelekinesisActive)
                Rig?.ResetDistanceGrabRange(_spellTargetingSide);
            IsSpellTargetingActive = false;
        }

        /// <summary>
        /// The NPC the hand points at (spell targeting), null if none: the closest NPC body along a sphere cast on the
        /// hand's aim ray, within the targeting range, with nothing of the world in between. Not the distance grab's
        /// hover - XRI hovers no far targets with a hand that holds something (the rune).
        /// </summary>
        public NpcContainer GetSpellTarget(VrHandSide side)
        {
            if (Rig == null || !Rig.TryGetAimRay(side, out var aim))
                return null;

            var range = IsSpellTargetingActive ? _spellTargetingRange : VRConstants.DistanceGrabMaxDistance;
            var count = Physics.SphereCastNonAlloc(aim, VRConstants.Magic.SpellTargetCastRadius, _spellTargetHits,
                range, 1 << Constants.VobNpcOrMonsterLayer, QueryTriggerInteraction.Ignore);

            var hero = _npcService.GetHeroContainer();
            NpcContainer target = null;
            var targetHit = default(RaycastHit);
            for (var i = 0; i < count; i++)
            {
                var hit = _spellTargetHits[i];
                // Bodies the cast starts in report distance 0 without a point - nothing to aim at right at the hand.
                if (hit.distance <= 0f || (target != null && hit.distance >= targetHit.distance))
                    continue;

                var npcLoader = hit.collider.GetComponentInParent<NpcLoader>();
                var npc = npcLoader != null && npcLoader.Npc != null ? npcLoader.Npc.GetUserData() : null;
                if (npc == null || npc == hero)
                    continue;

                target = npc;
                targetHit = hit;
            }

            if (target == null)
                return null;

            // The world blocks - a thin ray to the hit point, as the wide sphere would graze the ground.
            var toHit = targetHit.point - aim.origin;
            var distance = toHit.magnitude - VRConstants.Magic.SpellTargetSurfaceTolerance;
            if (distance > 0f && Physics.Raycast(aim.origin, toHit.normalized, distance, 1 << Constants.DefaultLayer,
                    QueryTriggerInteraction.Ignore))
                return null;

            return target;
        }

        /// <summary>
        /// Both hands' distance grab reaches the spell's range - items far away are highlighted (VRFocus) and pulled
        /// with TryTelekinesisGrab. Ends with the first item pulled into a hand.
        /// </summary>
        public void ActivateTelekinesis(float range)
        {
            if (IsTelekinesisActive || Rig == null)
                return;

            foreach (var side in _hands)
            {
                Rig.SetDistanceGrabRange(side, range);
                Logger.Log($"[Telekinesis] {side} hand distance grab extended to {range} m", LogCat.VR);
            }
            foreach (var grabber in Rig.HandGrabbers)
                grabber.Grabbed += OnTelekinesisItemGrabbed;

            IsTelekinesisActive = true;
        }

        public void DeactivateTelekinesis()
        {
            if (!IsTelekinesisActive)
                return;

            var rig = Rig;
            if (rig != null)
            {
                foreach (var side in _hands)
                {
                    if (!IsSpellTargetingActive || side != _spellTargetingSide)
                        rig.ResetDistanceGrabRange(side);
                }
                foreach (var grabber in rig.HandGrabbers)
                    grabber.Grabbed -= OnTelekinesisItemGrabbed;
            }

            IsTelekinesisActive = false;
            TelekinesisDeactivated?.Invoke();
        }

        public bool TryTelekinesisGrab()
        {
            var rig = Rig;
            return rig != null && (rig.TryDistanceGrabHovered(VrHandSide.Right) ||
                                   rig.TryDistanceGrabHovered(VrHandSide.Left));
        }

        private void OnTelekinesisItemGrabbed(VrGrabArgs args)
        {
            if (args.Kind == VrGrabberKind.Distance)
                DeactivateTelekinesis();
        }
        /// <summary>
        /// The player's choice when the game takes the hero's body down - knocked out, dead, asleep (Gothic.ini
        /// [GOTHIC_VR_ACCESSIBILITY] heroFallMode). Its only reader; VrHeroDownPose and VrKnockoutView ask here.
        /// </summary>
        public VrHeroFallMode HeroFallMode
        {
            get
            {
                if (_heroFallMode.HasValue)
                    return _heroFallMode.Value;
                if (_configService.Gothic == null)
                    return (VrHeroFallMode)VRConstants.HeroFallModeDefaultValue;
                _heroFallMode = (VrHeroFallMode)_configService.Gothic.GetInt(VRConstants.IniNames.HeroFallMode,
                    VRConstants.HeroFallModeDefaultValue);
                return _heroFallMode.Value;
            }
        }

        /// <summary>
        /// The player's choice for the view while the hero lies after a deep fall and gets up (Gothic.ini
        /// [GOTHIC_VR_IMMERSION] heroLandingView). Its only reader; VrHeroDownPose asks here.
        /// </summary>
        public VrHeroLandingView HeroLandingView
        {
            get
            {
                if (_heroLandingView.HasValue)
                    return _heroLandingView.Value;
                if (_configService.Gothic == null)
                    return (VrHeroLandingView)VRConstants.HeroLandingViewDefaultValue;
                _heroLandingView = (VrHeroLandingView)_configService.Gothic.GetInt(VRConstants.IniNames.HeroLandingView,
                    VRConstants.HeroLandingViewDefaultValue);
                return _heroLandingView.Value;
            }
        }

        /// <summary>
        /// The one owner of the camera height while the hero is down (knocked out, dead, asleep): true while a VR hero
        /// body that can fall with its camera exists and the player chose to move with it (HeroFallMode) -
        /// VrKnockoutView lowers the view itself (blink) only without it.
        /// </summary>
        public bool IsFallCameraOnHeroBody => _hasHeroFallBody && HeroFallMode == VrHeroFallMode.MoveWithBody;

        /// <summary>
        /// Only VrHeroDownPose writes it (on Bind, SetEnabled, Dispose): a VR hero body exists that can lie down.
        /// </summary>
        public void SetHeroFallBody(bool hasBody)
        {
            _hasHeroFallBody = hasBody;
        }

        private void OnPlayerPrefUpdated(string key, object value)
        {
            if (key == VRConstants.IniNames.HeroFallMode)
                _heroFallMode = null;
            if (key == VRConstants.IniNames.HeroLandingView)
                _heroLandingView = null;
        }

        /// <summary>
        /// The VR hero body lies or stands up (VrHeroDownPose) - crouching isn't sneaking meanwhile (VRHeroMovement).
        /// </summary>
        public bool IsHeroBodyDown { get; set; }

        /// <summary>
        /// The jump running now is a running jump (a leap, VrHeroJumpFall) - the VR hero body plays T_RUNL_2_JUMP for
        /// it, the jump-up otherwise (VrHeroLocomotion). Set at the take-off, false again when the leap ends.
        /// </summary>
        public bool IsRunningJump { get; set; }

        /// <summary>
        /// The VR hero body's walk, run and sneak speeds from its animations at its scale (VrHeroLocomotion), null
        /// without an animated body. VRHeroMovement makes the rig's speeds of them.
        /// </summary>
        public VrHeroSpeeds? HeroBodySpeeds { get; set; }

        /// <summary>
        /// The speed potion works (Mdl_ApplyOverlayMDSTimed HUMANS_SPRINT.MDS) - VRHeroMovement times it.
        /// </summary>
        public bool IsHeroSpeedBoosted { get; set; }

        /// <summary>
        /// The speeds the hero moves with on land (GetHeroSpeeds). VRHeroMovement makes the rig's speeds of them, their
        /// RunThreshold is BS_RUN for the scripts and the body's run animation.
        /// </summary>
        public VrHeroSpeeds HeroSpeeds => GetHeroSpeeds();

        /// <summary>
        /// The VR hero body's speeds, else the rig's own (all 0 before the rig exists). The speed potion runs with its
        /// overlay's own run loop, without one walking and running are half again as fast.
        /// </summary>
        private VrHeroSpeeds GetHeroSpeeds()
        {
            var rig = Rig;
            var speeds = HeroBodySpeeds ?? (rig == null
                ? default
                : new VrHeroSpeeds(rig.DefaultMoveSpeed, rig.DefaultRunSpeed, rig.DefaultMoveSpeed));
            return IsHeroSpeedBoosted && !speeds.IsSpeedOverlayRun ? speeds.WithSpeedPotion() : speeds;
        }

        // Per VrHeroSpeedSource (its value is the index), null = that source doesn't set the speeds.
        private readonly VrHeroSpeedOverride?[] _heroSpeedOverrides =
            new VrHeroSpeedOverride?[Enum.GetValues(typeof(VrHeroSpeedSource)).Length];

        /// <summary>
        /// The speeds instead of the land speeds (HeroSpeeds) - the first source set in VrHeroSpeedSource's order
        /// (water before a transformation), null on land. VRHeroMovement makes the rig's speeds of it.
        /// </summary>
        public VrHeroSpeedOverride? HeroSpeedOverride
        {
            get
            {
                foreach (var speedOverride in _heroSpeedOverrides)
                {
                    if (speedOverride.HasValue)
                        return speedOverride;
                }
                return null;
            }
        }

        /// <summary>
        /// Its source (water, a transformation) moves the hero at these speeds until ClearHeroSpeedOverride - the rig's
        /// speeds are VRHeroMovement's alone.
        /// </summary>
        public void SetHeroSpeedOverride(VrHeroSpeedOverride speedOverride)
        {
            _heroSpeedOverrides[(int)speedOverride.Source] = speedOverride;
        }

        public void ClearHeroSpeedOverride(VrHeroSpeedSource source)
        {
            _heroSpeedOverrides[(int)source] = null;
        }

        public GameObject GrabbedItemLeft;
        public GameObject GrabbedItemRight;

        public enum HandType
        {
            Left,
            Right
        }

        // Who currently holds an item: hands (per side) and sockets. Decides which collisions the item ignores.
        private readonly Dictionary<VrInteractable, HashSet<(VrGrabberKind, VrHandSide)>> _grabbers = new();

        public bool IsDualGrabbed => GrabbedItemLeft != null && GrabbedItemLeft == GrabbedItemRight;

        public bool IsHeldInHand(VrInteractable grabbable)
        {
            return grabbable != null && (GrabbedItemLeft == grabbable.gameObject
                                         || GrabbedItemRight == grabbable.gameObject);
        }

        private bool IsSocketed(VrInteractable grabbable)
        {
            return _grabbers.TryGetValue(grabbable, out var grabbers)
                   && grabbers.Contains((VrGrabberKind.Socket, VrHandSide.Left));
        }

        /// <summary>
        /// An item was grabbed by a hand (directly or by distance). Sockets and other grabbers are ignored.
        /// </summary>
        public void SetGrab(VrGrabArgs args)
        {
            if (!args.IsHandOrDistance)
                return;

            var grabbable = args.Interactable;
            if (args.HandSide == VrHandSide.Left)
            {
                // If we did remote grabbing, this function is called twice (remote grabber+hand grabber).
                // As we already count remote grabbing as "in inventory", we skip it the second time.
                if (GrabbedItemLeft == grabbable.gameObject)
                    return;

                GrabbedItemLeft = grabbable.gameObject;
            }
            else
            {
                // If we did remote grabbing, this function is called twice (remote grabber+hand grabber).
                // As we already count remote grabbing as "in inventory", we skip it the second time.
                if (GrabbedItemRight == grabbable.gameObject)
                    return;

                GrabbedItemRight = grabbable.gameObject;
            }

            // Every item in a hand is the hero's (inventory): NPCs neither detect nor take it.
            var container = grabbable.GetComponentInParent<VobLoader>().Container;
            container.IsHeldByPlayer = true;
            _heldItems.Add(container);

            // If we grabbed the element with second hand, return.
            if (IsDualGrabbed)
                return;

            // Otherwise alter inventory count
            _playerService.PickUpItem(container);
        }

        /// <summary>
        /// An item was released by a hand (directly or by distance). Sockets and other grabbers are ignored.
        /// </summary>
        public void UnsetGrab(VrGrabArgs args)
        {
            if (!args.IsHandOrDistance)
                return;

            var dualGrabPrev = IsDualGrabbed;
            var grabbable = args.Interactable;
            if (args.HandSide == VrHandSide.Left)
            {
                // If we did remote grabbing, this function is called twice (remote grabber+hand grabber).
                // As we already count remote grabbing as "in inventory", we skip it the second time.
                if (GrabbedItemLeft == null)
                    return;

                GrabbedItemLeft = null;
            }
            else
            {
                // If we did remote grabbing, this function is called twice (remote grabber+hand grabber).
                // As we already count remote grabbing as "in inventory", we skip it the second time.
                if (GrabbedItemRight == null)
                    return;

                GrabbedItemRight = null;
            }

            // Still the hero's while the other hand holds it.
            var container = grabbable.GetComponentInParent<VobLoader>().Container;
            container.IsHeldByPlayer = IsHeldInHand(grabbable);
            if (!container.IsHeldByPlayer)
                _heldItems.Remove(container);

            // If we removed one hand from our item.
            if (dualGrabPrev)
                return;

            // Otherwise alter inventory count
            // Released into a socket (holster, backpack): The socket owns the item (inventory) already or next.
            _playerService.DropItem(container, keepOutOfWorld: IsSocketed(grabbable));
        }

        /// <summary>
        /// The player collides with VobItems (stuck at a sword in the ground like in Gothic). Items in our hands or
        /// sockets (hips, back) would push our own CharacterController, so they ignore it while being held.
        ///
        /// Physical hands (like HVR): only the hand holding an item ignores it (a held sword would push the hand
        /// holding it). The other hand still collides with it and can push it. Socketed items ignore both hands,
        /// otherwise reaching for the hip or backpack pushes them around.
        /// </summary>
        public void UpdatePlayerCollision(VrGrabArgs args, bool isGrabbed)
        {
            var grabbable = args.Interactable;
            if (!_grabbers.TryGetValue(grabbable, out var grabbers))
            {
                grabbers = new HashSet<(VrGrabberKind, VrHandSide)>();
                _grabbers[grabbable] = grabbers;
            }

            // Sockets and other grabbers count as one (their HandSide is meaningless).
            var key = args.IsHandOrDistance ? (args.Kind, args.HandSide) : (VrGrabberKind.Socket, VrHandSide.Left);
            if (isGrabbed)
                grabbers.Add(key);
            else
                grabbers.Remove(key);

            if (grabbers.Count == 0)
                _grabbers.Remove(grabbable);

            var isSocketed = grabbers.Contains((VrGrabberKind.Socket, VrHandSide.Left));
            var context = VRContextInteractionService;
            foreach (var hand in context.PhysicsHands)
            {
                var isHolding = grabbers.Contains((VrGrabberKind.Hand, hand.Side))
                                || grabbers.Contains((VrGrabberKind.Distance, hand.Side));
                hand.IgnoreCollisions(grabbable.Colliders, isSocketed || isHolding);
            }

            var characterController = context.Rig?.CharacterController;
            if (characterController == null)
                return;

            var ignoreCharacterController = grabbers.Count > 0;
            foreach (var itemCollider in grabbable.Colliders)
            {
                if (itemCollider != null)
                    Physics.IgnoreCollision(characterController, itemCollider, ignoreCharacterController);
            }
        }

        /// <summary>
        /// The item is destroyed (e.g. put into a chest or eaten) while it might still be held.
        /// </summary>
        public void ForgetPlayerCollision(VrInteractable grabbable)
        {
            _grabbers.Remove(grabbable);
            var container = grabbable != null ? grabbable.GetComponentInParent<VobLoader>()?.Container : null;
            if (container != null)
                _heldItems.Remove(container);
        }
    }
}
