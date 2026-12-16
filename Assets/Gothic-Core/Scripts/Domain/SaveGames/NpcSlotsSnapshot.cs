using System.Collections.Generic;
using Gothic.Core.Extensions;
using ZenKit.Vobs;

namespace Gothic.Core.Domain.SaveGames
{
    /// <summary>
    /// The oCNpc slots (ZS_SWORD, ZS_BOW, ...) of an NPC VOB before Gothic's save layout was written into them, to
    /// restore them afterward. Slots are filled for saving only, at runtime the meshes hold the weapons.
    /// </summary>
    public class NpcSlotsSnapshot
    {
        private readonly INpc _vob;
        private readonly int _slotCount;
        private readonly List<(bool IsUsed, IItem Item, bool IsInInventory)> _slots = new();


        public NpcSlotsSnapshot(INpc vob)
        {
            _vob = vob;
            _slotCount = vob.SlotCount;

            // Not INpc.Slots: its getter loops to ItemCount (ZenKitCS, gap A9).
            for (var i = 0; i < _slotCount; i++)
            {
                var slot = vob.GetSlot(i);
                _slots.Add((slot.Used, slot.Item, slot.InInventory));
            }
        }

        /// <summary>
        /// Empties every slot. A slot of a loaded save can still point to an item object which isn't in the
        /// inventory anymore: Gothic would load it once more.
        /// </summary>
        public void ReleaseAll()
        {
            for (var i = 0; i < _slotCount; i++)
                Release(_vob.GetSlot(i));
        }

        /// <summary>
        /// Puts an item object of the inventory into the named slot (inInv: it's part of the item list too). A missing
        /// slot is added.
        /// </summary>
        public void Put(string slotName, IItem item)
        {
            var slot = FindSlot(slotName) ?? _vob.AddSlot();
            slot.Name = slotName;
            slot.Used = true;
            slot.Item = item;
            slot.InInventory = true;
        }

        public void Restore()
        {
            for (var i = _vob.SlotCount - 1; i >= _slotCount; i--)
                _vob.RemoveSlot(i);

            for (var i = 0; i < _slotCount; i++)
            {
                var slot = _vob.GetSlot(i);
                var (isUsed, item, isInInventory) = _slots[i];
                slot.Used = isUsed;
                slot.Item = item;
                slot.InInventory = isInInventory;
            }
        }

        private ISlot FindSlot(string slotName)
        {
            for (var i = 0; i < _vob.SlotCount; i++)
            {
                var slot = _vob.GetSlot(i);
                if (slot.Name.EqualsIgnoreCase(slotName))
                    return slot;
            }

            return null;
        }

        private static void Release(ISlot slot)
        {
            slot.Used = false;
            slot.Item = null;
            slot.InInventory = false;
        }
    }
}
