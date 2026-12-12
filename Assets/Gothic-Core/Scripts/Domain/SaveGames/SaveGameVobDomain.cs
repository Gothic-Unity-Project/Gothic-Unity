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
    /// Chests: Gothic saves their content as item objects (oCMobContainer item list, amount per object). `contains`
    /// keeps the .zen's initial content, which Gothic ignores when it loads a save. At runtime, the content is the
    /// `contains` string (ContentItemExtension.UnpackContainerContents) and the item list is empty.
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
            var chests = new List<IContainer>();
            foreach (var vob in vobs)
                CollectChests(vob, chests);

            // We never write chest items. Gothic writes them for every chest that isn't empty: then each chest's
            // items are its content, also for an emptied one (its `contains` is still the .zen's initial content).
            if (!chests.Any(i => i.ItemCount > 0))
                return;

            foreach (var chest in chests)
                MoveItemsIntoContents(chest);

            Logger.Log($"[SaveGame] {chests.Count} chest(s): saved item objects moved into their contents.",
                LogCat.Loading);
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

            amount = System.Math.Max(1, amount);
            var existing = contents.FirstOrDefault(i => i.Name.EqualsIgnoreCase(itemName));
            if (existing != null)
                existing.Amount += amount;
            else
                contents.Add(new ContentItem(itemName, amount));
        }
    }
}
