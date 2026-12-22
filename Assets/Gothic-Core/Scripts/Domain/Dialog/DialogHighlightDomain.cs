using Gothic.Core.Logging;
using Gothic.Core.Models.Dialog;
using Gothic.Core.Models.Npc;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Dialog
{
    /// <summary>
    /// The line of the dialog box the player points at, like Gothic's highlighted choice (zCViewDialogChoice). Raises
    /// GlobalEventDispatcher.DialogOptionHighlighted when it changes. Pointing away from the box keeps the line - in
    /// Gothic one line is always highlighted - only a chosen line or a closed box ends it.
    /// Nothing is highlighted before the player points at a line (Gothic starts at the first one).
    /// Owned by DialogService.
    /// </summary>
    public class DialogHighlightDomain
    {
        private DialogHighlight _highlight;

        public void HighlightInfo(DialogModel dialogs, InfoInstance info)
        {
            if (info == null || !dialogs.IsInDialog)
                return;
            Set(new DialogHighlight
            {
                Npc = dialogs.CurrentDialogNpc?.Instance, Info = info, Text = info.Description, IsChoice = false
            });
        }

        /// <param name="dialogs">Its current info is the one whose choices are shown.</param>
        public void HighlightChoice(DialogModel dialogs, DialogOption option)
        {
            if (option == null || !dialogs.IsInDialog)
                return;
            Set(new DialogHighlight
            {
                Npc = dialogs.CurrentDialogNpc?.Instance, Info = dialogs.CurrentInstance, Text = option.Text,
                IsChoice = true
            });
        }

        /// <summary>
        /// The box closed or a line was chosen.
        /// </summary>
        public void Clear()
        {
            if (_highlight == null)
                return;
            _highlight = null;
            GlobalEventDispatcher.DialogOptionHighlighted.Invoke(null);
        }

        private void Set(DialogHighlight highlight)
        {
            if (_highlight != null && _highlight.IsChoice == highlight.IsChoice && _highlight.Info == highlight.Info &&
                _highlight.Text == highlight.Text)
                return;

            _highlight = highlight;
            Logger.LogEditor($"[Dialog] Highlighted {(highlight.IsChoice ? "choice" : "info")} " +
                             $"'{highlight.Text}' (info nr {highlight.Info?.Nr})", LogCat.Dialog);
            GlobalEventDispatcher.DialogOptionHighlighted.Invoke(highlight);
        }
    }
}
