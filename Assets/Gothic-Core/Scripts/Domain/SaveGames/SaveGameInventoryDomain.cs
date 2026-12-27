using System;
using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Const;
using Gothic.Core.Domain.Meshes.Builder;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;
using Gothic.Core.Models.Vob;
using Gothic.Core.Services;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Context;
using Reflex.Attributes;
using ZenKit.Daedalus;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.SaveGames
{
    /// <summary>
    /// NPC inventories between Gothic's save layout and our runtime layout.
    ///
    /// Runtime: every item is inside the packed strings (one per category, VmGothicEnums.InvCats), equipped ones too.
    /// The equipped items are NpcProperties.EquippedItems, the oCNpc item list is empty. The slots are too, except for
    /// the weapon a goblin or skeleton holds: it's in ZS_RIGHTHAND like in Gothic (Npc_SetToFightMode).
    ///
    /// Gothic (every save, also of a world we left): a part of the inventory is packed (G1: per category, G2: one
    /// string), the rest are item objects with amount and the item's script flags (main flag | flags). Equipped ones
    /// have ITEM_ACTIVE on top and are in their slot too (weapons ZS_SWORD, ..., armor ZS_TORSO). An item object
    /// never is in packed as well. Only the object of a held weapon is an extra one in G2: the item stays in packed.
    /// </summary>
    public class SaveGameInventoryDomain
    {
        private const int _itemActive = (int)VmGothicEnums.ItemFlags.ItemActive;

        [Inject] private readonly ContextGameVersionService _contextGameVersionService;
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly VmCacheService _vmCacheService;

        private readonly SaveGameVobDomain _vobDomain = new SaveGameVobDomain().Inject();


        /// <summary>
        /// An NPC VOB from a save or a revisited world becomes runtime layout: every item object is moved into packed
        /// and leaves its slot. The instance constructor (Npc_SetToFightMode) fills ZS_RIGHTHAND again.
        /// Returns the instance names of the equipped ones (ITEM_ACTIVE).
        /// </summary>
        public List<string> ToRuntimeLayout(INpc vob)
        {
            for (var i = 0; i < vob.SlotCount; i++)
                vob.GetSlot(i).Release();

            SplitPackedInventoryAfterLoad(vob);
            return MoveItemObjectsIntoPacked(vob);
        }

        /// <summary>
        /// The NPC's inventory in Gothic's layout: each equipped item leaves packed and becomes an item object (in its
        /// holster slot for a weapon). Returns the step which brings the runtime layout back (GothicSaveLayoutScope).
        /// Not undone for an NPC whose world we leave: its next visit converts it back (ToRuntimeLayout()).
        /// </summary>
        public Action ToGothicLayout(NpcContainer npc)
        {
            var vob = npc.Vob;
            var packed = vob.Packed.ToArray();
            var slots = new NpcSlotsSnapshot(vob);

            vob.ClearItems();

            var categories = packed.Select(i => i.UnpackItems()).ToList();
            foreach (var itemData in npc.Props.EquippedItems)
            {
                var itemName = _gameStateService.GothicVm.GetSymbolByIndex(itemData.Index)?.Name;
                if (itemName == null)
                    continue;

                if (!TryTakeOne(categories, itemName))
                    Logger.LogWarning($"[SaveGame] Equipped item {itemName} of {vob.Name} isn't in its inventory. " +
                                      "Saved anyway.", LogCat.Loading);

                var item = CreateEquippedItemObject(itemName, itemData, vob.Player);
                vob.AddItem(item);

                var slotName = GetSaveSlotName(itemData);
                if (slotName != null)
                    vob.PutIntoSlot(slotName, item);
            }

            // G1 has the held weapon's object in the item list too, instead of in packed.
            if (!_contextGameVersionService.IsGothic2() && npc.HasFistModeWeapon())
            {
                var heldWeapon = vob.FindSlot(Constants.SlotRightHand).Item;
                TryTakeOne(categories, heldWeapon.Instance);
                vob.AddItem(heldWeapon);
            }

            for (var i = 0; i < categories.Count; i++)
                vob.SetPacked(i, categories[i].PackItems());

            return () =>
            {
                vob.ClearItems();
                for (var i = 0; i < packed.Length; i++)
                    vob.SetPacked(i, packed[i]);
                slots.Restore();
            };
        }

        /// <summary>
        /// The oCNpc slot Gothic puts an equipped item object into: weapons into their holster slot, armor into
        /// ZS_TORSO, helmets into ZS_HELMET (G1/G2 saves: every NPC wearing armor has it there). Gothic.exe dresses an
        /// NPC from this slot when loading: without it every NPC of our save stood there without armor.
        /// </summary>
        private static string GetSaveSlotName(ItemInstance itemData)
        {
            if (itemData.IsHelmet())
                return Constants.SlotHelmet;
            if (itemData.IsTorsoArmor())
                return Constants.SlotTorso;
            return NpcWeaponMeshBuilder.GetHolsterSlotName(itemData);
        }

        /// <summary>
        /// Like Gothic's saves (SaveCompare dumps, G1 and G2): an equipped item can't be focused (ITEM_NFOCUS; not a
        /// rune) and an NPC's has no collision. The hero's picked up weapon keeps it, so we keep the hero's.
        /// </summary>
        private Item CreateEquippedItemObject(string itemName, ItemInstance itemData, bool isHero)
        {
            var flags = _itemActive;
            if ((itemData.MainFlag & (int)VmGothicEnums.ItemFlags.ItemKatRune) == 0)
                flags |= (int)VmGothicEnums.ItemFlags.ItemNFocus;

            var item = _vobDomain.CreateItemObject(itemName, 1, flags);
            if (!isHero)
            {
                item.CdDynamic = false;
                item.CdStatic = false;
            }

            return item;
        }

        private static bool TryTakeOne(List<List<ContentItem>> categories, string itemName)
        {
            foreach (var items in categories)
            {
                var index = items.FindIndex(i => i.Name.EqualsIgnoreCase(itemName));
                if (index < 0)
                    continue;

                if (--items[index].Amount <= 0)
                    items.RemoveAt(index);
                return true;
            }

            return false;
        }

        private List<string> MoveItemObjectsIntoPacked(INpc vob)
        {
            var equippedNames = new List<string>();
            var itemCount = vob.ItemCount;
            if (itemCount == 0)
                return equippedNames;

            var categories = vob.Packed.Select(i => i.UnpackItems()).ToList();

            // Backwards: removing an item doesn't shift the ones still to check.
            for (var i = itemCount - 1; i >= 0; i--)
            {
                var item = vob.GetItem(i);
                vob.RemoveItem(i);
                var itemName = item.GetSymbolName();
                var itemData = _vmCacheService.TryGetItemData(itemName);
                if (itemData == null)
                {
                    Logger.LogWarning($"[SaveGame] Item {itemName} of {vob.Name} doesn't exist in scripts. Skipping.",
                        LogCat.Loading);
                    continue;
                }

                var category = (int)((VmGothicEnums.ItemFlags)itemData.MainFlag).ToInventoryCategory();
                if (category >= categories.Count)
                    category = categories.Count - 1;
                AddToCategory(categories[category], itemName, item.Amount);

                if ((item.Flags & _itemActive) != 0)
                    equippedNames.Add(itemName);
            }

            for (var i = 0; i < categories.Count; i++)
                vob.SetPacked(i, categories[i].PackItems());

            return equippedNames;
        }

        private static void AddToCategory(List<ContentItem> items, string itemName, int amount)
        {
            // Gothic writes amount 1+, VOBs from a .zen 0 (= once).
            amount = Math.Max(1, amount);
            var existing = items.FirstOrDefault(i => i.Name.EqualsIgnoreCase(itemName));
            if (existing != null)
                existing.Amount += amount;
            else
                items.Add(new ContentItem(itemName, amount));
        }

        /// <summary>
        /// G2's packed inventory reader only keeps the first item of the first category (it doesn't skip the ';'
        /// between categories). Comma separated items in category 0 survive. Returns the step which restores the
        /// runtime layout after saving, null for G1.
        /// </summary>
        public Action FlattenPackedInventoryForSave(INpc vob)
        {
            if (!_contextGameVersionService.IsGothic2())
                return null;

            var original = vob.Packed.ToArray();
            vob.SetPacked(0, original.SelectMany(i => i.UnpackItems()).PackItems());
            for (var i = 1; i < original.Length; i++)
                vob.SetPacked(i, string.Empty);

            return () =>
            {
                for (var i = 0; i < original.Length; i++)
                    vob.SetPacked(i, original[i]);
            };
        }

        /// <summary>
        /// G2 saves (Gothic's and FlattenPackedInventoryForSave()) have one packed string: sort every item of a loaded
        /// G2 NPC back into its category.
        /// </summary>
        private void SplitPackedInventoryAfterLoad(INpc vob)
        {
            if (!_contextGameVersionService.IsGothic2())
                return;

            // Our runtime layout never uses category 0 (VmGothicEnums.InvCats starts with 1).
            var packed = vob.Packed;
            if (packed.Count == 0 || packed.Skip(1).Any(i => !string.IsNullOrEmpty(i)))
                return;

            var categories = new Dictionary<int, List<ContentItem>>();
            foreach (var item in packed[0].UnpackItems())
            {
                var itemData = _vmCacheService.TryGetItemData(item.Name);
                if (itemData == null)
                {
                    Logger.LogWarning($"[SaveGame] Item {item.Name} of {vob.Name} doesn't exist in scripts. Skipping.",
                        LogCat.Loading);
                    continue;
                }

                var category = (int)((VmGothicEnums.ItemFlags)itemData.MainFlag).ToInventoryCategory();
                if (!categories.TryGetValue(category, out var items))
                    categories[category] = items = new List<ContentItem>();
                items.Add(item);
            }

            for (var i = 0; i < packed.Count; i++)
                vob.SetPacked(i, categories.TryGetValue(i, out var items) ? items.PackItems() : string.Empty);
        }
    }
}
