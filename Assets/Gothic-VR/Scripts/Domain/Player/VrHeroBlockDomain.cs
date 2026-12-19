using Gothic.Core;
using Gothic.Core.Adapters.Vob;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Services;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Interaction.Ports;
using Gothic.VR.Services;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Domain.Player
{
    /// <summary>
    /// Gothic's parry in VR (option heroBlock), owned by VRHeroBlockService. Its animation holds the weapon with
    /// both hands (one hand at the grip, one at the blade) for one- and two-handed weapons alike - so: both hands on
    /// the same melee weapon and both triggers held. While it lasts the hero's props say so (IsBlocking, the weapon's
    /// material) and where he looks (BlockForward): VRContextHeroBlockService blocks the hits coming from there.
    /// </summary>
    public class VrHeroBlockDomain
    {
        [Inject] private readonly VRPlayerService _vrPlayerService;
        [Inject] private readonly IVrInput _vrInput;
        [Inject] private readonly GameStateService _gameStateService;

        private bool _isBlocking;
        private Transform _head;

        // The held weapon, resolved once per grab.
        private GameObject _cachedHeld;
        private bool _isCachedHeldMeleeWeapon;
        private int _cachedHeldMaterial = -1;

        public VrHeroBlockDomain()
        {
            GlobalEventDispatcher.LoadGameStart.AddListener(OnWorldChanging);
            GlobalEventDispatcher.UnloadGameStart.AddListener(OnWorldChanging);
        }

        public void Tick()
        {
            // No hero yet (menus, loading a world) - nothing to block, every frame until then.
            var hero = (_gameStateService.GothicVm?.GlobalHero as NpcInstance)?.GetUserData();
            if (hero?.Props == null)
                return;

            var isBlocking = TryGetBlockingWeapon(out var material) &&
                             _vrInput.GetButton(VrHandSide.Left, VrButton.Trigger).IsActive &&
                             _vrInput.GetButton(VrHandSide.Right, VrButton.Trigger).IsActive;

            hero.Props.IsBlocking = isBlocking;
            hero.Props.BlockWeaponMaterial = material;
            var head = GetHead();
            if (head != null)
                hero.Props.BlockForward = head.forward;

            if (isBlocking == _isBlocking)
                return;

            _isBlocking = isBlocking;
            Logger.Log($"[HeroBlock] {(isBlocking ? "blocks" : "stops blocking")}", LogCat.Fight);
            if (isBlocking)
                GlobalEventDispatcher.HeroBlockStarted.Invoke();
        }

        private Transform GetHead()
        {
            // A new player rig (scene reload) destroyed the old head: looked up again.
            if (_head != null)
                return _head;
            // IVrRig is a MonoBehaviour: Unity's null check, not ?.
            var rig = _vrPlayerService.Rig;
            if (rig as Object != null)
                _head = rig.Head;
            return _head;
        }

        /// <summary>
        /// Both hands hold the same melee weapon (ITEM_KAT_NF).
        /// </summary>
        private bool TryGetBlockingWeapon(out int material)
        {
            material = -1;
            var held = _vrPlayerService.GrabbedItemLeft;
            if (held == null || held != _vrPlayerService.GrabbedItemRight)
                return false;

            if (held != _cachedHeld)
                CacheHeld(held);

            if (!_isCachedHeldMeleeWeapon)
                return false;
            material = _cachedHeldMaterial;
            return true;
        }

        private void CacheHeld(GameObject held)
        {
            _cachedHeld = held;

            // By its symbol (a world item's vob name isn't always it).
            var container = held.GetComponentInParent<VobLoader>()?.Container;
            _isCachedHeldMeleeWeapon = container != null && container.IsMeleeWeapon();
            _cachedHeldMaterial = _isCachedHeldMeleeWeapon ? container.GetItemInstance()!.Material : -1;
        }

        private void OnWorldChanging()
        {
            _cachedHeld = null;
            _isCachedHeldMeleeWeapon = false;
        }
    }
}
