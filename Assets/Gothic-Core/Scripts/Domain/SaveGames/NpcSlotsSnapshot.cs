using System.Collections.Generic;
using ZenKit.Vobs;

namespace Gothic.Core.Domain.SaveGames
{
    /// <summary>
    /// The oCNpc slots (ZS_SWORD, ZS_BOW, ...) of an NPC VOB before Gothic's save layout was written into them, to
    /// restore them afterward. At runtime only the held weapon of a goblin or skeleton is in a slot
    /// (NpcContainerExtension.HasFistModeWeapon()), equipped items are put into theirs for saving.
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
    }
}
