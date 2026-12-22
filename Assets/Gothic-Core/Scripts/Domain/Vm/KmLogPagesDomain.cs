using System;
using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.UI;
using Gothic.Core.Services;
using Gothic.Core.Services.UI;
using Reflex.Attributes;
using ZenKit;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Vm
{
    /// <summary>
    /// The Chronicles Of Myrtana 2.0 (a Gothic 2 mod) has two more pages in its quest log: a bestiary (an entry per
    /// monster, from bestiary books) and wanted posters (bounties from the notice boards: open, ready to hand in,
    /// done). Its scripts fill them from engine hooks we don't run (oCMenu_Log::SetLogTopics calls
    /// BESTIARY_SETTOPICS / BOUNTYLOG_SETTOPICS, zCMenuItemList::DrawFront tells the selected line, zCMenuItem::Show
    /// shows it) and write into the engine's menu items through their own wrappers (ZCMENUITEMLIST__INSERTEND,
    /// ZCMENUITEMTEXT_SETTEXT, ZCMENUITEM_INSERTBACK) - those are ours here and write into ScriptLogPageService.
    /// The scripts keep deciding what is listed, in which order and how an entry reads.
    /// What the pages hold is a LeGo zCArray of instance symbols behind a PermMem handle (BESTIARYENTRIES_ARRAY):
    /// LeGo's save file isn't loaded, so it is saved here (CaptureEntries) and put back into the array.
    /// One per Gothic VM, owned by VmIkarusLeGoDomain. Docs/script-log-pages.md
    /// </summary>
    public class KmLogPagesDomain : IScriptLogPageSource
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly ScriptLogPageService _pageService;

        // The pages of The Chronicles Of Myrtana 2.0's scripts (GOTHIC.DAT 2026-12). Every name is the prefix and a
        // suffix: menu item names are string constants (BESTIARYITEMLISTNAME), the rest variables and functions.
        private static readonly string[] _pagePrefixes = { "BESTIARY", "BOUNTYLOG" };

        // The wanted posters count the completed ones (ZCMENUITEMLIST__DRAWFRONT_HOOK writes the text).
        private const string _completedCountSuffix = "COMPLETEDCOUNT";
        private const string _completedInfoSuffix = "COMPLETEDINFO";
        private const string _completedText = "PRINT_KMCOMPLETEDBOUNTIES";

        private DaedalusVm _vm;
        private VmVirtualMemory _memory;
        private readonly List<ScriptLogPage> _pages = new();

        // A loaded savegame's entries, put into the scripts' arrays once those exist (INIT_GLOBAL creates them).
        private Dictionary<string, List<string>> _pendingEntries;

        public KmLogPagesDomain()
        {
            this.Inject();
        }

        public void Init(VmExternalGuard guard, VmVirtualMemory memory)
        {
            _vm = _gameStateService.GothicVm;
            _memory = memory;
            if (!_vm.HasSignature("ZCMENUITEMLIST__INSERTEND", null, typeof(string), typeof(string), typeof(string),
                    typeof(string)))
                return;

            foreach (var prefix in _pagePrefixes)
            {
                var page = CreatePage(prefix);
                if (page != null)
                    _pages.Add(page);
            }
            if (_pages.Count == 0)
                return;

            SetupMenuItemFunctions(guard);
            _pageService.Register(this, _pages);
            Logger.Log($"[KmLogPages] Quest log pages of the scripts: {string.Join(", ", _pages.ConvertAll(p => p.Id))}",
                LogCat.Ui);
        }

        /// <summary>
        /// Before another Gothic VM replaces this one.
        /// </summary>
        public void Stop()
        {
            _pageService.Unregister(this);
            _pages.Clear();
            _pendingEntries = null;
        }

        private ScriptLogPage CreatePage(string prefix)
        {
            var missing = new List<string>();
            var page = new ScriptLogPage
            {
                Id = prefix,
                SelectItem = GetConstant(prefix + "SELNAME", missing),
                ListItem = GetConstant(prefix + "ITEMLISTNAME", missing),
                ViewerItems = new[]
                {
                    GetConstant(prefix + "CONTENTVIEWERBACK", missing), GetConstant(prefix + "CONTENTVIEWERIMAGE", missing),
                    GetConstant(prefix + "CONTENTVIEWERTITLE", missing), GetConstant(prefix + "CONTENTVIEWER", missing),
                    GetConstant(prefix + "CONTENTVIEWERDETAILS", missing)
                },
                PreviousItem = GetConstant(prefix + "CONTENTVIEWERNAVLEFT", missing),
                NextItem = GetConstant(prefix + "CONTENTVIEWERNAVRIGHT", missing)
            };
            var completedInfo = _vm.GetSymbolByName(prefix + _completedInfoSuffix);
            if (completedInfo is { Type: DaedalusDataType.String })
                page.ListExtraItems = new[] { completedInfo.GetString(0) };

            foreach (var name in new[] { SetTopics(prefix), UpdateSelected(prefix) })
                if (_vm.GetSymbolByName(name) is not { Type: DaedalusDataType.Function, Size: 0 })
                    missing.Add(name);
            foreach (var name in new[] { SelectedId(prefix), EntriesArray(prefix) })
                if (_vm.GetSymbolByName(name) is not { Type: DaedalusDataType.Int })
                    missing.Add(name);

            if (missing.Count == 0)
                return page;
            Logger.LogWarning($"[KmLogPages] {prefix}: symbols missing (another version of the mod?): " +
                              $"{string.Join(", ", missing)} - the page isn't shown.", LogCat.Ui);
            return null;
        }

        /// <summary>
        /// The mod's wrappers around the engine's menu items. Only the quest log pages call them (2026-12).
        /// </summary>
        private void SetupMenuItemFunctions(VmExternalGuard guard)
        {
            guard.OverrideFunction<string, string, string, string>("ZCMENUITEMLIST__INSERTEND",
                (title, content, list, _) => _pageService.AddEntry(list, title, content));
            if (_vm.HasSignature("ZCMENUITEMLIST__DELETECONTENT", null, typeof(string)))
                guard.OverrideFunction<string>("ZCMENUITEMLIST__DELETECONTENT", _pageService.ClearEntries);
            if (_vm.HasSignature("ZCMENUITEMTEXT_SETTEXT", null, typeof(string), typeof(string)))
                guard.OverrideFunction<string, string>("ZCMENUITEMTEXT_SETTEXT", _pageService.SetText);
            if (_vm.HasSignature("ZCMENUITEM_INSERTBACK", null, typeof(string), typeof(string)))
                guard.OverrideFunction<string, string>("ZCMENUITEM_INSERTBACK", _pageService.SetTexture);
            // Scrolls the text to its first line: ours starts there.
            if (_vm.HasSignature("ZCMENUITEMTEXT_SETTOPLINE", null, typeof(string), typeof(int)))
                guard.OverrideFunction<string, int>("ZCMENUITEMTEXT_SETTOPLINE", (_, _) => { });
        }

        /// <summary>
        /// The scripts run from our menu: self/other/item are what they were before (VmGlobalsScope.Keep), also for the
        /// other calls into the scripts.
        /// </summary>
        public void Fill(ScriptLogPage page)
        {
            using var scope = VmGlobalsScope.Keep(_vm);
            ApplyPendingEntries();
            Run(page, SetTopics(page.Id), () => _vm.Call(_vm.GetSymbolByName(SetTopics(page.Id)).Index));

            // BESTIARY_REFRESHUNLOCK clears the button's IT_DISABLED flag by this variable.
            var unlocked = _vm.GetSymbolByName(page.Id + "UNLOCKED");
            page.IsUnlocked = unlocked is { Type: DaedalusDataType.Int } ? unlocked.GetInt(0) != 0
                : page.Entries.Count > 0;

            var count = _vm.GetSymbolByName(page.Id + _completedCountSuffix);
            var text = _vm.GetSymbolByName(_completedText);
            if (page.ListExtraItems.Length > 0 && count is { Type: DaedalusDataType.Int } &&
                text is { Type: DaedalusDataType.String })
                _pageService.SetText(page.ListExtraItems[0], text.GetString(0) + count.GetInt(0));
        }

        /// <summary>
        /// What zCMenuItemList::DrawFront (selected line -> BESTIARY_SELECTEDITEMID) and zCMenuItem::Show of the viewer
        /// (BESTIARY_UPDATESELECTEDITEM) did.
        /// </summary>
        public void Select(ScriptLogPage page, int index)
        {
            using var scope = VmGlobalsScope.Keep(_vm);
            _vm.GetSymbolByName(SelectedId(page.Id)).SetInt(index, 0);
            Run(page, UpdateSelected(page.Id), () => _vm.Call(_vm.GetSymbolByName(UpdateSelected(page.Id)).Index));
        }

        /// <summary>
        /// Saving changes nothing in the scripts: the arrays are only read (no INIT_BESTIARY, no insert). A loaded
        /// savegame's entries not put into them yet (the log wasn't opened since) are saved as they came.
        /// </summary>
        public Dictionary<string, List<string>> CaptureEntries()
        {
            using var scope = VmGlobalsScope.Keep(_vm);
            var entries = new Dictionary<string, List<string>>();
            foreach (var page in _pages)
            {
                var names = new List<string>();
                foreach (var symbolIndex in ReadEntries(page.Id))
                    if (_vm.GetSymbolByIndex(symbolIndex) is { Type: DaedalusDataType.Instance } instance)
                        names.Add(instance.Name);
                if (_pendingEntries != null && _pendingEntries.TryGetValue(page.Id, out var pending) && pending != null)
                    names.AddRange(pending.Where(name => !names.Contains(name, StringComparer.OrdinalIgnoreCase)));
                entries[page.Id] = names;
            }
            return entries;
        }

        /// <summary>
        /// The array handles are script variables, saved with the game - LeGo's objects behind them aren't. In the new
        /// game's PermMem a handle would point to another object: the scripts make new arrays (INIT_BESTIARY).
        /// </summary>
        public void ResetEntries()
        {
            _pendingEntries = null;
            foreach (var page in _pages)
            {
                _vm.GetSymbolByName(EntriesArray(page.Id))?.SetInt(0, 0);
                _vm.GetSymbolByName(EntriesArray(page.Id) + "_TMP")?.SetInt(0, 0);
            }
        }

        public void RestoreEntries(Dictionary<string, List<string>> entries)
        {
            _pendingEntries = entries;
            Logger.Log($"[KmLogPages] Savegame entries waiting for the scripts' arrays: " +
                       $"{string.Join(", ", entries.Select(e => $"{e.Key} {e.Value?.Count ?? 0}"))}", LogCat.Ui);
        }

        /// <summary>
        /// The loaded savegame's entries go into the arrays the scripts made, those already in there stay once.
        /// </summary>
        private void ApplyPendingEntries()
        {
            if (_pendingEntries == null)
                return;
            var pending = _pendingEntries;
            _pendingEntries = null;

            foreach (var page in _pages)
            {
                if (!pending.TryGetValue(page.Id, out var names) || names == null || names.Count == 0)
                    continue;

                var handle = GetEntriesHandle(page.Id, true);
                if (handle == 0)
                {
                    Logger.LogWarning($"[KmLogPages] {page.Id}: no entries array - {names.Count} saved entries lost.",
                        LogCat.Ui);
                    continue;
                }

                var existing = new HashSet<int>(ReadEntries(page.Id));
                var insert = _vm.GetSymbolByName("MEM_ARRAYINSERT");
                var added = 0;
                foreach (var name in names)
                {
                    if (_vm.GetSymbolByName(name) is not { Type: DaedalusDataType.Instance } instance ||
                        !existing.Add(instance.Index))
                        continue;
                    _vm.Call(insert.Index, GetPointer(handle), instance.Index);
                    added++;
                }
                Logger.Log($"[KmLogPages] {page.Id}: {added} entries of the savegame restored.", LogCat.Ui);
            }
        }

        /// <summary>
        /// The instance symbols in the page's array (LeGo zCArray behind a PermMem handle), empty without one.
        /// </summary>
        private int[] ReadEntries(string prefix)
        {
            var handle = GetEntriesHandle(prefix, false);
            return handle == 0 ? Array.Empty<int>() : _memory.ReadZCArray(GetPointer(handle));
        }

        /// <param name="create">Let the scripts make the array if there is none (INIT_BESTIARY runs in INIT_GLOBAL).
        /// </param>
        /// <returns>0 without a valid handle.</returns>
        private int GetEntriesHandle(string prefix, bool create)
        {
            var handle = _vm.GetSymbolByName(EntriesArray(prefix)).GetInt(0);
            if (IsValidHandle(handle))
                return handle;
            if (!create || _vm.GetSymbolByName("INIT_" + prefix) is not { Type: DaedalusDataType.Function } init)
                return 0;

            _vm.Call(init.Index);
            handle = _vm.GetSymbolByName(EntriesArray(prefix)).GetInt(0);
            return IsValidHandle(handle) ? handle : 0;
        }

        /// <summary>
        /// LeGo's own functions (script bodies, a call by index doesn't run overrides).
        /// </summary>
        private bool IsValidHandle(int handle)
        {
            return handle != 0 && _vm.Call<int, int>(_vm.GetSymbolByName("HLP_ISVALIDHANDLE").Index, handle) != 0;
        }

        private int GetPointer(int handle)
        {
            return _vm.Call<int, int>(_vm.GetSymbolByName("GETPTR").Index, handle);
        }

        /// <summary>
        /// A failing script must not break the log menu.
        /// </summary>
        private static void Run(ScriptLogPage page, string function, Action call)
        {
            try
            {
                call();
            }
            catch (Exception e)
            {
                Logger.LogWarningOnce($"KmLogPages.Failed.{function}",
                    $"[KmLogPages] {page.Id}: {function} failed: {e.Message} (logged once).", LogCat.Ui);
            }
        }

        private string GetConstant(string name, List<string> missing)
        {
            var symbol = _vm.GetSymbolByName(name);
            if (symbol is { Type: DaedalusDataType.String })
                return symbol.GetString(0);
            missing.Add(name);
            return string.Empty;
        }

        private static string SetTopics(string prefix) => prefix + "_SETTOPICS";
        private static string UpdateSelected(string prefix) => prefix + "_UPDATESELECTEDITEM";
        private static string SelectedId(string prefix) => prefix + "_SELECTEDITEMID";
        private static string EntriesArray(string prefix) => prefix + "ENTRIES_ARRAY";
    }
}
