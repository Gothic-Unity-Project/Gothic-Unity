using ZenKit.Daedalus;

namespace Gothic.Core.Models.Npc
{
    /// <summary>
    /// What a melee hit (GlobalEventDispatcher.FightHit) is made with. default: the attacker's own - an NPC's equipped
    /// weapon, a fist.
    /// </summary>
    public readonly struct MeleeStrike
    {
        /// <summary>
        /// The weapon the hero hit with (VR: the one in his hand - it isn't equipped), null for his fists. NPC hits
        /// pass null: their damage comes from their equipped weapon.
        /// </summary>
        public readonly ItemInstance HeroWeapon;

        /// <summary>
        /// Gothic's weak hit whatever the roll (VR: a swing while the weapon recovered from the last attack).
        /// </summary>
        public readonly bool IsForcedWeak;

        public MeleeStrike(ItemInstance heroWeapon, bool isForcedWeak)
        {
            HeroWeapon = heroWeapon;
            IsForcedWeak = isForcedWeak;
        }
    }
}
