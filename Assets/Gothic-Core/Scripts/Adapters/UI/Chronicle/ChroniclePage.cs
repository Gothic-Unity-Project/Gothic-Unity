using System.Collections;
using System.Collections.Generic;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Chronicle;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Chronicle;
using Gothic.Core.Services.Meshes;
using Gothic.Services.UI;
using Reflex.Attributes;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Adapters.UI.Chronicle
{
    /// <summary>
    /// The Chronicle, what's new in the game (Docs/chronicle.md). VR: help panel tab (VRHelpCorePageTab loads it via
    /// PrefabType.UiChroniclePage); game profile menu: a nested instance. Shows one release: its title, version and
    /// date, the older/newer buttons, and its sections (category icon, title, subtitle, entries). The entries are
    /// paged with Gothic's up/down arrows right of the list, like AchievementsPage: a page holds _linesPerPage lines, a
    /// section header counts _headerLines, a section that doesn't fit continues on the next page under its header.
    /// Opens on the newest release and marks it seen. Built on open and on a flip - no per-frame work. Item icons not
    /// drawn yet are requested for the shown sections only and swapped in when ready.
    /// </summary>
    public class ChroniclePage : MonoBehaviour
    {
        private const string _headlineKey = "chronicle.tab";
        private const string _olderKey = "chronicle.older";
        private const string _newerKey = "chronicle.newer";

        [Tooltip("\"Chronicle\" (chronicle.tab).")]
        [SerializeField] private TMP_Text _headlineText;
        [Tooltip("The release's title, e.g. \"The Smith's Hammer\".")]
        [SerializeField] private TMP_Text _releaseTitleText;
        [Tooltip("The release's version and date.")]
        [SerializeField] private TMP_Text _releaseInfoText;
        [Tooltip("Shows the next older release. Hidden on the oldest.")]
        [SerializeField] private Button _olderButton;
        [Tooltip("Label of the older button (chronicle.older).")]
        [SerializeField] private TMP_Text _olderText;
        [Tooltip("Shows the next newer release. Hidden on the newest.")]
        [SerializeField] private Button _newerButton;
        [Tooltip("Label of the newer button (chronicle.newer).")]
        [SerializeField] private TMP_Text _newerText;
        [Tooltip("The list area. The page arrows sit at its right edge.")]
        [SerializeField] private RectTransform _listRoot;
        [Tooltip("Parent of the sections (layout group, top aligned).")]
        [SerializeField] private RectTransform _content;
        [Tooltip("Inactive section, cloned per section of a page.")]
        [SerializeField] private ChronicleSectionView _sectionTemplate;
        [Tooltip("Lines per page: entries plus section headers. The list area has to fit them, also when an entry " +
                 "wraps.")]
        [SerializeField] private int _linesPerPage = 10;
        [Tooltip("Lines a section header (icon, title, subtitle) takes of a page.")]
        [SerializeField] private int _headerLines = 2;
        [Tooltip("Width and height of a page arrow (Canvas units).")]
        [SerializeField] private float _arrowSize = 40f;
        [Tooltip("Distance of a page arrow from the list's right and top/bottom edge (Canvas units), off the frame.")]
        [SerializeField] private float _arrowMargin = 24f;
        [Tooltip("Optional. Up arrow where Gothic's (O.TGA) isn't loaded yet: the game profile menu.")]
        [SerializeField] private Texture _fallbackArrowUp;
        [Tooltip("Optional. Down arrow where Gothic's (U.TGA) isn't loaded yet: the game profile menu.")]
        [SerializeField] private Texture _fallbackArrowDown;

        [Inject] private readonly ChronicleService _chronicleService;
        [Inject] private readonly LocalizationService _localizationService;
        [Inject] private readonly TextureCacheService _textureCacheService;
        [Inject] private readonly ItemIconService _itemIconService;
        [Inject] private readonly TextureService _textureService;

        private readonly List<ChronicleSectionView> _sectionViews = new();
        private List<ChroniclePageRelease> _releases = new();
        private GameObject _pageUpArrow;
        private GameObject _pageDownArrow;
        private int _releaseIndex;
        private int _currentPage;

        // Created from its prefab at runtime (VRHelpCorePageTab) or nested in an inactive menu, outside a scene
        // scope's injection pass.
        private void Awake()
        {
            this.Inject();
            _sectionTemplate.gameObject.SetActive(false);
            _olderButton.onClick.AddListener(() => ShowRelease(_releaseIndex + 1));
            _newerButton.onClick.AddListener(() => ShowRelease(_releaseIndex - 1));

            // Before the first show: VRHelpCorePageTab puts all pictures of the page on top after it (in-game menu).
            _pageUpArrow = CreatePageArrow("ARROW_UP", _textureService.ArrowUpMaterial, _fallbackArrowUp, true,
                () => ShowPage(_currentPage - 1));
            _pageDownArrow = CreatePageArrow("ARROW_DOWN", _textureService.ArrowDownMaterial, _fallbackArrowDown,
                false, () => ShowPage(_currentPage + 1));
        }

        private void OnEnable()
        {
            GlobalEventDispatcher.ItemIconReady.AddListener(OnItemIconReady);

            _headlineText.text = _localizationService.GetText(_headlineKey);
            _olderText.text = _localizationService.GetText(_olderKey);
            _newerText.text = _localizationService.GetText(_newerKey);

            // Anew on every open: the language is known once a game is chosen.
            _releases = _chronicleService.GetReleases();
            ShowRelease(0);
            _chronicleService.MarkNewestSeen();
        }

        private void OnDisable()
        {
            GlobalEventDispatcher.ItemIconReady.RemoveListener(OnItemIconReady);
        }

        /// <summary>
        /// Only the sections with this item get their icon, no rebuild.
        /// </summary>
        private void OnItemIconReady(string itemInstance)
        {
            foreach (var view in _sectionViews)
            {
                if (view.gameObject.activeSelf &&
                    string.Equals(view.Section?.IconItem, itemInstance, System.StringComparison.OrdinalIgnoreCase))
                    ShowIcon(view);
            }
        }

        private void ShowRelease(int index)
        {
            _releaseIndex = Mathf.Clamp(index, 0, Mathf.Max(0, _releases.Count - 1));
            _currentPage = 0;
            Refresh();
        }

        private void ShowPage(int page)
        {
            _currentPage = page;
            Refresh();
        }

        private void Refresh()
        {
            var hasRelease = _releases.Count > 0;
            _olderButton.gameObject.SetActive(hasRelease && _releaseIndex < _releases.Count - 1);
            _newerButton.gameObject.SetActive(hasRelease && _releaseIndex > 0);
            _listRoot.gameObject.SetActive(hasRelease);
            if (!hasRelease)
            {
                _releaseTitleText.text = string.Empty;
                _releaseInfoText.text = string.Empty;
                return;
            }

            var release = _releases[_releaseIndex];
            _releaseTitleText.text = release.Title;
            _releaseInfoText.text = string.IsNullOrEmpty(release.Date) ? release.Id : $"{release.Id}    {release.Date}";

            // Walk the pages up to the shown one: a page's start depends on what fit on the ones before.
            var pageCount = 0;
            var section = 0;
            var entry = 0;
            var shownCount = 0;
            while (section < release.Sections.Count)
            {
                var isShown = pageCount == _currentPage;
                var count = FillPage(release, ref section, ref entry, isShown);
                if (isShown)
                    shownCount = count;
                pageCount++;
            }

            // A flip past the end (release changed under it): the last page.
            if (_currentPage >= pageCount && pageCount > 0)
            {
                _currentPage = pageCount - 1;
                Refresh();
                return;
            }

            for (var i = shownCount; i < _sectionViews.Count; i++)
                _sectionViews[i].gameObject.SetActive(false);

            _pageUpArrow.SetActive(_currentPage > 0);
            _pageDownArrow.SetActive(_currentPage < pageCount - 1);

            LayoutRebuilder.ForceRebuildLayoutImmediate(_content);
            // Gothic's font sprites only measure right from the next frame on (a fresh page measured too wide).
            if (isActiveAndEnabled)
                StartCoroutine(RebuildLayoutNextFrame());
        }

        /// <summary>
        /// One page from (section, entry) on: whole sections while they fit, the section that doesn't fit is cut
        /// after the entries that do (at least one per page). Advances (section, entry) to the next page's start.
        /// </summary>
        /// <param name="isShown">Fill the section views; otherwise only count.</param>
        /// <returns>Sections on this page.</returns>
        private int FillPage(ChroniclePageRelease release, ref int section, ref int entry, bool isShown)
        {
            var linesLeft = Mathf.Max(_headerLines + 1, _linesPerPage);
            var sectionCount = 0;
            while (section < release.Sections.Count)
            {
                var pageSection = release.Sections[section];
                var entriesLeft = pageSection.Entries.Count - entry;
                var linesNeeded = _headerLines + Mathf.Min(1, entriesLeft);
                if (sectionCount > 0 && linesLeft < linesNeeded)
                    break;

                var entryCount = Mathf.Min(entriesLeft, linesLeft - _headerLines);
                if (isShown)
                {
                    var view = GetSectionView(sectionCount);
                    view.Show(pageSection, entry, entryCount);
                    ShowIcon(view);
                }

                sectionCount++;
                linesLeft -= _headerLines + entryCount;
                entry += entryCount;
                if (entry < pageSection.Entries.Count)
                    break;

                section++;
                entry = 0;
            }

            return sectionCount;
        }

        private IEnumerator RebuildLayoutNextFrame()
        {
            yield return null;
            LayoutRebuilder.ForceRebuildLayoutImmediate(_content);
        }

        private ChronicleSectionView GetSectionView(int index)
        {
            if (index < _sectionViews.Count)
                return _sectionViews[index];

            var view = Instantiate(_sectionTemplate, _content, false);
            _sectionViews.Add(view);
            return view;
        }

        /// <summary>
        /// Gothic's arrow once a game is loaded, else the fallback (game profile menu).
        /// </summary>
        private GameObject CreatePageArrow(string arrowName, Material gothicArrow, Texture fallback, bool isTop,
            UnityAction onClick)
        {
            var texture = gothicArrow != null ? gothicArrow.mainTexture : null;
            var isGothicTexture = texture != null;
            return UiPageArrow.Create(_listRoot, arrowName, isGothicTexture ? texture : fallback, isGothicTexture,
                isTop, _arrowSize, _arrowMargin, onClick, LogCat.Chronicle);
        }

        /// <summary>
        /// An item not drawn yet shows the texture or nothing until ItemIconReady.
        /// </summary>
        private void ShowIcon(ChronicleSectionView view)
        {
            var item = view.Section.IconItem;
            if (item != null && _itemIconService.TryGetIcon(item) == null)
                _itemIconService.Request(item);

            if (!view.ShowIcon(_itemIconService, _textureCacheService))
                Logger.LogWarning($"[ChroniclePage] Icon texture >{view.Section.IconTexture}< of category " +
                                  $">{view.Section.CategoryId}< not found.", LogCat.Chronicle);
        }
    }
}
