using System;
using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Logging;
using Gothic.Core.Models.UI;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Services.UI
{
    /// <summary>
    /// The quest log pages a mod's scripts fill beside the missions and notes (ScriptLogPage: The Chronicles Of
    /// Myrtana 2.0's bestiary and wanted posters). The scripts write into the engine's menu items there (list lines,
    /// texts, pictures); those writes land here (IScriptLogPageSource, registered per Gothic VM), the quest log menu
    /// shows them. Without a source (every other game) there are no pages. Docs/script-log-pages.md
    /// </summary>
    public class ScriptLogPageService
    {
        private IScriptLogPageSource _source;
        private readonly List<ScriptLogPage> _pages = new();

        // Menu item name -> what the scripts set on it (zCMenuItemText::SetText, zCMenuItem::InsertBack).
        private readonly Dictionary<string, string> _texts = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _textures = new(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyList<ScriptLogPage> Pages => _pages;

        public void Register(IScriptLogPageSource source, IEnumerable<ScriptLogPage> pages)
        {
            Clear();
            _source = source;
            _pages.AddRange(pages);
        }

        /// <summary>
        /// The scripts are replaced (another game start): their pages go with them.
        /// </summary>
        public void Unregister(IScriptLogPageSource source)
        {
            if (_source != source)
                return;
            _source = null;
            Clear();
        }

        /// <summary>
        /// When the log opens: the scripts fill every page again, as Gothic does on oCMenu_Log::SetLogTopics.
        /// </summary>
        public void Refresh()
        {
            foreach (var page in _pages)
            {
                page.Entries.Clear();
                _source?.Fill(page);
                Logger.LogEditor($"[ScriptLogPage] {page.Id}: {page.Entries.Count} entries, unlocked: {page.IsUnlocked}",
                    LogCat.Ui);
            }
        }

        /// <summary>
        /// The player opened an entry of a page's list: the scripts set what its viewer items show.
        /// </summary>
        public void Select(ScriptLogPage page, int index)
        {
            if (index < 0 || index >= page.Entries.Count)
                return;
            _source?.Select(page, index);
        }

        public ScriptLogPage GetPageByList(string listItem)
        {
            return _pages.Find(page => page.ListItem.Equals(listItem, StringComparison.OrdinalIgnoreCase));
        }

        public void ClearEntries(string listItem)
        {
            GetPageByList(listItem)?.Entries.Clear();
        }

        public void AddEntry(string listItem, string title, string text)
        {
            var page = GetPageByList(listItem);
            if (page == null)
            {
                Logger.LogWarningOnce($"ScriptLogPage.UnknownList.{listItem}",
                    $"[ScriptLogPage] The scripts filled the list {listItem}, which no page shows (logged once).",
                    LogCat.Ui);
                return;
            }
            page.Entries.Add(new ScriptLogEntry(ToLines(title), ToLines(text)));
        }

        public void SetText(string item, string text)
        {
            _texts[item] = ToLines(text);
        }

        public void SetTexture(string item, string texture)
        {
            _textures[item] = texture ?? string.Empty;
        }

        /// <returns>Null if the scripts set none.</returns>
        public string GetText(string item)
        {
            return _texts.GetValueOrDefault(item);
        }

        /// <returns>Null if the scripts set none, empty for "no picture".</returns>
        public string GetTexture(string item)
        {
            return _textures.GetValueOrDefault(item);
        }

        public Dictionary<string, List<string>> CaptureEntries()
        {
            return _source?.CaptureEntries();
        }

        public void ResetEntries()
        {
            _source?.ResetEntries();
        }

        public void RestoreEntries(Dictionary<string, List<string>> entries)
        {
            if (_source != null)
            {
                _source.RestoreEntries(entries);
                return;
            }

            var count = entries.Values.Sum(names => names?.Count ?? 0);
            if (count > 0)
                Logger.LogWarning($"[ScriptLogPage] The savegame has {count} quest log page entries, but the scripts " +
                                  "have no pages (another mod, or its version lacks them) - not restored.", LogCat.Ui);
        }

        private void Clear()
        {
            _pages.Clear();
            _texts.Clear();
            _textures.Clear();
        }

        /// <summary>
        /// Daedalus has no escapes: a script's "\n" arrives as backslash and n, Gothic's menu texts break the line
        /// there.
        /// </summary>
        private static string ToLines(string text)
        {
            return text?.Replace("\\n", "\n") ?? string.Empty;
        }
    }
}
