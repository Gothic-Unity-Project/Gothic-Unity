using System;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Context;
using Reflex.Attributes;
using ZenKit.Vobs;

namespace Gothic.Core.Domain.Vobs
{
    /// <summary>
    /// Creates item VOBs like Gothic's engine does.
    /// </summary>
    public class ItemVobDomain
    {
        [Inject] private readonly VmCacheService _vmCacheService;
        [Inject] private readonly ContextSaveLayoutService _saveLayoutService;


        /// <summary>
        /// An item VOB like Gothic writes it into an inventory or chest: upper case instance name, amount 1+, the
        /// item's script flags (plus extraFlags, e.g. ITEM_ACTIVE for an equipped one).
        /// </summary>
        public Item CreateItemObject(string itemName, int amount, int extraFlags = 0)
        {
            var itemData = _vmCacheService.TryGetItemData(itemName);
            if (itemData == null)
                Logger.LogWarning($"[ItemVob] Item {itemName} doesn't exist in scripts. Created without its flags.",
                    LogCat.Loading);

            itemName = itemName.ToUpperInvariant();
            return new Item
            {
                Name = itemName,
                Instance = itemName,
                Amount = Math.Max(1, amount),
                Flags = (itemData?.GetScriptFlags() ?? 0) | extraFlags,
                PhysicsEnabled = false,
                FarClipScale = _saveLayoutService.ItemFarClipScale
            };
        }
    }
}
