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
    /// paged with Gothic's up/down arrows right of the list, like AchievementsPage. A page is filled by measured
    /// heights (TMP preferred heights of the entries at the list's width, the header's layout height, the layout
    /// groups' spacing) up to the list's height; a section that doesn't fit continues on the next page under its
    /// header. The page starts are measured when a release is shown, again one frame later (Gothic's font sprites
    /// measure right only then), never per frame. Opens on the newest release and marks it seen. Item icons not drawn
    /// yet are requested for the shown sections only and swapped in when ready.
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
        [Tooltip("Parent of the sections (layout group, top aligned). Its parent's height is the page's height.")]
        [SerializeField] private RectTransform _content;
        [Tooltip("Inactive section, cloned per section of a page. Also measures the entries for the paging.")]
        [SerializeField] private ChronicleSectionView _sectionTemplate;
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
        // Where each page of the shown release starts: x = section, y = entry.
        private readonly List<Vector2Int> _pageStarts = new();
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
            MeasurePages();
            Refresh();
            // Gothic's font sprites only measure right from the next frame on (a fresh page measured too wide).
            if (isActiveAndEnabled)
                StartCoroutine(MeasureAgainNextFrame());
        }

        private void ShowPage(int page)
        {
            _currentPage = Mathf.Clamp(page, 0, Mathf.Max(0, _pageStarts.Count - 1));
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

            var shownCount = 0;
            if (_currentPage < _pageStarts.Count)
            {
                var start = _pageStarts[_currentPage];
                var section = start.x;
                var entry = start.y;
                shownCount = FillPage(release, ref section, ref entry, true);
            }

            for (var i = shownCount; i < _sectionViews.Count; i++)
                _sectionViews[i].gameObject.SetActive(false);

            _pageUpArrow.SetActive(_currentPage > 0);
            _pageDownArrow.SetActive(_currentPage < _pageStarts.Count - 1);

            LayoutRebuilder.ForceRebuildLayoutImmediate(_content);
        }

        /// <summary>
        /// The start of every page of the shown release.
        /// </summary>
        private void MeasurePages()
        {
            _pageStarts.Clear();
            if (_releases.Count == 0)
                return;

            var release = _releases[_releaseIndex];
            var section = 0;
            var entry = 0;
            while (section < release.Sections.Count)
            {
                _pageStarts.Add(new Vector2Int(section, entry));
                FillPage(release, ref section, ref entry, false);
            }
        }

        /// <summary>
        /// One page from (section, entry) on: whole sections while they fit, the section that doesn't fit is cut
        /// after the entries that do. At least one entry per page, even when it's taller than the page. Advances
        /// (section, entry) to the next page's start.
        /// </summary>
        /// <param name="isShown">Fill the section views; otherwise only measure.</param>
        /// <returns>Sections on this page.</returns>
        private int FillPage(ChroniclePageRelease release, ref int section, ref int entry, bool isShown)
        {
            var contentLayout = _content.GetComponent<VerticalLayoutGroup>();
            var viewport = (RectTransform)_content.parent;
            var width = _content.rect.width - contentLayout.padding.horizontal;
            var heightLeft = viewport.rect.height - contentLayout.padding.vertical;
            var headerHeight = _sectionTemplate.HeaderHeight;
            var entrySpacing = _sectionTemplate.EntrySpacing;

            var sectionCount = 0;
            while (section < release.Sections.Count)
            {
                var pageSection = release.Sections[section];
                var height = headerHeight + (sectionCount > 0 ? contentLayout.spacing : 0f);

                var entryCount = 0;
                while (entry + entryCount < pageSection.Entries.Count)
                {
                    var entryHeight = _sectionTemplate.MeasureEntry(pageSection.Entries[entry + entryCount], width) +
                                      (entryCount > 0 ? entrySpacing : 0f);
                    var isFirstOnPage = sectionCount == 0 && entryCount == 0;
                    if (height + entryHeight > heightLeft && !isFirstOnPage)
                        break;

                    height += entryHeight;
                    entryCount++;
                }

                // Not even the header and one entry fit: the section starts on the next page.
                var isCut = entryCount == 0 && (pageSection.Entries.Count > 0 || height > heightLeft);
                if (isCut && sectionCount > 0)
                    break;

                if (isShown)
                {
                    var view = GetSectionView(sectionCount);
                    view.Show(pageSection, entry, entryCount);
                    ShowIcon(view);
                }

                sectionCount++;
                heightLeft -= height;
                entry += entryCount;
                if (entry < pageSection.Entries.Count)
                    break;

                section++;
                entry = 0;
            }

            return sectionCount;
        }

        private IEnumerator MeasureAgainNextFrame()
        {
            yield return null;
            MeasurePages();
            _currentPage = Mathf.Clamp(_currentPage, 0, Mathf.Max(0, _pageStarts.Count - 1));
            Refresh();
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
