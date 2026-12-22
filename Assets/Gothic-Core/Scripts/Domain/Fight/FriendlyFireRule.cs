using Gothic.Core.Const;

namespace Gothic.Core.Domain.Fight
{
    /// <summary>
    /// The rules of friendly fire (Docs/adr/2026-12-22-vr-friendly-fire-companions-only.md), stateless: which hit of
    /// the hero is spared and when hitting a companion is deliberate. FriendlyFireDomain gathers the facts.
    /// </summary>
    public static class FriendlyFireRule
    {
        public const string Companion = "companion";
        public const string Summon = "summon";

        /// <summary>
        /// No spared hit yet (IsDeliberate: false).
        /// </summary>
        public static readonly (float Older, float Newer) NoHits = (float.MinValue, float.MinValue);

        /// <summary>
        /// Why the hero's melee hit is spared (Companion, Summon), null if it is a full hit. Only the hero's party in
        /// a fight: his companion (escort either way, party member) or his summon - not one fighting him. Everybody
        /// else - friendly NPCs, guards, monsters - and everybody outside a fight takes the full hit.
        /// </summary>
        public static string GetSparedKind(bool isOnHeroSide, bool isSummon, bool isFightingHero,
            bool isFightGoingOn)
        {
            if (!isOnHeroSide || isFightingHero || !isFightGoingOn)
                return null;
            return isSummon ? Summon : Companion;
        }

        /// <summary>
        /// The hero's last two spared hits on an NPC were within FriendlyFireDeliberateSeconds: this one is the third,
        /// deliberate - a full hit.
        /// </summary>
        public static bool IsDeliberate((float Older, float Newer) hitTimes, float now)
        {
            return now - hitTimes.Older <= FightConst.FriendlyFireDeliberateSeconds;
        }

        /// <summary>
        /// The last two spared hits after one at now.
        /// </summary>
        public static (float Older, float Newer) AddHit((float Older, float Newer) hitTimes, float now)
        {
            return (hitTimes.Newer, now);
        }
    }
}
