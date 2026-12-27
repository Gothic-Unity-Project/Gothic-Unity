using System.Collections.Generic;
using ZenKit.Vobs;

namespace Gothic.Core.Extensions
{
    /// <summary>
    /// Workarounds and helpers for ZenKit bindings of oCNpc VOBs.
    /// </summary>
    public static class ZenKitNpcExtension
    {
        /// <summary>
        /// We look talents up by list position (GetTalent(type)), so the list holds one talent per type at index ==
        /// type. Replaces all talents; a null entry becomes an empty talent of that type.
        /// </summary>
        public static void SetTalentsByType(this INpc npc, IReadOnlyList<ITalent> talentsByType)
        {
            npc.ClearTalents();
            for (var i = 0; i < talentsByType.Count; i++)
                npc.AddTalent(talentsByType[i] ?? new Talent { Type = i });
        }

        /// <summary>
        /// The oCNpc slot (ZS_RIGHTHAND, ZS_SWORD, ...) of that name, null if there is none.
        /// </summary>
        public static ISlot FindSlot(this INpc npc, string slotName)
        {
            // Not INpc.Slots: its getter loops to ItemCount (ZenKitCS, gap A9).
            for (var i = 0; i < npc.SlotCount; i++)
            {
                var slot = npc.GetSlot(i);
                if (slot.Name.EqualsIgnoreCase(slotName))
                    return slot;
            }

            return null;
        }

        /// <summary>
        /// Puts an item object of the inventory into the named slot (inInv), instead of the one in there. A missing
        /// slot is added.
        /// </summary>
        public static void PutIntoSlot(this INpc npc, string slotName, IItem item)
        {
            var slot = npc.FindSlot(slotName) ?? npc.AddSlot();
            slot.Name = slotName;
            slot.Used = true;
            slot.Item = item;
            slot.InInventory = true;
        }

        public static void Release(this ISlot slot)
        {
            slot.Used = false;
            slot.Item = null;
            slot.InInventory = false;
        }
    }
}
