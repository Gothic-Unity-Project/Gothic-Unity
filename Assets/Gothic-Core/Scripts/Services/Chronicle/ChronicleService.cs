using System;
using System.Collections.Generic;
using Gothic.Core.Domain.Chronicle;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Chronicle;
using Reflex.Attributes;
using ZenKit;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Services.Chronicle
{
    /// <summary>
    /// The Chronicle, the in-game changelog (Docs/chronicle.md). Init() reads the releases (StreamingAssets, also the
    /// Android read) and the player's seen state once, while loading.
    ///
    /// Usage:
    /// * GetReleases() -> the releases (newest first) in the current language, icons resolved for the running game.
    /// * HasUnseen -> the seals. ChronicleSeenChanged tells when it changed.
    /// * MarkNewestSeen() -> the page, every time it opens (it opens on the newest release).
    /// </summary>
    public class ChronicleService
    {
        [Inject] private readonly GameStateService _gameStateService;

        private readonly ChronicleFileDomain _fileDomain = new();
        private readonly ChronicleSeenDomain _seenDomain = new();

        private ChronicleData _data = new();
        private ChronicleSeenData _seen = new();

        // Category id -> resolved icon item (null: none of its items is in the scripts), for _resolvedVm.
        private readonly Dictionary<string, string> _iconItems = new();
        private DaedalusVm _resolvedVm;

        /// <summary>
        /// The newest release wasn't opened yet.
        /// </summary>
        public bool HasUnseen => _seen.IsUnseen(_data.NewestReleaseId);

        /// <summary>
        /// Pictures come from the running game's installation: none before a game is chosen (game profile menu).
        /// </summary>
        public bool CanDrawIcons => _gameStateService.GothicVm != null;


        public void Init()
        {
            try
            {
                _data = _fileDomain.Load();
                _seen = _seenDomain.Load();
            }
            catch (Exception e)
            {
                // An optional feature must not break game start.
                Logger.LogError($"[Chronicle] Loading failed ({e.Message}): no Chronicle this session.",
                    LogCat.Chronicle);
                _data = new ChronicleData();
                _seen = new ChronicleSeenData();
            }

            Logger.Log($"[Chronicle] {_data.Releases.Count} release(s), newest >{_data.NewestReleaseId}<, " +
                       $"last opened >{_seen.LastSeenReleaseId}<.", LogCat.Chronicle);
            GlobalEventDispatcher.ChronicleSeenChanged.Invoke();
        }

        /// <summary>
        /// The releases, newest first, in GameStateService.Language (English before a game is chosen or where a
        /// language is missing). Built anew on every call - only when the page opens or flips.
        /// </summary>
        public List<ChroniclePageRelease> GetReleases()
        {
            var language = _gameStateService.Language;
            var canDrawIcons = CanDrawIcons;
            var releases = new List<ChroniclePageRelease>(_data.Releases.Count);
            foreach (var release in _data.Releases)
            {
                var pageRelease = new ChroniclePageRelease
                {
                    Id = release.Id,
                    Date = release.Date,
                    Title = release.Title.Get(language)
                };

                foreach (var section in release.Sections)
                {
                    var category = section.Category;
                    var pageSection = new ChroniclePageSection
                    {
                        CategoryId = category.Id,
                        Title = category.Title.Get(language),
                        Subtitle = category.Subtitle.Get(language),
                        IconItem = canDrawIcons ? ResolveIconItem(category) : null,
                        IconTexture = canDrawIcons ? category.Icon.Texture : null
                    };
                    foreach (var entry in section.Entries)
                        pageSection.Entries.Add(entry.Get(language));

                    pageRelease.Sections.Add(pageSection);
                }

                releases.Add(pageRelease);
            }

            return releases;
        }

        /// <summary>
        /// The page opened (on the newest release). Paging back to an older one changes nothing.
        /// </summary>
        public void MarkNewestSeen()
        {
            if (!_seen.MarkSeen(_data.NewestReleaseId))
                return;

            _seenDomain.Save(_seen);
            GlobalEventDispatcher.ChronicleSeenChanged.Invoke();
        }

        /// <summary>
        /// The first of the category's items that the running game's scripts have (G1 and G2 name items differently).
        /// Resolved once per VM.
        /// </summary>
        private string ResolveIconItem(ChronicleCategory category)
        {
            var vm = _gameStateService.GothicVm;
            if (vm != _resolvedVm)
            {
                _iconItems.Clear();
                _resolvedVm = vm;
            }

            if (_iconItems.TryGetValue(category.Id, out var resolved))
                return resolved;

            resolved = null;
            foreach (var item in category.Icon.Items)
            {
                if (!vm.GetSymbolByName(item).IsInstanceWithClass())
                    continue;

                resolved = item;
                break;
            }

            if (resolved == null && category.Icon.Items.Count > 0)
                Logger.LogWarning($"[Chronicle] Category {category.Id}: none of its icon items " +
                                  $"({string.Join(", ", category.Icon.Items)}) is in the scripts - showing its " +
                                  "texture or nothing.", LogCat.Chronicle);

            _iconItems[category.Id] = resolved;
            return resolved;
        }
    }
}
