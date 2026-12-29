using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services;
using Gothic.Core.Services.Caches;
using Reflex.Attributes;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Npc
{
    /// <summary>
    /// Attitudes like Gothic: every NPC has two numbers towards the hero (permanent and temporary), written from the
    /// guild table when it's created and by RefreshAttitudes(). Between two NPCs only the guild table counts.
    /// Owned by NpcHelperService.
    /// </summary>
    public class NpcAttitudeDomain
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly MultiTypeCacheService _multiTypeCacheService;


        /// <summary>
        /// Npc_GetAttitude: the temporary attitude if the hero is one of them.
        /// </summary>
        public VmGothicEnums.Attitude GetPersonAttitude(NpcContainer self, NpcContainer other)
        {
            // A summon and its master are always friendly to each other — in BOTH directions and above
            // every other rule: the summon's ZS_MM_Summoned sets Npc_SetAttitude(HOSTILE) (it fights
            // everyone on its master's behalf), and the guild attitude table only covers human guilds,
            // so monster-vs-monster falls back to hostile — a SkeletonMage (GIL_DEMON) would otherwise
            // pick its own fresh GIL_SKELETON summons (spawned 2-5m away, closer than any real enemy)
            // as targets, and the summons would then fight back. Vanilla gets this peace from
            // engine-internal target filtering we don't replicate; SummonedBy is our equivalent, and every
            // targeting path (GetNextTarget, UpdateEnemyNpc) already respects Friendly.
            if (self.SummonedBy != null && other.Instance != null && self.SummonedBy.Index == other.Instance.Index)
                return VmGothicEnums.Attitude.Friendly;
            if (other.SummonedBy != null && self.Instance != null && other.SummonedBy.Index == self.Instance.Index)
                return VmGothicEnums.Attitude.Friendly;

            return GetAttitude(self, other, true);
        }

        /// <summary>
        /// Npc_GetPermAttitude: the permanent attitude only, never the temporary one (ZS_Attack_End's hostile check).
        /// </summary>
        public VmGothicEnums.Attitude GetPermanentAttitude(NpcContainer self, NpcContainer other)
        {
            return GetAttitude(self, other, false);
        }

        /// <summary>
        /// Like the engine (OpenGothic personAttitude), an NPC's own attitude (Npc_SetAttitude/Npc_SetTempAttitude) is
        /// its attitude towards the hero - between two NPCs only the guild table counts. Baal Parvez (friendly to the
        /// hero as a guide) was friendly to every lurker and scavenger too and never attacked them.
        /// </summary>
        private VmGothicEnums.Attitude GetAttitude(NpcContainer self, NpcContainer other, bool isTemporary)
        {
            var isSelfHero = IsHero(self);
            if (!isSelfHero && !IsHero(other))
                return GetGuildAttitude(self, other);

            // Everybody judges a transformed hero by the monster he is.
            var hero = isSelfHero ? self : other;
            if (hero.Props?.IsTransformed == true)
                return GetGuildAttitude(self, other);

            var vob = (isSelfHero ? other : self).Vob;
            var attitude = (VmGothicEnums.Attitude)(isTemporary ? vob.AttitudeTemp : vob.Attitude);
            // Asked by the NPC's own constructor, before InitAttitude().
            return attitude != VmGothicEnums.Attitude.Null ? attitude : GetGuildAttitude(self, other);
        }

        private VmGothicEnums.Attitude GetGuildAttitude(NpcContainer self, NpcContainer other)
        {
            return (VmGothicEnums.Attitude)_gameStateService.GetGuildAttitude(self.Instance.Guild,
                other.Instance.Guild);
        }

        private static bool IsHero(NpcContainer npc)
        {
            return npc.PrefabProps != null && npc.PrefabProps.IsHero();
        }

        /// <summary>
        /// A new NPC, after its instance constructor: its attitude towards the hero from the guild table. One the
        /// constructor set itself stays (G2's summoned monsters are friendly). Neutral for the hero himself and
        /// while there is no hero.
        /// </summary>
        public void InitAttitude(NpcContainer npc)
        {
            var vob = npc.Vob;
            if (vob.Attitude == (int)VmGothicEnums.Attitude.Null)
            {
                var hero = _gameStateService.GothicVm.GetHeroContainer();
                vob.Attitude = vob.Player || hero?.Vob == null
                    ? (int)VmGothicEnums.Attitude.Neutral
                    : _gameStateService.GetGuildAttitude(vob.GuildTrue, hero.Vob.GuildTrue);
            }

            if (vob.AttitudeTemp == (int)VmGothicEnums.Attitude.Null)
                vob.AttitudeTemp = vob.Attitude;
        }

        /// <summary>
        /// Like Gothic: every NPC of the current world gets its attitude towards the hero from the guild table again,
        /// by the true guilds. No exception for angry NPCs, their anger is gone. Runs when the hero's true guild was
        /// set, the scripts exchanged the table (G1's INIT_* on every load, G2's never) and in a world entered the
        /// first time - not by itself after loading a save.
        /// </summary>
        public void RefreshAttitudes(string reason)
        {
            // Booting exchanges the table too (G2, BootstrapDomain): no hero and no NPCs yet.
            var hero = _gameStateService.GothicVm.GetHeroContainer();
            if (hero?.Vob == null)
                return;

            var heroGuild = hero.Vob.GuildTrue;
            var count = 0;
            foreach (var npc in _multiTypeCacheService.NpcCache)
            {
                if (npc == hero || npc.Vob == null)
                    continue;

                var attitude = _gameStateService.GetGuildAttitude(npc.Vob.GuildTrue, heroGuild);
                npc.Vob.Attitude = attitude;
                npc.Vob.AttitudeTemp = attitude;
                count++;
            }

            Logger.Log($"[Attitude] {count} NPCs follow the guild table towards the hero (true guild {heroGuild}): " +
                       $"{reason}.", LogCat.Npc);
        }

        /// <summary>
        /// Npc_SetTrueGuild. Scripts set hero.guild before or after it, so only the true guild counts here.
        /// </summary>
        public void SetTrueGuild(NpcContainer npc, int guild)
        {
            npc.Vob.GuildTrue = guild;

            if (npc.Instance.IsHero(_gameStateService.GothicVm))
                RefreshAttitudes("the hero's true guild was set");
        }

        /// <summary>
        /// Wld_ExchangeGuildAttitudes: the scripts' matrix holds the human guilds only (e.g. 16x16 of all 42x42). A row
        /// is the guild itself, a column the other guild.
        /// </summary>
        public void ExchangeGuildAttitudes(string tableName)
        {
            var table = _gameStateService.GothicVm.GetSymbolByName(tableName);
            if (table == null)
            {
                Logger.LogWarning($"[Attitude] The scripts have no guild table {tableName} - skipped.", LogCat.Npc);
                return;
            }

            var humanGuildCount = _gameStateService.GuildHumanCount;
            for (var row = 0; row < humanGuildCount; ++row)
            {
                for (var column = 0; column < humanGuildCount; ++column)
                    _gameStateService.SetGuildAttitude(row, column,
                        table.GetInt((ushort)(row * humanGuildCount + column)));
            }

            RefreshAttitudes($"guild table {tableName}");
        }
    }
}
