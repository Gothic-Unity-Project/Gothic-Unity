using ZenKit.Daedalus;

namespace Gothic.Core.Models.Dialog
{
    /// <summary>
    /// The dialog option the player points at - Gothic's highlighted line in the choice box
    /// (zCViewDialogChoice.choiceSelected). Raised by DialogService.
    /// </summary>
    public class DialogHighlight
    {
        /// <summary>
        /// The dialog partner (the hero himself in a mob dialog, e.g. at a stove).
        /// </summary>
        public NpcInstance Npc;

        /// <summary>
        /// The highlighted C_Info, or for a choice (Info_AddChoice) the C_Info whose choices are shown.
        /// </summary>
        public InfoInstance Info;

        /// <summary>
        /// The text of the line: the C_Info's description or the choice's text.
        /// </summary>
        public string Text;

        /// <summary>
        /// A line added with Info_AddChoice (the engine's CINFO_MGR_MODE_CHOICE), not a C_Info.
        /// </summary>
        public bool IsChoice;
    }
}
