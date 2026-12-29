using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Npc
{
    /// <summary>
    /// Transformation scrolls (Spell_Logic_Trf_*): like the engine (OpenGothic Npc::TransformBack), scripts see the
    /// transformed hero as the monster - its guild is the monster's (wolves are friendly, hunters attack). Swaps
    /// Instance.Guild and restores it. The true guild stays the hero's own. NPCs keep their attitude numbers, which
    /// don't count meanwhile (Props.IsTransformed, NpcAttitudeDomain). The body (puppet, camera) is the platform's.
    /// Not saved: FIXME a save while transformed stores the monster's guild.
    /// Owned by NpcService.
    /// </summary>
    public class HeroTransformDomain
    {
        private int _originalGuild;


        public void Transform(NpcContainer hero, NpcContainer monster)
        {
            if (hero == null || monster?.Instance == null)
            {
                Logger.LogWarning("[HeroTransform] No hero or monster - the guild stays.", LogCat.Npc);
                return;
            }

            // Transformed again: the originals are still the hero's own guild.
            if (!hero.Props.IsTransformed)
                _originalGuild = hero.Instance.Guild;

            var guild = monster.Instance.Guild;
            hero.Instance.Guild = guild;
            hero.Props.IsTransformed = true;
            Logger.Log($"[HeroTransform] Hero's guild {_originalGuild} -> {guild}.", LogCat.Npc);
        }

        /// <param name="hero">Null (no hero, e.g. while a save loads): the transformed state ended with him.</param>
        public void TransformBack(NpcContainer hero)
        {
            if (hero?.Props.IsTransformed != true)
                return;

            hero.Props.IsTransformed = false;
            hero.Instance.Guild = _originalGuild;
            Logger.Log($"[HeroTransform] Hero's guild back to {_originalGuild}.", LogCat.Npc);
        }
    }
}
