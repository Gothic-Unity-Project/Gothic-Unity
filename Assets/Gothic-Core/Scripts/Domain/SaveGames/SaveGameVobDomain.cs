using System;
using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Vob;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.StaticCache;
using Reflex.Attributes;
using ZenKit;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.SaveGames
{
    /// <summary>
    /// VOBs of a world between Gothic's save layout and our runtime layout.
    ///
    /// Chests: Gothic saves their content as item objects (oCMobContainer item list, amount per object). `contains`
    /// keeps the .zen's initial content, which Gothic ignores when it loads a save. At runtime, the content is the
    /// `contains` string (ContentItemExtension.UnpackContainerContents) and the item list is empty. We write the item
    /// objects and an empty `contains`.
    ///
    /// World items: Gothic writes amount 1+ and the item's script flags, a .zen amount 0 and flags 0 - every reader
    /// treats amount 0 as 1. Gothic doesn't draw an item without a bounding box (dropped or inserted by us).
    /// </summary>
    public class SaveGameVobDomain
    {
        [Inject] private readonly ContextGameVersionService _contextGameVersionService;
        [Inject] private readonly VmCacheService _vmCacheService;
        [Inject] private readonly StaticCacheService _staticCacheService;


        /// <summary>
        /// Once per world read from a save, before its VOBs are created. A world in runtime layout stays as it is.
        /// </summary>
        public void ToRuntimeLayout(IEnumerable<IVirtualObject> vobs)
        {
            var chests = new List<IContainer>();
            foreach (var vob in vobs)
                CollectChests(vob, chests);

            // Gothic writes item objects for every chest that isn't empty: then each chest's items are its content,
            // also for an emptied one (its `contains` is still the .zen's initial content, ours is empty).
            if (!chests.Any(i => i.ItemCount > 0))
                return;

            foreach (var chest in chests)
                MoveItemsIntoContents(chest);

            Logger.Log($"[SaveGame] {chests.Count} chest(s): saved item objects moved into their contents.",
                LogCat.Loading);
        }

        /// <summary>
        /// Gothic's layout for every VOB of a world about to be written: world items, chests. Returns the step which
        /// brings the runtime layout back (GothicSaveLayoutScope).
        /// </summary>
        public Action ToGothicLayout(IEnumerable<IVirtualObject> rootVobs)
        {
            var items = new List<(IItem Item, int Amount, int Flags, float FarClipScale)>();
            var chests = new List<(IContainer Chest, string Contents, int ItemCount)>();

            foreach (var vob in rootVobs)
                ToGothicLayout(vob, items, chests);

            return () =>
            {
                foreach (var (item, amount, flags, farClipScale) in items)
                {
                    item.Amount = amount;
                    item.Flags = flags;
                    item.FarClipScale = farClipScale;
                }

                foreach (var (chest, contents, itemCount) in chests)
                {
                    for (var i = chest.ItemCount - 1; i >= itemCount; i--)
                        chest.RemoveItem(i);
                    chest.Contents = contents;
                }
            };
        }

        /// <summary>
        /// An item VOB like Gothic writes it into an inventory or chest: upper case instance name, amount 1+, the
        /// item's script flags (plus extraFlags, e.g. ITEM_ACTIVE for an equipped one).
        /// </summary>
        public Item CreateItemObject(string itemName, int amount, int extraFlags = 0)
        {
            var itemData = _vmCacheService.TryGetItemData(itemName);
            if (itemData == null)
                Logger.LogWarning($"[SaveGame] Item {itemName} doesn't exist in scripts. Saved without its flags.",
                    LogCat.Loading);

            itemName = itemName.ToUpperInvariant();
            return new Item
            {
                Name = itemName,
                Instance = itemName,
                Amount = Math.Max(1, amount),
                Flags = (itemData?.GetScriptFlags() ?? 0) | extraFlags,
                PhysicsEnabled = false,
                FarClipScale = _contextGameVersionService.ItemFarClipScale
            };
        }

        private void ToGothicLayout(IVirtualObject vob, List<(IItem, int, int, float)> items,
            List<(IContainer, string, int)> chests)
        {
            if (vob == null)
                return;

            if (vob is IItem item)
                WorldItemToGothicLayout(item, items);
            else if (vob is IContainer chest)
                ChestToGothicLayout(chest, chests);

            // Children are new wrappers of the same native VOBs.
            foreach (var child in vob.Children)
                ToGothicLayout(child, items, chests);
        }

        private void WorldItemToGothicLayout(IItem item, List<(IItem, int, int, float)> items)
        {
            items.Add((item, item.Amount, item.Flags, item.FarClipScale));

            item.Amount = Math.Max(1, item.Amount);
            item.FarClipScale = _contextGameVersionService.ItemFarClipScale;
            var itemData = _vmCacheService.TryGetItemData(item.GetSymbolName());
            if (itemData == null)
                return;

            item.Flags = itemData.GetScriptFlags();
            UpdateBoundingBox(item, itemData.Visual);
        }

        /// <summary>
        /// The box around the item where it lies now (its position was synced from physics right before). No undo step:
        /// nothing reads an item's box at runtime.
        /// </summary>
        private void UpdateBoundingBox(IItem item, string visualName)
        {
            // Items without a mesh (e.g. ITMICELLO) have no bounds.
            if (string.IsNullOrEmpty(visualName) ||
                !_staticCacheService.LoadedVobsBounds.TryGetValue(visualName, out var meshBounds))
                return;

            var bounds = meshBounds.ToWorldBounds(item.Position.ToUnityVector(), item.Rotation.ToUnityQuaternion());
            item.BoundingBox = new AxisAlignedBoundingBox
            {
                Min = bounds.min.ToZkVector(),
                Max = bounds.max.ToZkVector()
            };
        }

        private void ChestToGothicLayout(IContainer chest, List<(IContainer, string, int)> chests)
        {
            var contents = chest.UnpackContainerContents();
            chests.Add((chest, chest.Contents, chest.ItemCount));

            foreach (var content in contents)
                chest.AddItem(CreateItemObject(content.Name, content.Amount));
            chest.Contents = string.Empty;
        }

        private static void CollectChests(IVirtualObject vob, List<IContainer> chests)
        {
            if (vob == null)
                return;

            if (vob is IContainer container)
                chests.Add(container);

            // A chest can be the child of another VOB. Children are new wrappers of the same native VOBs.
            foreach (var child in vob.Children)
                CollectChests(child, chests);
        }

        private static void MoveItemsIntoContents(IContainer container)
        {
            var contents = new List<ContentItem>();
            foreach (var item in container.Items)
                AddItem(contents, item.GetSymbolName(), item.Amount);

            for (var i = container.ItemCount - 1; i >= 0; i--)
                container.RemoveItem(i);

            container.PackContainerContents(contents);
        }

        private static void AddItem(List<ContentItem> contents, string itemName, int amount)
        {
            if (string.IsNullOrWhiteSpace(itemName))
                return;

            amount = Math.Max(1, amount);
            var existing = contents.FirstOrDefault(i => i.Name.EqualsIgnoreCase(itemName));
            if (existing != null)
                existing.Amount += amount;
            else
                contents.Add(new ContentItem(itemName, amount));
        }
    }
}
