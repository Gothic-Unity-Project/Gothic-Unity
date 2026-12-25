using System.Collections.Generic;
using Gothic.Core.Models.UI;

namespace Gothic.Core.Services.UI
{
    /// <summary>
    /// Scripts with their own quest log pages (ScriptLogPage) register one of these at ScriptLogPageService, per
    /// Gothic VM: The Chronicles Of Myrtana 2.0's KmLogPagesDomain. It runs the scripts that fill the pages.
    /// </summary>
    public interface IScriptLogPageSource
    {
        /// <summary>
        /// The scripts fill the page's list again (ScriptLogPageService.AddEntry) and its IsUnlocked.
        /// </summary>
        void Fill(ScriptLogPage page);

        /// <summary>
        /// The scripts show the entry at this index of the list Fill() made: they set the viewer items' texts and
        /// pictures (ScriptLogPageService.SetText/SetTexture).
        /// </summary>
        void Select(ScriptLogPage page, int index);

        /// <summary>
        /// Page id -> what the page holds (names of script instances), for the savegame.
        /// </summary>
        Dictionary<string, List<string>> CaptureEntries();

        /// <summary>
        /// A new game starts or a savegame is loaded: forget the previous game's entries.
        /// </summary>
        void ResetEntries();

        /// <summary>
        /// The entries of a loaded savegame, from CaptureEntries().
        /// </summary>
        void RestoreEntries(Dictionary<string, List<string>> entries);
    }
}
