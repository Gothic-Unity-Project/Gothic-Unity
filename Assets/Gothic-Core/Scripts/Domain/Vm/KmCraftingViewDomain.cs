using System;
using System.Globalization;
using Gothic.Core.Logging;
using Gothic.Core.Models.Dialog;
using Gothic.Core.Services;
using Gothic.Core.Services.UI;
using Reflex.Attributes;
using ZenKit;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Vm
{
    /// <summary>
    /// The Chronicles Of Myrtana 2.0 (a Gothic 2 mod) show a panel next to the dialog box while the hero crafts or
    /// buys: the highlighted recipe's item, its ingredients (have/need) or its properties. The scripts draw it
    /// (CRAFTINGVIEW_SHOW, with LeGo views and texts - VmLeGoScreenDomain); what starts it are engine hooks we don't
    /// run: oCInformationManager::Update calls CRAFTINGVIEW_UPDATE every frame, which reads the highlighted line from
    /// the engine's dialog box. This is CRAFTINGVIEW_UPDATE in C#, run when the highlighted line changes
    /// (DialogOptionHighlighted). The strafe keys switch the tab (CRAFTINGVIEW_TABSWITCHER): here the stick or a
    /// click on the panel's arrows (ScriptScreenNavigated, ScriptScreenElementClicked).
    /// Only for scripts that have the panel (CRAFTINGVIEW_SHOW and CRAFTINGVIEW_UPDATE). One per Gothic VM, owned
    /// by VmExternalService.
    /// </summary>
    public class KmCraftingViewDomain
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly ScriptScreenService _screenService;

        private const string _showFunction = "CRAFTINGVIEW_SHOW";
        private const string _hideFunction = "CRAFTINGVIEW_HIDE";
        private const string _updateFunction = "CRAFTINGVIEW_UPDATE";
        private const string _setupFunction = "CRAFTINGVIEW_SETUPRECIPESARRAY";
        private const string _maxFunction = "PC_CRAFTRECIPEITEM_MAX";
        private const int _modeNoTabs = 2;
        // CV_INGREDIENTSTAB / CV_PROPERTIESTAB (the left and the right tab).
        private const int _ingredientsTab = 0;
        private const int _propertiesTab = 1;

        // Taken from The Chronicles Of Myrtana 2.0's GOTHIC.DAT (CRAFTINGVIEW_UPDATE, 2026-12). A newer version that
        // moves a range or renames a variable: Init warns about missing symbols.
        // CRAFTINGVIEW_UPDATE's ranges of C_Info.nr: recipe array, its first nr, CRAFTINGVIEW_SHOW's mode.
        private static readonly (int From, int To, string Recipes, int Mode)[] _recipeRanges =
        {
            (10000, 10100, "WEAPONRECIPEINSTANCE", 0), (10100, 10200, "POTIONRECIPEINSTANCE", 1),
            (10200, 10300, "MEALRECIPEINSTANCE", 1), (10300, 10400, "SCROLLRECIPEINSTANCE", 1),
            (10400, 10450, "RUNECRAFTING", 1), (10450, 10500, "RUNEUPGRADE", 1), (10500, 10800, "ARMORUPGRADE", 1),
            (10800, 10900, "MISCRECIPE", 1), (20000, 20200, "WEAPONRECIPEINSTANCE", 0)
        };
        private const int _mealNr = 10200;
        private const int _mealDialogMode = 3;

        // A crafting choice ("1.", "Wszystko"): the recipe being crafted, the first of these that is set.
        private static readonly string[] _choiceRecipeVariables =
        {
            "POTIONALCHEMY_INSTANCE", "SCROLL_WRITING_INSTANCE", "COOKINGMEALS_INSTANCE", "BOWMAKING_INSTANCE",
            "SMITHWEAPON_INSTANCE"
        };

        // "Use all" choices: their text and a prefix before " (max)".
        private static readonly (string Text, bool HasDot)[] _allChoices =
        {
            ("DIALOG_ALL", true), ("PRINT_BOWMAKING_USEALLBRANCHES", false), ("PRINT_SMITHING_USEALLIRON", false),
            ("PC_POTIONALCHEMY_OTHER_ORE_USEALL", false)
        };

        private DaedalusVm _vm;
        private DaedalusSymbol _show;
        private DaedalusSymbol _hide;
        private bool _isRecipeSetupChecked;
        // The highlighted line the panel shows: a tab switch draws it again with the same self.
        private DialogHighlight _highlight;

        public bool IsActive { get; private set; }

        /// <summary>
        /// After the Gothic VM is loaded.
        /// </summary>
        public void Init()
        {
            _vm = _gameStateService.GothicVm;
            _show = _vm.GetSymbolByName(_showFunction);
            _hide = _vm.GetSymbolByName(_hideFunction);
            IsActive = _show is { Type: DaedalusDataType.Function, Size: 3 } && _hide != null &&
                       _vm.GetSymbolByName(_updateFunction) != null;
            if (!IsActive)
                return;

            Logger.Log("[KmCraftingView] The scripts have the crafting panel - shown for the highlighted dialog line.",
                LogCat.Dialog);
            GlobalEventDispatcher.DialogOptionHighlighted.AddListener(OnHighlighted);
            GlobalEventDispatcher.ScriptScreenNavigated.AddListener(OnNavigated);
            GlobalEventDispatcher.ScriptScreenElementClicked.AddListener(OnElementClicked);
            WarnMissingSymbols();
        }

        private void WarnMissingSymbols()
        {
            var names = new System.Collections.Generic.List<string>();
            foreach (var (_, _, recipes, _) in _recipeRanges)
                names.Add(recipes);
            names.AddRange(_choiceRecipeVariables);
            names.AddRange(new[]
            {
                "CRAFTINGVIEW_ISOPEN", "CRAFTINGVIEW_DLG", "CRAFTINGVIEW_SELECTEDTAB", "CV_CURRENTITEM",
                "CV_CURRENTMODE", "CV_CURRENTAMOUNT", "CRAFTINGVIEW_DIALOGMODE"
            });
            var missing = names.FindAll(name => _vm.GetSymbolByName(name) == null);
            if (missing.Count > 0)
                Logger.LogWarning("[KmCraftingView] Symbols of the mod's CRAFTINGVIEW_UPDATE missing (another mod " +
                                  $"version?): {string.Join(", ", missing)} - those lines show no panel.",
                    LogCat.Dialog);
        }

        /// <summary>
        /// Before another Gothic VM replaces this one.
        /// </summary>
        public void Stop()
        {
            GlobalEventDispatcher.DialogOptionHighlighted.RemoveListener(OnHighlighted);
            GlobalEventDispatcher.ScriptScreenNavigated.RemoveListener(OnNavigated);
            GlobalEventDispatcher.ScriptScreenElementClicked.RemoveListener(OnElementClicked);
            IsActive = false;
            _isRecipeSetupChecked = false;
            _highlight = null;
        }

        private void OnHighlighted(DialogHighlight highlight)
        {
            if (highlight == null)
            {
                HideIfOpen();
                _highlight = null;
                return;
            }

            _highlight = highlight;
            RunAsDialog(highlight, () => ShowForLine(highlight));
        }

        /// <summary>
        /// CRAFTINGVIEW_UPDATE for one highlighted line.
        /// </summary>
        private void ShowForLine(DialogHighlight highlight)
        {
            EnsureRecipes();
            var text = highlight.Text ?? string.Empty;
            var nr = highlight.Info?.Nr ?? 0;
            var shopItem = CheckShopItem(text);

            if (highlight.IsChoice)
                UpdateChoice(text, nr, shopItem);
            else
                UpdateInfo(nr, shopItem);
        }

        private void UpdateChoice(string text, int nr, int shopItem)
        {
            var recipe = GetChoiceRecipe();
            if (recipe != -1)
            {
                var amount = ToInt(text);
                if (amount <= 0)
                    amount = ToInt(text.Split('.')[0]);
                if (amount <= 0 && IsAllChoice(text, recipe, out var max))
                    amount = max;
                if (amount > 0)
                    Show(recipe, 1, amount);
                else
                    HideIfOpen();
            }
            else if (shopItem != -1)
            {
                if (GetInt("CRAFTINGVIEW_DIALOGMODE") == _mealDialogMode)
                    Show(GetRecipe("MEALRECIPEINSTANCE", nr - _mealNr), 1, 1);
                else
                    Show(shopItem, _modeNoTabs, 1);
            }
            else
            {
                HideIfOpen();
            }
        }

        private void UpdateInfo(int nr, int shopItem)
        {
            foreach (var (from, to, recipes, mode) in _recipeRanges)
            {
                if (nr < from || nr >= to)
                    continue;
                Show(GetRecipe(recipes, nr - from), mode, 1);
                return;
            }

            if (shopItem != -1)
                Show(shopItem, GetInt("CRAFTINGVIEW_DIALOGMODE") == _mealDialogMode ? 1 : _modeNoTabs, 1);
            else
                HideIfOpen();
        }

        /// <summary>
        /// The trader's goods: an item instance for the line's text, -1 for none. Which list depends on the
        /// dialog (CRAFTINGVIEW_DIALOGMODE, set by the trader's dialog).
        /// </summary>
        private int CheckShopItem(string text)
        {
            var check = GetInt("CRAFTINGVIEW_DIALOGMODE") switch
            {
                1 => "CRAFTINGVIEW_CHECKSELLWEAPONS",
                2 or 3 => "CRAFTINGVIEW_CHECKSELLFOOD",
                4 => "CRAFTINGVIEW_CHECKSELLTROPHY",
                5 => "CRAFTINGVIEW_CHECKSELLMEATANDPOTIONS",
                6 => "CRAFTINGVIEW_CHECKARMORS_MAGE",
                _ => "CRAFTINGVIEW_CHECKARMORS"
            };
            return _vm.GetSymbolByName(check) is { Type: DaedalusDataType.Function, Size: 1 }
                ? _vm.Call<int, string>(check, text)
                : -1;
        }

        private int GetChoiceRecipe()
        {
            foreach (var name in _choiceRecipeVariables)
            {
                var recipe = GetInt(name, -1);
                if (recipe != -1)
                    return recipe;
            }
            return -1;
        }

        /// <summary>
        /// "Wszystko. (3)" and the other "use all" lines, built like the scripts build them.
        /// </summary>
        private bool IsAllChoice(string text, int recipe, out int max)
        {
            max = _vm.GetSymbolByName(_maxFunction) != null ? _vm.Call<int, int>(_maxFunction, recipe) : 0;
            var amount = $"{GetString("PARENTHESISSTART")}{max}{GetString("PARENTHESISEND")}";
            foreach (var (name, hasDot) in _allChoices)
            {
                var allText = GetString(name) + (hasDot ? GetString("DOTSTRING") : string.Empty) + amount;
                if (string.Equals(text, allText, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Two tabs side by side: left is the ingredients (CV_INGREDIENTSTAB), right the properties
        /// (CV_PROPERTIESTAB). A push towards the shown tab changes nothing.
        /// </summary>
        private void OnNavigated(int direction)
        {
            SelectTab(direction < 0 ? _ingredientsTab : _propertiesTab);
        }

        private void OnElementClicked(int view)
        {
            if (view == 0)
                return;
            if (view == GetInt("CRAFTINGVIEW_NAVL"))
                SelectTab(_ingredientsTab);
            else if (view == GetInt("CRAFTINGVIEW_NAVR"))
                SelectTab(_propertiesTab);
        }

        /// <summary>
        /// CRAFTINGVIEW_SELECTEDTAB, then the panel drawn again (the mod's CRAFTINGVIEW_TABSWITCHER toggles instead).
        /// </summary>
        private void SelectTab(int newTab)
        {
            if (!IsPanelOpen() || GetInt("CV_CURRENTMODE") == _modeNoTabs)
                return;

            var tab = _vm.GetSymbolByName("CRAFTINGVIEW_SELECTEDTAB");
            if (tab == null || tab.GetInt(0) == newTab)
                return;
            tab.SetInt(newTab, 0);
            Logger.Log($"[KmCraftingView] Tab switched to {newTab}", LogCat.Dialog);
            RunAsDialog(_highlight, () =>
                Show(GetInt("CV_CURRENTITEM"), GetInt("CV_CURRENTMODE"), GetInt("CV_CURRENTAMOUNT")));
        }

        private void Show(int recipe, int mode, int amount)
        {
            if (recipe <= 0)
            {
                Logger.LogWarningOnce($"KmCraftingView.NoRecipe.{mode}",
                    $"[KmCraftingView] No recipe for the highlighted line (mode {mode}) - panel hidden (logged once).",
                    LogCat.Dialog);
                HideIfOpen();
                return;
            }
            _vm.Call(_show.Index, recipe, mode, amount);
        }

        private void HideIfOpen()
        {
            if (IsPanelOpen())
                RunAsDialog(_highlight, () => _vm.Call(_hide.Index));
        }

        /// <summary>
        /// CRAFTINGVIEW_ISOPEN with its views on our screen. The flag is a script variable and comes back with a
        /// savegame, the views don't (ScriptScreenService is cleared with the VM): a stale flag is reset instead of
        /// hiding views that don't exist.
        /// </summary>
        private bool IsPanelOpen()
        {
            if (GetInt("CRAFTINGVIEW_ISOPEN") != 1)
                return false;
            if (_screenService.Contains(GetInt("CRAFTINGVIEW_DLG")))
                return true;

            _vm.GetSymbolByName("CRAFTINGVIEW_ISOPEN")?.SetInt(0, 0);
            Logger.LogWarningOnce("KmCraftingView.StaleOpen",
                "[KmCraftingView] CRAFTINGVIEW_ISOPEN was set without its views (from a savegame?) - reset " +
                "(logged once).", LogCat.Dialog);
            return false;
        }

        /// <summary>
        /// The recipe arrays are filled by INIT_FEATURES_ALWAYS. Empty ones (that init didn't run) are filled once.
        /// </summary>
        private void EnsureRecipes()
        {
            if (_isRecipeSetupChecked)
                return;
            _isRecipeSetupChecked = true;
            if (GetRecipe("WEAPONRECIPEINSTANCE", 0) != 0 || _vm.GetSymbolByName(_setupFunction) == null)
                return;
            Logger.LogWarning($"[KmCraftingView] Recipe arrays are empty - {_setupFunction} runs now.", LogCat.Dialog);
            _vm.Call(_setupFunction);
        }

        /// <summary>
        /// The script functions run as in a dialog: self is the partner, other the hero. Restored after.
        /// A failing script must not break the dialog box's hover.
        /// </summary>
        private void RunAsDialog(DialogHighlight highlight, Action action)
        {
            var self = _vm.GlobalSelf;
            var other = _vm.GlobalOther;
            try
            {
                if (highlight?.Npc != null)
                    _vm.GlobalSelf = highlight.Npc;
                _vm.GlobalOther = _vm.GlobalHero;
                action();
            }
            catch (Exception e)
            {
                Logger.LogWarningOnce("KmCraftingView.Failed",
                    $"[KmCraftingView] The crafting panel's script failed: {e.Message} (logged once).", LogCat.Dialog);
            }
            finally
            {
                _vm.GlobalSelf = self;
                _vm.GlobalOther = other;
            }
        }

        private int GetRecipe(string array, int index)
        {
            var symbol = _vm.GetSymbolByName(array);
            return symbol != null && index >= 0 && index < symbol.Size ? symbol.GetInt((ushort)index) : 0;
        }

        private int GetInt(string name, int fallback = 0)
        {
            var symbol = _vm.GetSymbolByName(name);
            return symbol is { Type: DaedalusDataType.Int } ? symbol.GetInt(0) : fallback;
        }

        private string GetString(string name)
        {
            var symbol = _vm.GetSymbolByName(name);
            return symbol is { Type: DaedalusDataType.String } ? symbol.GetString(0) : string.Empty;
        }

        /// <summary>
        /// Ikarus' STR_ToInt: the whole text is a number, else 0.
        /// </summary>
        private static int ToInt(string text)
        {
            return int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
                ? value : 0;
        }
    }
}
