using System;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Dialog;
using Gothic.Core.Services;
using Reflex.Attributes;
using ZenKit;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Vm
{
    /// <summary>
    /// The Chronicles Of Myrtana 2.0 (a Gothic 2 mod) act on the highlighted dialog choice before it is picked: engine
    /// hooks on oCInformationManager::Update read the highlighted line from the engine's dialog box every frame. We
    /// don't run those hooks (no engine dialog box in memory); this is the one the story needs, in C#, run when the
    /// highlighted line changes (DialogOptionHighlighted):
    ///   - VOLFZACKEWARRIOR_INFOMANAGER_UPDATE_HOOK (Q514, the Volfzacke tomb's chess puzzle): pointing at a field
    ///     sends the warrior there (Npc_ExchangeRoutine), picking it only says "stay" - without the hover nobody stood
    ///     on the plates and the puzzle couldn't be solved.
    /// The previews of the barber, the player house and tic-tac-toe only show what picking the line does anyway -
    /// not here. Only for scripts that have the hook and its symbols. One per Gothic VM, owned by VmExternalService.
    /// </summary>
    public class KmChoicePreviewDomain
    {
        [Inject] private readonly GameStateService _gameStateService;

        private const string _hookFunction = "VOLFZACKEWARRIOR_INFOMANAGER_UPDATE_HOOK";
        private const string _warriorCheck = "C_VOLFZACK_IAMWARRIOR";
        private const string _levelVariable = "CURRENTLEVEL";
        private const string _volfzackeLevel = "ARCHOLOS_VOLFZACKE_ZEN";
        private const string _backText = "DIALOG_BACK";
        private const string _backFunction = "DIA_VOLFZACKWARRIOR_PUZZLE_BACK_FUNC";
        private const string _heroDialogVariable = "Q514_PUZZLEHERODIALOG";

        // Taken from the hook in The Chronicles Of Myrtana 2.0's GOTHIC.DAT (2026-12): the choice's text constant and
        // the function the hook calls for it.
        private static readonly (string Text, string Function)[] _puzzleChoices =
        {
            ("CHOICE_VZ_WARRIOR_PUZZLE_OUTSIDE_UP", "DIA_VOLFZACKWARRIOR_PUZZLE_OUTSIDE_UP_FUNC"),
            ("CHOICE_VZ_WARRIOR_PUZZLE_OUTSIDE_DOWN", "DIA_VOLFZACKWARRIOR_PUZZLE_OUTSIDE_DOWN_FUNC"),
            ("CHOICE_VZ_WARRIOR_PUZZLE_OUTSIDE_LEFT", "DIA_VOLFZACKWARRIOR_PUZZLE_OUTSIDE_LEFT_FUNC"),
            ("CHOICE_VZ_WARRIOR_PUZZLE_OUTSIDE_RIGHT", "DIA_VOLFZACKWARRIOR_PUZZLE_OUTSIDE_RIGHT_FUNC"),
            ("CHOICE_VZ_WARRIOR_PUZZLE_INSIDE_UPLEFT", "DIA_VOLFZACKWARRIOR_PUZZLE_INSIDE_UPLEFT_FUNC"),
            ("CHOICE_VZ_WARRIOR_PUZZLE_INSIDE_UPRIGHT", "DIA_VOLFZACKWARRIOR_PUZZLE_INSIDE_UPRIGHT_FUNC"),
            ("CHOICE_VZ_WARRIOR_PUZZLE_INSIDE_DOWNLEFT", "DIA_VOLFZACKWARRIOR_PUZZLE_INSIDE_DOWNLEFT_FUNC"),
            ("CHOICE_VZ_WARRIOR_PUZZLE_INSIDE_DOWNRIGHT", "DIA_VOLFZACKWARRIOR_PUZZLE_INSIDE_DOWNRIGHT_FUNC")
        };

        private DaedalusVm _vm;
        // The line handled last: like the hook's lastChoice, the same line again (the box drawn anew) does nothing.
        private string _lastText;

        /// <summary>
        /// After the Gothic VM is loaded.
        /// </summary>
        public void Init()
        {
            _vm = _gameStateService.GothicVm;
            if (_vm.GetSymbolByName(_hookFunction) == null)
                return;

            var missing = Array.FindAll(_puzzleChoices,
                choice => _vm.GetSymbolByName(choice.Text) == null || _vm.GetSymbolByName(choice.Function) == null);
            if (missing.Length > 0 || !_vm.HasSignature(_warriorCheck, typeof(int), typeof(NpcInstance)) ||
                _vm.GetSymbolByName(_levelVariable) == null || _vm.GetSymbolByName(_volfzackeLevel) == null)
            {
                Logger.LogWarning($"[KmChoicePreview] {_hookFunction}: symbols missing or changed (another mod " +
                                  "version?) - the Volfzacke puzzle's warriors don't walk to the highlighted field.",
                    LogCat.Dialog);
                return;
            }

            Logger.Log("[KmChoicePreview] The scripts preview the Volfzacke puzzle's highlighted field - run in C#.",
                LogCat.Dialog);
            GlobalEventDispatcher.DialogOptionHighlighted.AddListener(OnHighlighted);
        }

        /// <summary>
        /// Before another Gothic VM replaces this one.
        /// </summary>
        public void Stop()
        {
            GlobalEventDispatcher.DialogOptionHighlighted.RemoveListener(OnHighlighted);
            _lastText = null;
        }

        private void OnHighlighted(DialogHighlight highlight)
        {
            // The hook: a choice box (CINFO_MGR_MODE_CHOICE) of a valid partner in the Volfzacke tomb.
            if (highlight is not { IsChoice: true, Npc: not null } || string.IsNullOrEmpty(highlight.Text))
            {
                _lastText = null;
                return;
            }
            if (highlight.Text == _lastText)
                return;
            _lastText = highlight.Text;
            if (GetInt(_levelVariable) != GetInt(_volfzackeLevel))
                return;

            var function = FindFunction(highlight.Text);
            if (function == null)
                return;

            using (new VmGlobalsScope(_vm, highlight.Npc, _vm.GlobalHero, null))
            {
                try
                {
                    if (_vm.Call<int, NpcInstance>(_warriorCheck, highlight.Npc) == 0)
                        return;

                    Logger.Log($"[KmChoicePreview] '{highlight.Text}' highlighted - {function}", LogCat.Dialog);
                    _vm.Call(function);
                }
                catch (Exception e)
                {
                    Logger.LogWarningOnce("KmChoicePreview.Failed",
                        $"[KmChoicePreview] {function} failed: {e.Message} (logged once).", LogCat.Dialog);
                }
            }
        }

        /// <returns>The function the hook calls for this line, null if none.</returns>
        private string FindFunction(string text)
        {
            foreach (var (choiceText, function) in _puzzleChoices)
            {
                if (IsText(text, choiceText))
                    return function;
            }

            // "Back" sends the warrior who isn't standing on a plate yet back - only in the hero's own puzzle dialog.
            return IsText(text, _backText) && GetInt(_heroDialogVariable) == 1 &&
                   _vm.GetSymbolByName(_backFunction) != null
                ? _backFunction
                : null;
        }

        /// <summary>
        /// Like the hook's Hlp_StrCmp with the choice's text constant.
        /// </summary>
        private bool IsText(string text, string constant)
        {
            var symbol = _vm.GetSymbolByName(constant);
            return symbol is { Type: DaedalusDataType.String } && symbol.GetString(0) == text;
        }

        private int GetInt(string name)
        {
            var symbol = _vm.GetSymbolByName(name);
            return symbol is { Type: DaedalusDataType.Int } ? symbol.GetInt(0) : -1;
        }
    }
}
