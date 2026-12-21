using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Inventory;
using Gothic.Core.Services.Inventory;
using Gothic.Core.Services.Vm;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Interaction.Ports;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Services
{
    /// <summary>
    /// Taking everything out of a loot at once - the loot backpack's "Take all" button and the quick loot (trigger
    /// held while the grip grabs a body, a chest lid or a lidless container). Both move the items like taking them
    /// one by one (InventoryTransferService.TakeAll: NPC/container owner -> hero, Daedalus inventory), play the
    /// inventory sound and print Gothic's own "12 Items received!".
    /// </summary>
    public class VrLootService
    {
        [Inject] private readonly IVrInput _vrInput;
        [Inject] private readonly InventoryTransferService _inventoryTransferService;
        [Inject] private readonly AudioService _audioService;
        [Inject] private readonly VmService _vmService;

        /// <summary>
        /// Quick loot chord: the grabbing hand's trigger is already held when its grip grabs.
        /// </summary>
        public bool IsQuickLootGrab(VrGrabArgs args)
        {
            return args.IsHandOrDistance && _vrInput.GetButton(args.HandSide, VrButton.Trigger).IsActive;
        }

        /// <summary>
        /// Everything the owner gives away (IInventoryOwner.CanTake) goes into the hero's inventory. Returns the number
        /// of items taken.
        /// </summary>
        public int TakeAll(IInventoryOwner from, Vector3 soundPosition, string sourceName)
        {
            var itemCount = _inventoryTransferService.TakeAll(from);

            var clip = _audioService.CreateAudioClip(_audioService.InvOpen.File);
            if (clip != null)
                _audioService.PlaySfxAtPoint(clip, soundPosition);
            if (itemCount > 0 && !_vmService.PrintItemsTaken(itemCount))
                Logger.LogWarning("[VrLoot] No items taken text in the scripts - take all without message.",
                    LogCat.VR);

            Logger.Log($"[VrLoot] Took all from '{sourceName}': {itemCount} item(s)", LogCat.VR);
            return itemCount;
        }
    }
}
