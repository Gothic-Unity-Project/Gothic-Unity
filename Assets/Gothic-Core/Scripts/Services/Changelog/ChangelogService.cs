using System;
using System.Collections.Generic;
using Gothic.Core.Domain.Changelog;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Changelog;
using Reflex.Attributes;
using ZenKit;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Services.Changelog
{
    /// <summary>
    /// The in-game Changelog (Docs/changelog.md). Init() reads the releases (StreamingAssets, also the
    /// Android read) and the player's seen state once, while loading.
    ///
    /// Usage:
    /// * GetReleases() -> the releases (newest first) in the current language, icons resolved for the running game.
    /// * HasUnseen -> the seals. ChangelogSeenChanged tells when it changed.
    /// * MarkNewestSeen() -> the page, every time it opens (it opens on the newest release).
    /// </summary>
    public class ChangelogService
    {
        [Inject] private readonly GameStateService _gameStateService;

        private readonly ChangelogFileDomain _fileDomain = new();
        private readonly ChangelogSeenDomain _seenDomain = new();

        private ChangelogData _data = new();
        private ChangelogSeenData _seen = new();

        // Category id -> resolved icon item (null: none of its items is in the scripts), for _resolvedVm.
        private readonly Dictionary<string, string> _iconItems = new();
        private DaedalusVm _resolvedVm;

        /// <summary>
        /// The newest release wasn't opened yet.
        /// </summary>
        public bool HasUnseen => _seenDomain.IsUnseen(_seen, _data.NewestReleaseId);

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
                Logger.LogError($"[Changelog] Loading failed ({e.Message}): no Changelog this session.",
                    LogCat.Changelog);
                _data = new ChangelogData();
                _seen = new ChangelogSeenData();
            }

            Logger.Log($"[Changelog] {_data.Releases.Count} release(s), newest >{_data.NewestReleaseId}<, " +
                       $"last opened >{_seen.LastSeenReleaseId}<.", LogCat.Changelog);
            GlobalEventDispatcher.ChangelogSeenChanged.Invoke();
        }

        /// <summary>
        /// The releases, newest first, in GameStateService.Language (English before a game is chosen or where a
        /// language is missing). Built anew on every call - only when the page opens or flips.
        /// </summary>
        public List<ChangelogPageRelease> GetReleases()
        {
            var language = _gameStateService.Language;
            var canDrawIcons = CanDrawIcons;
            var releases = new List<ChangelogPageRelease>(_data.Releases.Count);
            foreach (var release in _data.Releases)
            {
                var pageRelease = new ChangelogPageRelease
                {
                    Id = release.Id,
                    Date = release.Date,
                    Title = release.Title.Get(language)
                };

                foreach (var section in release.Sections)
                {
                    var category = section.Category;
                    var pageSection = new ChangelogPageSection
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
            if (!_seenDomain.MarkSeen(_seen, _data.NewestReleaseId))
                return;

            _seenDomain.Save(_seen);
            GlobalEventDispatcher.ChangelogSeenChanged.Invoke();
        }

        /// <summary>
        /// The first of the category's items that the running game's scripts have (G1 and G2 name items differently).
        /// Resolved once per VM.
        /// </summary>
        private string ResolveIconItem(ChangelogCategory category)
        {
            var vm = _gameStateService.GothicVm;
            if (vm != _resolvedVm)
            {
                _iconItems.Clear();
                _resolvedVm = vm;
            }

            if (_iconItems.TryGetValue(category.Id, out var resolved))
                return resolved;

            resolved = vm.FirstExistingInstance(category.Icon.Items);
            if (resolved == null && category.Icon.Items.Count > 0)
                Logger.LogWarning($"[Changelog] Category {category.Id}: none of its icon items " +
                                  $"({string.Join(", ", category.Icon.Items)}) is in the scripts - showing its " +
                                  "texture or nothing.", LogCat.Changelog);

            _iconItems[category.Id] = resolved;
            return resolved;
        }
    }
}
