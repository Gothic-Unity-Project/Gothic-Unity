using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Vob;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.SaveGames
{
    /// <summary>
    /// VOBs of a world read from a save between Gothic's save layout and our runtime layout.
    ///
    /// Chests: Gothic saves their content as item objects (oCMobContainer item list, amount per object) and leaves
    /// `contains` empty. At runtime, the content is the `contains` string
    /// (ContentItemExtension.UnpackContainerContents) and the item list is empty.
    ///
    /// World items need nothing: Gothic writes amount 1+, a .zen 0 - every reader treats amount 0 as 1.
    /// </summary>
    public class SaveGameVobDomain
    {
        /// <summary>
        /// Once per world read from a save, before its VOBs are created. A world in runtime layout stays as it is.
        /// </summary>
        public void ToRuntimeLayout(IEnumerable<IVirtualObject> vobs)
        {
            var chestCount = 0;
            foreach (var vob in vobs)
                chestCount += MoveChestItemsIntoContents(vob);

            if (chestCount > 0)
                Logger.Log($"[SaveGame] {chestCount} chest(s): saved item objects moved into their contents.",
                    LogCat.Loading);
        }

        private static int MoveChestItemsIntoContents(IVirtualObject vob)
        {
            if (vob == null)
                return 0;

            var count = 0;
            if (vob is IContainer { ItemCount: > 0 } container)
            {
                var contents = container.UnpackContainerContents();
                foreach (var item in container.Items)
                    AddItem(contents, item.GetSymbolName(), item.Amount);

                for (var i = container.ItemCount - 1; i >= 0; i--)
                    container.RemoveItem(i);

                container.PackContainerContents(contents);
                count++;
            }

            // A chest can be the child of another VOB. Children are new wrappers of the same native VOBs.
            foreach (var child in vob.Children)
                count += MoveChestItemsIntoContents(child);

            return count;
        }

        private static void AddItem(List<ContentItem> contents, string itemName, int amount)
        {
            if (string.IsNullOrWhiteSpace(itemName))
                return;

            amount = System.Math.Max(1, amount);
            var existing = contents.FirstOrDefault(i => i.Name.EqualsIgnoreCase(itemName));
            if (existing != null)
                existing.Amount += amount;
            else
                contents.Add(new ContentItem(itemName, amount));
        }
    }
}
