using Gothic.Core.Extensions;
using Gothic.Core.Models.Container;
using Gothic.Core.Services.Context;
using ZenKit.Daedalus;

namespace Gothic.G2.Services.Fight
{
    /// <summary>
    /// G2 (OpenGothic DamageCalculator::rangeDamageValue): dexterity + weapon damage; the hit chance is the NPC's
    /// hit chance in the bow/crossbow talent.
    /// </summary>
    public class G2RangedCombatService : IContextRangedCombatService
    {
        public float HitChanceReferenceRange => 15f;

        public int GetRangedDamage(NpcContainer shooter, ItemInstance weapon)
        {
            return weapon.DamageTotal + shooter.Vob.GetAttribute((int)NpcAttribute.Dexterity);
        }

        public float GetHitChance(NpcContainer shooter, ItemInstance weapon)
        {
            var talent = weapon.IsCrossbow() ? NpcTalent.Crossbow : NpcTalent.Bow;
            return shooter.Instance.GetHitChance(talent) / 100f;
        }
    }
}
