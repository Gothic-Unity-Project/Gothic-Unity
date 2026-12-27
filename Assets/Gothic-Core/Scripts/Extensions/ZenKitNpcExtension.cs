using System.Collections.Generic;
using ZenKit.Vobs;

namespace Gothic.Core.Extensions
{
    /// <summary>
    /// Workarounds for ZenKit bindings of oCNpc VOBs.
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
    }
}
