using Gothic.Core.Models.Container;
using ZenKit.Daedalus;

namespace Gothic.Core.Models.Npc
{
    /// <summary>
    /// One hit as Gothic's engine describes it to oCNpc::OnDamage (oSDamageDescriptor): who hits whom, with what, the
    /// damage of each damage type before the victim's protection. Mods hook OnDamage (LeGo's HookEngineF) and change it
    /// there - more damage of a type, "don't kill" - before the damage is taken (MeleeDamageDomain).
    /// </summary>
    public sealed class DamageDescriptor
    {
        /// <summary>DAM_INDEX_BARRIER .. DAM_INDEX_FALL.</summary>
        public const int TypeCount = 8;

        public readonly NpcContainer Attacker;
        public readonly NpcContainer Victim;
        public readonly DamageWeaponMode WeaponMode;

        /// <summary>
        /// The damage types (DAM_* bits, enuModeDamage) that count. A type's damage outside of them is ignored.
        /// </summary>
        public int DamageTypes;

        /// <summary>
        /// The damage of each type (DAM_INDEX_*, aryDamage), before the victim's protection.
        /// </summary>
        public readonly int[] Damage = new int[TypeCount];

        /// <summary>The melee weapon of the hit, null for fists, spells and projectiles.</summary>
        public ItemInstance Weapon;

        /// <summary>The spell of a magic hit (SPL_*), 0 for all other hits.</summary>
        public int SpellId;

        /// <summary>SPELL_GOOD/NEUTRAL/BAD of the spell.</summary>
        public int SpellCategory;

        public int SpellLevel;

        /// <summary>
        /// A hook decided the hit doesn't kill (bDamageDontKill): the victim is knocked out instead.
        /// </summary>
        public bool IsDamageDontKill;

        public DamageDescriptor(NpcContainer attacker, NpcContainer victim, DamageWeaponMode weaponMode)
        {
            Attacker = attacker;
            Victim = victim;
            WeaponMode = weaponMode;
        }
    }
}
