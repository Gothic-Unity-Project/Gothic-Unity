using System;
using System.IO;
using System.Text;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Services;
using Gothic.Core.Services.Vm;
using Gothic.Core.Services.World;
using Reflex.Attributes;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.SaveGames
{
    /// <summary>
    /// LOG.SAV: Gothic 1's tab separated list of the hero's stats over the game time (minutes since the start at
    /// day 0, 08:00). Like G1's saves show: a start line, then one line at every full in-game hour while playing
    /// (skipped hours, e.g. sleeping, add none). Saving adds no line, it writes the lines collected so far.
    /// Gothic's saves also hold irregular lines between full hours, their trigger is unknown: we don't write them.
    /// G2 writes no LOG.SAV (IContextGameVersionService.WritesSaveLog).
    /// </summary>
    public class SaveGameLogDomain
    {
        private const string _fileName = "LOG.SAV";

        // Like Gothic: every column ends with a tab, lines end with \n.
        private const string _header = "minutes\tday\thour\tminute\tlevel\texperience\tlearnpoints\tguild\tstrength\t" +
                                       "dexterity\tmax.hitpoints\tmax.mana\t1handed\t2handed\tbow\tcrossbow\tcircle\t" +
                                       "picklock\tpickpocket\tsneak\tacrobatic\t\n";

        // A new game starts at day 0, 08:00.
        private const int _startMinutes = 8 * 60;

        // Script constants of the talent columns (their indices differ between G1 and G2).
        private static readonly string[] _talentColumns =
        {
            "NPC_TALENT_1H", "NPC_TALENT_2H", "NPC_TALENT_BOW", "NPC_TALENT_CROSSBOW", "NPC_TALENT_MAGE",
            "NPC_TALENT_PICKLOCK", "NPC_TALENT_PICKPOCKET", "NPC_TALENT_SNEAK", "NPC_TALENT_ACROBAT"
        };

        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly GameTimeService _gameTimeService;
        [Inject] private readonly VmService _vmService;

        // The whole file of the running game, header included. Empty: nothing to write.
        private readonly StringBuilder _log = new();
        private bool _isStartLinePending;


        /// <summary>
        /// New game: the start line is added once the hero exists (AddStartLineIfPending).
        /// </summary>
        public void StartNewLog()
        {
            _log.Clear();
            _isStartLinePending = true;
        }

        /// <summary>
        /// Loaded save: continues its LOG.SAV. A save without one (e.g. from G2 or an earlier version) starts an
        /// empty log, the next hour adds the header.
        /// </summary>
        public void RestoreLog(string saveFolderPath)
        {
            _log.Clear();
            _isStartLinePending = false;

            var path = Path.Combine(saveFolderPath, _fileName);
            if (!File.Exists(path))
                return;

            try
            {
                _log.Append(File.ReadAllText(path, GetEncoding()));
            }
            catch (Exception e)
            {
                Logger.LogWarning($"[SaveGame] {path} couldn't be read: {e.Message}", LogCat.Loading);
            }
        }

        public void AddStartLineIfPending(NpcContainer hero)
        {
            if (!_isStartLinePending)
                return;

            _isStartLinePending = false;
            AddLine(hero);
        }

        /// <summary>
        /// Adds the current stats of the hero (called at every full in-game hour).
        /// </summary>
        public void AddLine(NpcContainer hero)
        {
            if (_log.Length == 0)
                _log.Append(_header);
            _log.Append(CreateLine(hero));
        }

        /// <summary>
        /// Writes the log into the save folder. The file is only a statistic: a failure is logged and doesn't stop
        /// saving.
        /// </summary>
        public void Write(string saveFolderPath)
        {
            if (_log.Length == 0)
                return;

            var path = Path.Combine(saveFolderPath, _fileName);
            try
            {
                File.WriteAllBytes(path, GetEncoding().GetBytes(_log.ToString()));
            }
            catch (Exception e)
            {
                Logger.LogWarning($"[SaveGame] {path} couldn't be written: {e.Message}", LogCat.Loading);
            }
        }

        private Encoding GetEncoding()
        {
            return _gameStateService.Encoding ?? Encoding.GetEncoding("iso-8859-1");
        }

        private string CreateLine(NpcContainer hero)
        {
            var day = _gameTimeService.GetElapsedDays();
            var time = _gameTimeService.GetCurrentTime();
            var minutes = Math.Max(0, day * 24 * 60 + time.Hours * 60 + time.Minutes - _startMinutes);
            var instance = hero.Instance;

            var line = new StringBuilder();
            Append(line, minutes);
            Append(line, day);
            Append(line, time.Hours);
            Append(line, time.Minutes);
            Append(line, instance.Level);
            Append(line, instance.Exp);
            Append(line, instance.Lp);
            line.Append(_vmService.GetGuildName(instance.Guild)).Append('\t');
            Append(line, instance.GetAttribute(NpcAttribute.Strength));
            Append(line, instance.GetAttribute(NpcAttribute.Dexterity));
            Append(line, instance.GetAttribute(NpcAttribute.HitPointsMax));
            Append(line, instance.GetAttribute(NpcAttribute.ManaMax));
            foreach (var talentName in _talentColumns)
                Append(line, GetTalentSkill(hero, talentName));

            return line.Append('\n').ToString();
        }

        private int GetTalentSkill(NpcContainer hero, string talentName)
        {
            var talent = _gameStateService.GothicVm.GetSymbolByName(talentName)?.GetInt(0) ?? -1;
            if (talent < 0 || hero.Vob == null || talent >= hero.Vob.TalentCount)
                return 0;

            return hero.Vob.GetTalent(talent)?.Skill ?? 0;
        }

        private static void Append(StringBuilder line, int value)
        {
            line.Append(value).Append('\t');
        }
    }
}
