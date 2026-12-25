using Gothic.Core.Const;
using Gothic.Core.Models.Container;
using ZenKit;
using ZenKit.Daedalus;

namespace Gothic.Core.Models.Npc
{
    /// <summary>
    /// An NPC's attributes and protection in its instance - what the scripts read and write - at one moment. A LeGo
    /// engine hook writes into the instance itself, not through an external (life steal heals the hero, a buff raises
    /// protection): taken before the hook runs, NpcService.TakeOverScriptWrites sees what it changed.
    /// </summary>
    public sealed class NpcStatsSnapshot
    {
        public readonly NpcContainer Npc;
        public readonly int[] Attributes = new int[DaedalusConst.AttributeCount];
        public readonly int[] Protections = new int[FightConst.DamageTypeCount];

        public NpcStatsSnapshot(NpcContainer npc)
        {
            Npc = npc;
            for (var i = 0; i < Attributes.Length; i++)
                Attributes[i] = npc.Instance.GetAttribute((NpcAttribute)i);
            for (var i = 0; i < Protections.Length; i++)
                Protections[i] = npc.Instance.GetProtection((DamageType)i);
        }
    }
}
