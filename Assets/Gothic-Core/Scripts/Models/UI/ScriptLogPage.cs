using System.Collections.Generic;

namespace Gothic.Core.Models.UI
{
    /// <summary>
    /// A page of the quest log (Gothic's oCMenu_Log) beside the missions and notes, filled by a mod's scripts: The
    /// Chronicles Of Myrtana 2.0's bestiary and wanted posters. All names are menu items of the mod's MENU_LOG
    /// (MENU.DAT). Kept by ScriptLogPageService, shown by the quest log menu.
    /// </summary>
    public class ScriptLogPage
    {
        /// <summary>
        /// The scripts' name for the page, e.g. BESTIARY. Also its key in the savegame.
        /// </summary>
        public string Id;

        /// <summary>
        /// The button in the log's left column that opens the list.
        /// </summary>
        public string SelectItem;

        /// <summary>
        /// The list box (MENU_ITEM_LISTBOX) with one line per entry.
        /// </summary>
        public string ListItem;

        /// <summary>
        /// Shown along the list, e.g. the number of completed wanted posters.
        /// </summary>
        public string[] ListExtraItems = System.Array.Empty<string>();

        /// <summary>
        /// Shown for an opened entry instead of the log, back to front: its background first.
        /// </summary>
        public string[] ViewerItems = System.Array.Empty<string>();

        /// <summary>
        /// The arrows to the previous and next entry (pictures in the mod's menu, the engine's keys switch them).
        /// </summary>
        public string PreviousItem;
        public string NextItem;

        /// <summary>
        /// The scripts unlocked the page (its first entry). Before that, its button is disabled in Gothic.
        /// </summary>
        public bool IsUnlocked;

        public readonly List<ScriptLogEntry> Entries = new();
    }
}
