using Gothic.Core.Models.Container;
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
        /// The weapon the hero holds and hit with (VR: it isn't equipped), null for his fists. NPC hits pass null:
        /// their damage comes from their equipped weapon.
        /// </summary>
        public readonly VobContainer HeldWeapon;

        /// <summary>
        /// Gothic's weak hit whatever the roll (VR: a swing while the weapon recovered from the last attack).
        /// </summary>
        public readonly bool IsForcedWeak;

        /// <summary>
        /// The VR hero's fist that punched (int of Gothic.VR.Interaction.Models.VrHandSide), null for weapons and
        /// NPCs - haptics find the hand by it.
        /// </summary>
        public readonly int? FistHand;

        /// <summary>
        /// HeldWeapon's item, null without one.
        /// </summary>
        public ItemInstance HeroWeapon => HeldWeapon?.GetItemInstance();

        public MeleeStrike(VobContainer heldWeapon, bool isForcedWeak, int? fistHand = null)
        {
            HeldWeapon = heldWeapon;
            IsForcedWeak = isForcedWeak;
            FistHand = fistHand;
        }
    }
}
