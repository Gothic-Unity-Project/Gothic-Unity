using Gothic.Core;
using Gothic.Core.Adapters.Vob;
using Gothic.Core.Domain.Npc;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Services.Meshes;
using Gothic.Core.Services.Npc;
using Gothic.VR.Services;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Daedalus;
using static Gothic.Core.Models.Vm.VmGothicEnums;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.Player
{
    /// <summary>
    /// The hero's equipped weapons on his VR body, where NPCs carry them (ItemInstanceExtension.GetHolsterSlotName):
    /// the melee weapon at the belt (1H, ZS_SWORD) or on the back (2H, ZS_LONGSWORD), the bow (ZS_BOW) or crossbow
    /// (ZS_CROSSBOW) on the back. Built with the NPCs' weapon mesh builder on the body's own slot bones.
    /// A weapon in a hand (drawn from the favorites ring or grabbed) or in a hip/shoulder holster is the real item -
    /// its copy leaves the body then and comes back when it's in the backpack again. Visual only: no colliders, nothing
    /// to grab. Worker of VRHeroBody (new().Inject(), Initialize/Dispose, Bind per built body, Update per posed frame).
    /// Updated on events only (NpcEquipmentChanged, HeroItemsChanged - every grab, release and holster change moves an
    /// item in or out of the inventory - and WorldSceneLoaded for holsters restored from a save). Per frame only the
    /// eyes' distance to the shown weapons is checked.
    /// A cutscene's draw (VrHeroScenePose) moves the copy into the body's hand (MoveToHand) and back (MoveToHolsters).
    /// Save/load: nothing saved - the loaded equipment (NpcEquipmentChanged) and holsters (WorldSceneLoaded) rebuild
    /// it.
    /// </summary>
    public class VrHeroBodyWeapons
    {
        [Inject] private readonly NpcService _npcService;
        [Inject] private readonly MeshService _meshService;
        [Inject] private readonly VRPlayerService _vrPlayerService;
        [Inject] private readonly VRCarriedItemsSaveService _carriedItemsSaveService;

        // Closer to the eyes than this (meters) a weapon only casts its shadow: a 2H hilt or bow end over the shoulder
        // would fill the view or be cut by the near plane.
        private const float _eyeClearance = 0.2f;

        private readonly VrHeroBodyWeaponSlot _melee = new();
        private readonly VrHeroBodyWeaponSlot _ranged = new();
        private GameObject _body;
        private bool _isDirty = true;

        public void Initialize()
        {
            GlobalEventDispatcher.NpcEquipmentChanged.AddListener(OnNpcEquipmentChanged);
            GlobalEventDispatcher.HeroItemsChanged.AddListener(OnHeroItemsChanged);
            GlobalEventDispatcher.WorldSceneLoaded.AddListener(MarkDirty);
        }

        public void Dispose()
        {
            GlobalEventDispatcher.NpcEquipmentChanged.RemoveListener(OnNpcEquipmentChanged);
            GlobalEventDispatcher.HeroItemsChanged.RemoveListener(OnHeroItemsChanged);
            GlobalEventDispatcher.WorldSceneLoaded.RemoveListener(MarkDirty);
        }

        /// <summary>
        /// A new body (or none): the old meshes went with the old body.
        /// </summary>
        public void Bind(GameObject body)
        {
            _body = body;
            _melee.Forget();
            _ranged.Forget();
            _isDirty = true;
        }

        /// <summary>
        /// After the body was posed this frame. isBodyVisible false: hidden with the body (transformation).
        /// </summary>
        public void Update(bool isBodyVisible, Vector3 eyes)
        {
            if (_body == null)
                return;
            if (_isDirty)
                Refresh();

            _melee.Update(isBodyVisible, eyes, _eyeClearance);
            _ranged.Update(isBodyVisible, eyes, _eyeClearance);
        }

        /// <summary>
        /// A drawn weapon of this fight mode from its body slot into the body's hand (bows and crossbows the left one,
        /// WeaponDrawRules). False if there is none on the body (not equipped, or the real one is in a hand/holster).
        /// </summary>
        public bool MoveToHand(WeaponState weaponState)
        {
            if (_body == null || !WeaponDrawRules.IsWeapon(weaponState))
                return false;
            if (_isDirty)
                Refresh();

            var slot = WeaponDrawRules.IsRanged(weaponState) ? _ranged : _melee;
            var handName = WeaponDrawRules.GetHandSlotName(weaponState);
            var hand = _body.FindChildRecursively(handName);
            if (hand == null || !slot.IsShown || !slot.MoveTo(hand.transform))
            {
                Logger.Log($"[VRHeroBodyWeapons] No {weaponState} weapon on the body to draw into {handName}.",
                    LogCat.VR);
                return false;
            }

            Logger.Log($"[VRHeroBodyWeapons] {weaponState} weapon drawn into {handName}.", LogCat.VR);
            return true;
        }

        /// <summary>
        /// Drawn weapons back to their body slots (sheathed, or the cutscene is over). False if none was in the hand.
        /// </summary>
        public bool MoveToHolsters()
        {
            var wasInHand = _melee.IsInHand || _ranged.IsInHand;
            if (wasInHand)
                Logger.Log("[VRHeroBodyWeapons] Drawn weapon back to the body slot.", LogCat.VR);
            _melee.MoveTo(null);
            _ranged.MoveTo(null);
            return wasInHand;
        }

        private void OnNpcEquipmentChanged(NpcContainer npc)
        {
            if (npc != null && npc == _npcService.GetHeroContainer())
                _isDirty = true;
        }

        private void OnHeroItemsChanged(int itemIndex)
        {
            _isDirty = true;
        }

        private void MarkDirty()
        {
            _isDirty = true;
        }

        private void Refresh()
        {
            _isDirty = false;
            // The same weapons the scripts and NPCs' fights see as equipped (ItemInstanceExtension).
            var equipped = _npcService.GetHeroContainer()?.Props?.EquippedItems;
            RefreshSlot(_melee, WithHolsterSlot(equipped.GetEquippedMeleeWeapon()));
            RefreshSlot(_ranged, WithHolsterSlot(equipped.GetEquippedRangedWeapon()));
        }

        /// <summary>
        /// The weapon, or null if it has no body slot to hang at (a weapon flag on top of another main flag).
        /// </summary>
        private static ItemInstance WithHolsterSlot(ItemInstance item)
        {
            if (item == null || item.GetHolsterSlotName() != null)
                return item;

            Logger.Log($"[VRHeroBodyWeapons] {item.Name} has no body slot (mainflag {item.MainFlag}) - not shown.",
                LogCat.VR);
            return null;
        }

        private void RefreshSlot(VrHeroBodyWeaponSlot slot, ItemInstance item)
        {
            if (item == null)
            {
                if (slot.ItemIndex >= 0)
                    Logger.Log("[VRHeroBodyWeapons] A weapon left the body (unequipped).", LogCat.VR);
                slot.Clear();
                return;
            }

            if (slot.ItemIndex != item.Index)
            {
                // The old mesh goes first: the NPC weapon builder reuses the body slot's first child. Built before, a
                // new weapon of the same slot (knife -> better sword) took the old one's object, which Set destroyed.
                slot.Clear();
                slot.Set(item.Index, Build(item));
            }

            var isShown = !IsOutOfBackpack(item.Index);
            if (isShown != slot.IsShown)
                Logger.Log($"[VRHeroBodyWeapons] {item.Name} " +
                           (isShown ? $"on the body ({item.GetHolsterSlotName()})" : "in a hand or holster"),
                    LogCat.VR);
            slot.SetShown(isShown);
        }

        private GameObject Build(ItemInstance item)
        {
            var slotName = item.GetHolsterSlotName();
            if (_body.FindChildRecursively(slotName) == null)
            {
                Logger.LogWarning($"[VRHeroBodyWeapons] The hero body has no {slotName} - {item.Name} isn't shown.",
                    LogCat.VR);
                return null;
            }

            GameObject go;
            try
            {
                go = _meshService.CreateNpcWeapon(_body, item, (ItemFlags)item.MainFlag, (ItemFlags)item.Flags);
            }
            catch (System.Exception e)
            {
                Logger.LogWarning($"[VRHeroBodyWeapons] Can't build {item.Name} ({item.Visual}): {e.Message}",
                    LogCat.VR);
                return null;
            }
            if (go == null)
            {
                Logger.LogWarning($"[VRHeroBodyWeapons] No mesh for {item.Name} ({item.Visual}).", LogCat.VR);
                return null;
            }

            // Visual only: nothing on the player's body may push him, the hands or NPCs.
            foreach (var collider in go.GetComponentsInChildren<Collider>(true))
                Object.Destroy(collider);
            return go;
        }

        /// <summary>
        /// The weapon's real item is in a hand or a holster (not counting the backpack's slots - that's the backpack).
        /// </summary>
        private bool IsOutOfBackpack(int itemIndex)
        {
            foreach (var held in _vrPlayerService.HeldItems)
            {
                if (held?.Go != null && held.GetItemInstance()?.Index == itemIndex)
                    return true;
            }

            var holsters = _carriedItemsSaveService.Holsters;
            for (var i = 0; i < holsters.Count; i++)
            {
                var content = holsters[i].Held;
                var container = content != null ? content.GetComponentInParent<VobLoader>(true)?.Container : null;
                if (container != null && container.GetItemInstance()?.Index == itemIndex)
                    return true;
            }
            return false;
        }
    }
}
