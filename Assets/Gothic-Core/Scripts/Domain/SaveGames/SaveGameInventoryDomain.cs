using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Vm;
using Gothic.Core.Models.Vob;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Context;
using Reflex.Attributes;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.SaveGames
{
    /// <summary>
    /// NPC inventories between Gothic's save layout and our runtime layout.
    ///
    /// Runtime: every item is inside the packed strings (one per category, VmGothicEnums.InvCats), equipped ones too.
    /// The oCNpc item list only marks the equipped items: one item object each with Flags = ITEM_ACTIVE exactly.
    ///
    /// Gothic (original saves): a part of the inventory is packed (G1: per category, G2: one string), the rest are
    /// item objects with amount and the item's script flags (main flag | flags), equipped ones with ITEM_ACTIVE
    /// on top. An item object never is in packed as well.
    /// </summary>
    public class SaveGameInventoryDomain
    {
        private const int _equipMarkerFlags = (int)VmGothicEnums.ItemFlags.ItemActive;

        [Inject] private readonly ContextGameVersionService _contextGameVersionService;
        [Inject] private readonly VmCacheService _vmCacheService;


        /// <summary>
        /// An NPC VOB from a save or a revisited world becomes runtime layout. Item objects of Gothic's layout are
        /// moved into packed, equipped ones stay as markers (EquipMarkers()). Runtime markers are kept: a VOB in
        /// runtime layout is left as it is.
        /// </summary>
        public void ToRuntimeLayout(INpc vob)
        {
            SplitPackedInventoryAfterLoad(vob);
            MoveItemObjectsIntoPacked(vob);
        }

        /// <summary>
        /// Instance names of the equipped items (the markers of the runtime layout).
        /// </summary>
        public IEnumerable<string> GetEquippedItemNames(INpc vob)
        {
            return vob.Items
                .Where(i => (i.Flags & (int)VmGothicEnums.ItemFlags.ItemActive) != 0)
                .Select(i => i.GetSymbolName());
        }

        /// <summary>
        /// The runtime layout's equipped item marker. Gothic writes the item's main flag as well (never 0).
        /// </summary>
        public static Item CreateEquipMarker(string itemName)
        {
            return new Item
            {
                Name = itemName,
                Instance = itemName,
                Amount = 1,
                Flags = _equipMarkerFlags,
                PhysicsEnabled = false
            };
        }

        private static bool IsEquipMarker(IItem item)
        {
            return item.Flags == _equipMarkerFlags;
        }

        private void MoveItemObjectsIntoPacked(INpc vob)
        {
            var itemCount = vob.ItemCount;
            if (itemCount == 0)
                return;

            var categories = vob.Packed.Select(i => i.UnpackItems()).ToList();
            var equippedNames = new List<string>();
            var movedCount = 0;

            // Backwards: removing an item doesn't shift the ones still to check.
            for (var i = itemCount - 1; i >= 0; i--)
            {
                var item = vob.GetItem(i);
                if (IsEquipMarker(item))
                    continue;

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
                movedCount++;

                if ((item.Flags & (int)VmGothicEnums.ItemFlags.ItemActive) != 0)
                    equippedNames.Add(itemName);
            }

            if (movedCount == 0)
                return;

            for (var i = 0; i < categories.Count; i++)
                vob.SetPacked(i, categories[i].PackItems());
            foreach (var itemName in equippedNames)
                vob.AddItem(CreateEquipMarker(itemName));
        }

        private static void AddToCategory(List<ContentItem> items, string itemName, int amount)
        {
            // Gothic writes amount 1+, VOBs from a .zen 0 (= once).
            amount = System.Math.Max(1, amount);
            var existing = items.FirstOrDefault(i => i.Name.EqualsIgnoreCase(itemName));
            if (existing != null)
                existing.Amount += amount;
            else
                items.Add(new ContentItem(itemName, amount));
        }

        /// <summary>
        /// G2's packed inventory reader only keeps the first item of the first category (it doesn't skip the ';'
        /// between categories). Comma separated items in category 0 survive. Returns the original values to restore
        /// the runtime layout after saving.
        /// </summary>
        public string[] FlattenPackedInventoryForSave(INpc vob)
        {
            if (!_contextGameVersionService.IsGothic2())
                return null;

            var original = vob.Packed.ToArray();
            vob.SetPacked(0, original.SelectMany(i => i.UnpackItems()).PackItems(','));
            for (var i = 1; i < original.Length; i++)
                vob.SetPacked(i, string.Empty);

            return original;
        }

        public void RestorePackedInventory(INpc vob, string[] original)
        {
            if (original == null)
                return;

            for (var i = 0; i < original.Length; i++)
                vob.SetPacked(i, original[i]);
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
