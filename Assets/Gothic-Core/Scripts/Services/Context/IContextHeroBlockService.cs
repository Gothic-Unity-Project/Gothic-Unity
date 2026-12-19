using Gothic.Core.Models.Container;

namespace Gothic.Core.Services.Context
{
    /// <summary>
    /// The hero's parry. The platform knows whether he holds a block and which hits it covers (VR: both hands on a
    /// melee weapon, both triggers held, the attacker where he looks). Core (HeroBlockDomain) asks and keeps the Gothic
    /// rules: which attackers can be blocked, the weapon clash, HeroBlockedHit.
    /// </summary>
    public interface IContextHeroBlockService
    {
        /// <summary>
        /// The hero holds a block right now - his own melee hits don't count meanwhile.
        /// </summary>
        bool IsBlocking(NpcContainer hero);

        /// <summary>
        /// Material (C_ITEM.material) of the weapon the blocking hero holds, -1 without one. It isn't equipped.
        /// </summary>
        int GetBlockWeaponMaterial(NpcContainer hero);

        /// <summary>
        /// An NPC's melee hit reached the hero: true if his block takes it, false if it lands.
        /// </summary>
        bool TryBlock(NpcContainer attacker, NpcContainer hero);
    }
}
