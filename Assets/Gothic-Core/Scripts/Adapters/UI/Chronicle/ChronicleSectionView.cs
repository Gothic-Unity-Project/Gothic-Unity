using System.Collections.Generic;
using System.Globalization;
using Gothic.Core.Adapters.UI.Icons;
using Gothic.Core.Models.Chronicle;
using Gothic.Core.Services.Caches;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Gothic.Core.Adapters.UI.Chronicle
{
    /// <summary>
    /// One section of a Chronicle page: category icon, title, subtitle and the entries of this page (a slice, the
    /// rest is on the next page). Filled by ChroniclePage. Entry lines are pooled copies of the inactive template, each
    /// a bullet with a hanging indent (TMP indent tag: wrapped lines align with the text, not the bullet).
    /// Also measures, for the page's paging: the header's height and an entry's height at a width (TMP preferred
    /// values of the template, no layout pass).
    /// </summary>
    public class ChronicleSectionView : MonoBehaviour
    {
        [Tooltip("The category's picture. Hidden when there is none (no game loaded, or not in the installation).")]
        [SerializeField] private RawImage _icon;
        [SerializeField] private TMP_Text _titleText;
        [Tooltip("The category's subtitle, e.g. \"New in the game\". Hidden when empty.")]
        [SerializeField] private TMP_Text _subtitleText;
        [Tooltip("Icon, title and subtitle. Its LayoutElement's preferred height is the header's height.")]
        [SerializeField] private LayoutElement _header;
        [Tooltip("Parent of the entry lines (layout group, top aligned).")]
        [SerializeField] private RectTransform _entriesRoot;
        [Tooltip("Inactive entry line, cloned per entry of the page.")]
        [SerializeField] private TMP_Text _entryTemplate;
        [Tooltip("Bullet in front of every entry, where the entry's font has it (game profile menu).")]
        [SerializeField] private string _bullet = "\u2022";
        [Tooltip("Bullet where the entry's font hasn't the bullet: in game, Gothic's font (its 0x95 is empty).")]
        [SerializeField] private string _fallbackBullet = "\u2013";
        [Tooltip("Where the entry's text starts after the bullet, also for its wrapped lines (em of the entry font).")]
        [SerializeField] private float _bulletIndentEm = 1.2f;

        private readonly List<TMP_Text> _entryLines = new();

        /// <summary>
        /// The section shown, to swap in an item icon once it's drawn.
        /// </summary>
        public ChroniclePageSection Section { get; private set; }

        /// <summary>
        /// Height of the header and the gap to the entries (Canvas units).
        /// </summary>
        public float HeaderHeight => _header.preferredHeight + GetSpacing(transform);

        /// <summary>
        /// Gap between two entries (Canvas units).
        /// </summary>
        public float EntrySpacing => GetSpacing(_entriesRoot);

        private void Awake()
        {
            _entryTemplate.gameObject.SetActive(false);
        }

        /// <param name="firstEntry">Index of the first entry on this page.</param>
        /// <param name="entryCount">Entries on this page.</param>
        public void Show(ChroniclePageSection section, int firstEntry, int entryCount)
        {
            Section = section;
            _titleText.text = section.Title;
            _subtitleText.text = section.Subtitle;
            _subtitleText.gameObject.SetActive(!string.IsNullOrEmpty(section.Subtitle));

            for (var i = 0; i < entryCount; i++)
            {
                var line = GetLine(i);
                line.text = FormatEntry(section.Entries[firstEntry + i]);
                line.gameObject.SetActive(true);
            }

            for (var i = entryCount; i < _entryLines.Count; i++)
                _entryLines[i].gameObject.SetActive(false);

            gameObject.SetActive(true);
        }

        /// <param name="width">Width of the section (Canvas units).</param>
        /// <returns>Height of the entry's line when wrapped at this width (Canvas units).</returns>
        public float MeasureEntry(string entry, float width)
        {
            var padding = GetPadding(_entriesRoot);
            var textWidth = Mathf.Max(1f, width - padding.horizontal);
            return _entryTemplate.GetPreferredValues(FormatEntry(entry), textWidth, 0f).y;
        }

        /// <returns>False: the named texture isn't in the installation.</returns>
        public bool ShowIcon(ItemIconService itemIconService, TextureCacheService textureCacheService)
        {
            return GameIconView.Show(_icon, null, Section.IconItem, Section.IconTexture, itemIconService,
                textureCacheService);
        }

        private string FormatEntry(string entry)
        {
            var font = _entryTemplate.font;
            var bullet = font != null && font.HasCharacters(_bullet) ? _bullet : _fallbackBullet;
            var indent = _bulletIndentEm.ToString("0.##", CultureInfo.InvariantCulture);
            return $"{bullet}<indent={indent}em>{entry}</indent>";
        }

        private TMP_Text GetLine(int index)
        {
            if (index < _entryLines.Count)
                return _entryLines[index];

            var line = Instantiate(_entryTemplate, _entriesRoot, false);
            _entryLines.Add(line);
            return line;
        }

        private static float GetSpacing(Component layoutOwner)
        {
            return layoutOwner.TryGetComponent(out HorizontalOrVerticalLayoutGroup group) ? group.spacing : 0f;
        }

        private static RectOffset GetPadding(Component layoutOwner)
        {
            return layoutOwner.TryGetComponent(out HorizontalOrVerticalLayoutGroup group)
                ? group.padding
                : new RectOffset();
        }
    }
}
