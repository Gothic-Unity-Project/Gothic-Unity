using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.UI;
using Gothic.Core.Services.Config;
using Reflex.Attributes;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Vm
{
    /// <summary>
    /// Proof of concept for New Balance (Gothic 2 mod): the script functions its Union plugin adds (UNION_ABI.DLL), as far
    /// as we have them. Registered only when the running scripts declare them - no other game or mod does. So far its
    /// messages on the screen: experience, log entries, bonuses, refusals, place names, and its Gothic.ini access
    /// (Menu_ReadInt/WriteInt, e.g. the difficulty [AST] bMainDiff) in the mod folder's Gothic.ini
    /// (ConfigService.ModScriptGothic). Created by VmExternalDomain (new().Inject()).
    /// The plugin's colors, icons and times aren't taken over.
    /// </summary>
    public class VmNewBalanceExternalDomain
    {
        private const string _font = "FONT_OLD_10_WHITE.TGA";
        private const string _placeFont = "FONT_OLD_20_WHITE.TGA";
        private const int _seconds = 3;
        private const int _placeSeconds = 5;

        // Rows in percent of the screen - several come at once (quest done: experience, log entry, bonus).
        private const int _questRow = 14;
        private const int _experienceRow = 20;
        private const int _bonusRow = 26;
        private const int _messageRow = 34;

        // AI_NoticePrint counts in Gothic's virtual pixels.
        private const float _virtualScreenSize = 8192f;

        [Inject] private readonly ConfigService _configService;

        private readonly VmUiExternalDomain _ui;

        public VmNewBalanceExternalDomain(VmUiExternalDomain ui)
        {
            _ui = ui;
        }

        public void Register(VmExternalGuard vm)
        {
            RegisterMessage(vm, "AI_Print", _messageRow);
            RegisterMessage(vm, "AI_PrintRed", _messageRow);
            RegisterMessage(vm, "AI_PrintMiddle", _messageRow);
            RegisterMessage(vm, "AI_PrintBottomRed", _messageRow);
            RegisterMessage(vm, "AI_PrintBonus", _bonusRow);
            RegisterMessage(vm, "AI_PrintBonusItem", _bonusRow);
            RegisterMessage(vm, "AI_PrintBonusLong", _bonusRow);
            RegisterMessage(vm, "AI_PrintExp", _experienceRow);

            RegisterQuestMessage(vm, "AI_PrintQuest");
            RegisterQuestMessage(vm, "AI_PrintQuestComplete");
            RegisterQuestMessage(vm, "AI_PrintQuestFail");

            if (vm.GetSymbolByName("AI_PrintClr") != null)
                vm.RegisterExternal<string, int, int, int>("AI_PrintClr",
                    (message, red, green, blue) => Show(message, _messageRow));
            if (vm.GetSymbolByName("AI_PrintItemInfo") != null)
                vm.RegisterExternal<string, string, int, int>("AI_PrintItemInfo",
                    (item, message, seconds, kind) => Show(message, _messageRow));
            if (vm.GetSymbolByName("AI_NoticePrint") != null)
                vm.RegisterExternal<int, int, string>("AI_NoticePrint", AI_NoticePrint);

            if (vm.GetSymbolByName("Menu_ReadInt") != null)
                vm.RegisterExternal<int, string, string>("Menu_ReadInt", Menu_ReadInt);
            if (vm.GetSymbolByName("Menu_WriteInt") != null)
                vm.RegisterExternal<string, string, int>("Menu_WriteInt", Menu_WriteInt);
        }

        /// <summary>
        /// A value of the mod's Gothic.ini (e.g. [AST] bMainDiff, the difficulty), 0 if missing. Our ini has no
        /// sections when read, like MEM_GetGothOpt: two keys of one name in two sections are one.
        /// </summary>
        private int Menu_ReadInt(string section, string key)
        {
            var ini = _configService.ModScriptGothic;
            var text = ini.GetString(key, null);
            if (int.TryParse(text, out var value))
                return value;

            if (text == null)
                Logger.LogWarningOnce($"NewBalance.Menu_ReadInt.{key}", $"[NewBalance] Menu_ReadInt([{section}] " +
                                      $"{key}): not in {ini.IniFilePath} - 0", LogCat.Ui);
            else
                Logger.LogWarning($"[NewBalance] Menu_ReadInt([{section}] {key}): >{text}< is no number - 0",
                    LogCat.Ui);
            return 0;
        }

        /// <summary>
        /// Into the same Gothic.ini Menu_ReadInt reads, a missing section or key is created.
        /// </summary>
        private void Menu_WriteInt(string section, string key, int value)
        {
            Logger.Log($"[NewBalance] Menu_WriteInt([{section}] {key}) = {value}", LogCat.Ui);
            _configService.ModScriptGothic.SetScriptInt(section, key, value);
        }

        private void RegisterMessage(VmExternalGuard vm, string name, int row)
        {
            if (vm.GetSymbolByName(name) != null)
                vm.RegisterExternal<string>(name, message => Show(message, row));
        }

        private void RegisterQuestMessage(VmExternalGuard vm, string name)
        {
            if (vm.GetSymbolByName(name) != null)
                vm.RegisterExternal<string, string>(name, (message, topic) => Show($"{message} {topic}", _questRow));
        }

        /// <summary>
        /// The name of a place the hero enters, e.g. at the end of the intro.
        /// </summary>
        private void AI_NoticePrint(int x, int y, string place)
        {
            _ui.PrintScreen(place, (int)(x / _virtualScreenSize * 100f), (int)(y / _virtualScreenSize * 100f), _placeFont,
                _placeSeconds);
        }

        private void Show(string message, int row)
        {
            _ui.PrintScreen(message, PrintScreenMessage.Centered, row, _font, _seconds);
        }
    }
}
