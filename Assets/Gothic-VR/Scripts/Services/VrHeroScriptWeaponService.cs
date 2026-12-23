using System.Collections;
using System.Collections.Generic;
using Gothic.Core;
using Gothic.Core.Adapters.Vob;
using Gothic.Core.Domain.Npc;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services;
using Gothic.Core.Services.Culling;
using Gothic.Core.Services.Npc;
using Gothic.Core.Services.Player;
using Gothic.Core.Services.Vobs;
using Gothic.VR.Interaction.Components;
using Gothic.VR.Interaction.Models;
using Reflex.Attributes;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Services
{
    /// <summary>
    /// A script draws or puts away the VR hero's weapon (HeroWeaponDrawRequested / HeroWeaponRemoveRequested, at its
    /// turn among the dialog lines - HeroScriptActionDomain), e.g. Rod's bet (G2), intimidation in The Chronicles Of
    /// Myrtana (a Gothic 2 mod).
    /// - First person: the equipped weapon goes into the VR hand like one taken out of the favorites ring - out of a
    ///   holster if it hangs there, else one out of the backpack (a new item the hand grabs: VRPlayerService counts the
    ///   held one into the inventory, one less in the backpack, so it stays equipped - Gothic: drawn, still in the
    ///   inventory). Melee weapons and crossbows into the right hand, bows into the left (Gothic's ZS_LEFTHAND); the
    ///   other hand if that one is busy, nothing if both are (the player's things aren't dropped). With the draw sound.
    ///   The fight mode follows from the hand (VRWeaponService.UpdateHeroWeaponState: W1H/W2H/Bow/CBow and
    ///   PERC_DRAWWEAPON) - Npc_HasReadiedMeleeWeapon(hero) and Npc_IsInFightMode are true afterwards.
    /// - Put away: an equipped weapon in a hand goes into the backpack with the sheathe sound and stays equipped
    ///   (VrFavoritesService.KeepTakenWeaponEquipped).
    /// - While a cutscene camera shows him his body draws it (HeroSceneWeaponChanged -> VrHeroScenePose) and the
    ///   fight mode is set meanwhile (scripts ask it; VRWeaponService.SetScriptDrawnWeapon holds the draw). When the
    ///   camera ends, a weapon still drawn goes into the VR hand. This service is the one listener of the draw and
    ///   remove requests: it decides hand or body once, so no listener order matters.
    /// - Fists and magic: nothing for the hands (VR fists and runes are the player's own), only the fight mode in a
    ///   cutscene.
    /// Save/load: nothing kept. A weapon in a hand isn't saved as held (VRCarriedItemsSaveService) - after loading it's
    /// in the backpack and still equipped; a cutscene's draw ends with the cutscene.
    /// </summary>
    public class VrHeroScriptWeaponService
    {
        [Inject] private readonly VRPlayerService _vrPlayerService;
        [Inject] private readonly VRWeaponService _vrWeaponService;
        [Inject] private readonly VRCarriedItemsSaveService _carriedItemsSaveService;
        [Inject] private readonly VrFavoritesService _favoritesService;
        [Inject] private readonly PlayerService _playerService;
        [Inject] private readonly VobService _vobService;
        [Inject] private readonly VobMeshCullingService _vobMeshCullingService;
        [Inject] private readonly NpcInventoryService _npcInventoryService;
        [Inject] private readonly CutsceneCameraService _cutsceneCameraService;
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly UnityMonoService _unityMonoService;

        private bool _isInitialized;
        // Counts the removes (and unloads): a draw into the hand that is grabbed a frame later (GrabNextFrame) is
        // dropped if one came meanwhile - AI_RemoveWeapon runs a frame after the draw in a dialog's queue.
        private int _drawGeneration;

        /// <summary>
        /// The fight mode of a script's draw the hero's body shows in a cutscene, NoWeapon if none.
        /// </summary>
        public VmGothicEnums.WeaponState CutsceneDrawnState => _vrWeaponService.ScriptDrawnState;

        /// <summary>
        /// Called once the VR scope is built (ReflexVRSceneInstaller).
        /// </summary>
        public void Init()
        {
            if (_isInitialized)
                return;

            _isInitialized = true;
            GlobalEventDispatcher.HeroWeaponDrawRequested.AddListener(OnDrawRequested);
            GlobalEventDispatcher.HeroWeaponRemoveRequested.AddListener(OnRemoveRequested);
            GlobalEventDispatcher.CutsceneCameraEnded.AddListener(OnCutsceneCameraEnded);
            GlobalEventDispatcher.UnloadGameStart.AddListener(OnUnloadGameStart);
        }

        private void OnUnloadGameStart()
        {
            // VRWeaponService forgets the cutscene's draw itself.
            _drawGeneration++;
        }

        private void OnDrawRequested(ItemInstance item, VmGothicEnums.WeaponState weaponState)
        {
            if (_cutsceneCameraService.IsPlaying)
            {
                // His body draws it (VrHeroScenePose) - the scripts see him armed meanwhile.
                var previous = CutsceneDrawnState;
                if (previous == weaponState)
                    return;
                _vrWeaponService.SetScriptDrawnWeapon(item, weaponState);
                GlobalEventDispatcher.HeroSceneWeaponChanged.Invoke(item, previous, weaponState);
                Logger.Log($"[HeroScriptWeapon] {weaponState} ({item?.Name ?? "no item"}) drawn by the body in the " +
                           "cutscene - into the VR hand once it ends", LogCat.VR);
                return;
            }

            TakeIntoHand(item, weaponState);
        }

        private void OnRemoveRequested()
        {
            _drawGeneration++;
            var previous = CutsceneDrawnState;
            var isCutsceneDraw = previous != VmGothicEnums.WeaponState.NoWeapon;
            if (isCutsceneDraw)
            {
                // Only set while the camera shows him (CutsceneCameraEnded clears it): his body sheathes it.
                _vrWeaponService.ClearScriptDrawnWeapon();
                GlobalEventDispatcher.HeroSceneWeaponChanged.Invoke(null, previous, VmGothicEnums.WeaponState.NoWeapon);
            }
            var count = PutAwayHeldWeapons();
            if (isCutsceneDraw || count > 0)
                _vrWeaponService.UpdateHeroWeaponState();
            if (!isCutsceneDraw && count == 0)
                Logger.Log("[HeroScriptWeapon] Remove weapon: no equipped weapon in a hand - nothing to put away",
                    LogCat.VR);
        }

        private void OnCutsceneCameraEnded(string cameraName)
        {
            var weaponState = CutsceneDrawnState;
            if (weaponState == VmGothicEnums.WeaponState.NoWeapon)
                return;

            var item = _vrWeaponService.ScriptDrawnWeapon;
            // The fight mode stays: the grab into the hand updates it (no PERC_ASSESSREMOVEWEAPON in between).
            _vrWeaponService.ClearScriptDrawnWeapon();
            Logger.Log($"[HeroScriptWeapon] Cutscene {cameraName} over with {weaponState} drawn", LogCat.VR);
            // Fists, magic and a weapon that couldn't go into a hand: the fight mode follows the hands again.
            if (!TakeIntoHand(item, weaponState))
                _vrWeaponService.UpdateHeroWeaponState();
        }

        /// <summary>
        /// The equipped weapon into a VR hand (or it's there already). False if nothing goes into a hand.
        /// </summary>
        private bool TakeIntoHand(ItemInstance item, VmGothicEnums.WeaponState weaponState)
        {
            if (item == null || !WeaponDrawRules.IsWeapon(weaponState))
            {
                Logger.Log($"[HeroScriptWeapon] {weaponState}: the VR hands are the player's own - nothing to take",
                    LogCat.VR);
                return false;
            }

            var rig = _vrPlayerService.Rig;
            var symbolName = _gameStateService.GothicVm.GetSymbolByIndex(item.Index)?.Name;
            if (rig == null || symbolName == null)
            {
                Logger.LogWarning($"[HeroScriptWeapon] {item.Name}: no VR rig or no symbol - not drawn", LogCat.VR);
                return false;
            }

            foreach (var hand in _vrPlayerService.GetHandGrabbers())
            {
                if (_vrPlayerService.GetHeldContainer(hand)?.GetItemInstance()?.Index != item.Index)
                    continue;
                Logger.Log($"[HeroScriptWeapon] {item.Name} is in the {hand.HandSide} hand already", LogCat.VR);
                _vrWeaponService.UpdateHeroWeaponState();
                return true;
            }

            var preferred = weaponState == VmGothicEnums.WeaponState.Bow ? VrHandSide.Left : VrHandSide.Right;
            var other = preferred == VrHandSide.Left ? VrHandSide.Right : VrHandSide.Left;
            var side = IsHandFree(preferred) ? preferred : IsHandFree(other) ? other : (VrHandSide?)null;
            if (side == null)
            {
                Logger.LogWarning($"[HeroScriptWeapon] {item.Name}: both hands are busy - not drawn", LogCat.VR);
                return false;
            }

            var holstered = FindInHolster(item.Index);
            if (holstered != null)
            {
                // Out of the holster like the player's own grab - the holster plays the draw sound.
                var isTaken = rig.TryGrabIntoHand(side.Value, holstered);
                Logger.Log($"[HeroScriptWeapon] {item.Name} out of a holster into the {side} hand: {isTaken}",
                    LogCat.VR);
                return isTaken;
            }

            if (_favoritesService.GetBackpackAmount(symbolName) <= 0)
            {
                Logger.LogWarning($"[HeroScriptWeapon] {item.Name} isn't in the backpack - not drawn", LogCat.VR);
                return false;
            }

            var container = _vobService.CreateItem(symbolName, 1);
            var grabbable = container?.Go != null ? container.Go.GetComponentInChildren<VrInteractable>() : null;
            if (grabbable == null)
            {
                if (container != null)
                    _vobService.RemoveWorldItem(container);
                Logger.LogWarning($"[HeroScriptWeapon] {item.Name}: no grabbable item created - not drawn", LogCat.VR);
                return false;
            }
            // From the hero's inventory: no new item for him.
            container.IsNewItemForHero = false;
            var handModel = _vrPlayerService.GetHandModelGo(side.Value);
            if (handModel != null)
                container.Go.transform.SetPositionAndRotation(handModel.transform.position,
                    handModel.transform.rotation);
            _unityMonoService.StartCoroutine(GrabNextFrame(side.Value, container, grabbable, symbolName,
                _drawGeneration));
            return true;
        }

        /// <summary>
        /// A frame later: a backend may make a freshly spawned item grabbable only in its Start (XRI). Like the
        /// favorites ring: the grab counted it into the inventory - one less in the backpack. A remove (or unload)
        /// meanwhile cancels it: G1's Milten ore scene draws, plays an animation and removes the weapon, the remove
        /// ran first and found nothing, then the weapon stayed drawn.
        /// </summary>
        private IEnumerator GrabNextFrame(VrHandSide side, VobContainer container, VrInteractable grabbable,
            string symbolName, int drawGeneration)
        {
            yield return null;
            if (drawGeneration != _drawGeneration)
            {
                Logger.Log($"[HeroScriptWeapon] {symbolName}: put away before it reached the {side} hand - not drawn",
                    LogCat.VR);
                if (container.Go != null)
                    _vobService.RemoveWorldItem(container);
                yield break;
            }

            var rig = _vrPlayerService.Rig;
            if (container.Go == null || grabbable == null || rig == null || !IsHandFree(side) ||
                !rig.TryGrabIntoHand(side, grabbable))
            {
                Logger.LogWarning($"[HeroScriptWeapon] {symbolName} couldn't be put into the {side} hand - not drawn",
                    LogCat.VR);
                if (container.Go != null)
                    _vobService.RemoveWorldItem(container);
                yield break;
            }

            _vobMeshCullingService.AddCullingEntry(container);
            _playerService.RemoveItem(symbolName, 1);
            _vrWeaponService.PlayDrawSound(container);
            Logger.Log($"[HeroScriptWeapon] {symbolName} drawn into the {side} hand", LogCat.VR);
        }

        /// <summary>
        /// The equipped weapons in the hands back into the backpack with the sheathe sound, still equipped.
        /// </summary>
        private int PutAwayHeldWeapons()
        {
            var hero = _playerService.HeroContainer;
            if (hero == null)
                return 0;

            var held = new List<VobContainer>();
            foreach (var hand in _vrPlayerService.GetHandGrabbers())
            {
                var container = _vrPlayerService.GetHeldContainer(hand);
                if (container != null && !held.Contains(container))
                    held.Add(container);
            }

            var count = 0;
            foreach (var container in held)
            {
                var item = container.GetItemInstance();
                if (item == null || !(item.IsMeleeWeapon() || item.IsRangedWeapon()))
                    continue;
                var symbolName = _gameStateService.GothicVm.GetSymbolByIndex(item.Index)?.Name;
                if (symbolName == null || !_npcInventoryService.IsEquipped(hero.Instance, symbolName))
                    continue;

                _vrWeaponService.PlayUndrawSound(container);
                if (!_vrPlayerService.StoreHeldItem(container))
                    continue;
                _favoritesService.KeepTakenWeaponEquipped(item, symbolName, _favoritesService.GetKind(item, symbolName),
                    isGone: true);
                Logger.Log($"[HeroScriptWeapon] {item.Name} put away into the backpack", LogCat.VR);
                count++;
            }
            return count;
        }

        private VrInteractable FindInHolster(int itemIndex)
        {
            var holsters = _carriedItemsSaveService.Holsters;
            for (var i = 0; i < holsters.Count; i++)
            {
                var content = holsters[i].Held;
                var container = content != null ? content.GetComponentInParent<VobLoader>(true)?.Container : null;
                if (container != null && container.GetItemInstance()?.Index == itemIndex)
                    return content;
            }
            return null;
        }

        private bool IsHandFree(VrHandSide side)
        {
            return (side == VrHandSide.Left ? _vrPlayerService.GrabbedItemLeft : _vrPlayerService.GrabbedItemRight) ==
                   null;
        }
    }
}
