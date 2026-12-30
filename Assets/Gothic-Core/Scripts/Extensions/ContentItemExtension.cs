using System;
using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Models.Vob;
using ZenKit.Vobs;

namespace Gothic.Core.Extensions
{
    /// <summary>
    /// The items of chests (oCMobContainer contents) and NPC inventories (oCNpc packed). ZenKit reads and writes
    /// Gothic's text and drops broken entries like Gothic.
    /// </summary>
    public static class ContentItemExtension
    {
        private static readonly char[] _itemNameSeparators = { ';', ',' };
        private static readonly char[] _itemCountSeparators = { ':', '.' };


        /// <summary>
        /// Items a developer wrote as text (DeveloperConfig), e.g. "ITFO_APPLE:5,ITMW_1H_SWORD_01" (an item without
        /// amount counts once).
        /// </summary>
        public static List<ContentItem> UnpackItems(this string contents)
        {
            List<ContentItem> result = new();

            if (string.IsNullOrEmpty(contents))
                return result;

            var items = contents.Split(_itemNameSeparators, StringSplitOptions.RemoveEmptyEntries);

            foreach (var item in items)
            {
                var count = 1;
                var nameCountSplit = item.Split(_itemCountSeparators);

                if (nameCountSplit.Length != 1)
                    count = int.Parse(nameCountSplit[1]);

                result.Add(new ContentItem(nameCountSplit[0], count));
            }

            return result;
        }

        public static List<ContentItem> GetContentItems(this IContainer container)
        {
            return container.PackedItems.Select(ToContentItem).ToList();
        }

        public static void SetContentItems(this IContainer container, IEnumerable<ContentItem> items)
        {
            container.PackedItems = items.Select(ToPackedItem).ToList();
        }

        public static List<ContentItem> GetContentItems(this INpc npc, int category)
        {
            return npc.GetPackedItems(category).Select(ToContentItem).ToList();
        }

        /// <summary>
        /// The whole inventory, one list per category (VmGothicEnums.InvCats).
        /// </summary>
        public static List<List<ContentItem>> GetAllContentItems(this INpc npc)
        {
            return Enumerable.Range(0, Npc.PackedCount).Select(npc.GetContentItems).ToList();
        }

        public static void SetAllContentItems(this INpc npc, List<List<ContentItem>> categories)
        {
            for (var i = 0; i < categories.Count; i++)
            {
                npc.ClearPackedItems(i);
                foreach (var item in categories[i])
                    npc.AddPackedItem(i, ToPackedItem(item));
            }
        }

        private static ContentItem ToContentItem(PackedItem item)
        {
            return new ContentItem(item.Instance, item.Amount);
        }

        private static PackedItem ToPackedItem(ContentItem item)
        {
            return new PackedItem { Instance = item.Name, Amount = item.Amount };
        }
    }
}
