using System.Collections.Generic;
using Gothic.Core.Logging;
using Gothic.Core.Models.Config;
using ZenKit;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Config
{
    /// <summary>
    /// Gothic.ini values a mod's plugin writes when one of its menus opens - not in the menu scripts, so we do it.
    /// New Balance (Gothic 2 mod): its new game menu offers "Gothic" and "Nightmare" as menus to open, its plugin
    /// (UNION_ABI.DLL, log lines "Set diff GOTHIC/NIGHTMARE") writes the choice into [AST] bMainDiff/bNewLegPlusNB.
    /// The game scripts read it in Xardas's first dialog (RX_LoadDiffSettings, Menu_ReadInt).
    /// A plain list: the mods we support are few.
    /// </summary>
    public static class ModMenuOptionDomain
    {
        private const string _newBalanceMarker = "MENU_READINT";
        private const string _newBalanceSection = "AST";
        private const string _newBalanceDifficulty = "bMainDiff";
        private const string _newBalanceNightmarePlus = "bNewLegPlusNB";

        // Menu -> (difficulty, nightmare+): 0 Gothic, 1 Nightmare.
        private static readonly Dictionary<string, (int difficulty, int nightmarePlus)> _newBalanceMenus = new()
        {
            { "MENU_OPTIONS_GOTHIC", (0, 0) },
            { "MENU_OPTIONS_NIGHTMARE", (1, 0) },
            { "MENU_OPTIONS_NIGHTMARE_PLUS", (1, 1) }
        };

        public static void OnMenuOpened(string menuName, DaedalusVm gothicVm, GothicIniConfig ini)
        {
            if (!_newBalanceMenus.TryGetValue(menuName, out var values))
                return;
            if (gothicVm?.GetSymbolByName(_newBalanceMarker) == null)
                return;

            // The mod's own Gothic.ini (ConfigService.ModScriptGothic), where Menu_ReadInt reads it; created if missing.
            ini.SetScriptInt(_newBalanceSection, _newBalanceDifficulty, values.difficulty);
            ini.SetScriptInt(_newBalanceSection, _newBalanceNightmarePlus, values.nightmarePlus);
            Logger.Log($"[ModMenuOption] New Balance: {menuName} opened - {_newBalanceDifficulty}=" +
                       $"{values.difficulty}, {_newBalanceNightmarePlus}={values.nightmarePlus}", LogCat.Ui);
        }
    }
}
