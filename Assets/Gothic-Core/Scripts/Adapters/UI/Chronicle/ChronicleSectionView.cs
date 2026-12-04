using System.Collections.Generic;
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
    /// rest is on the next page). Filled by ChroniclePage. Entry lines are pooled copies of the inactive template.
    /// </summary>
    public class ChronicleSectionView : MonoBehaviour
    {
        [Tooltip("The category's picture. Hidden when there is none (no game loaded, or not in the installation).")]
        [SerializeField] private RawImage _icon;
        [SerializeField] private TMP_Text _titleText;
        [Tooltip("The category's subtitle, e.g. \"New in the game\". Hidden when empty.")]
        [SerializeField] private TMP_Text _subtitleText;
        [Tooltip("Parent of the entry lines (layout group, top aligned).")]
        [SerializeField] private RectTransform _entriesRoot;
        [Tooltip("Inactive entry line, cloned per entry of the page.")]
        [SerializeField] private TMP_Text _entryTemplate;
        [Tooltip("Put in front of every entry.")]
        [SerializeField] private string _entryPrefix = "- ";

        private readonly List<TMP_Text> _entryLines = new();

        /// <summary>
        /// The section shown, to swap in an item icon once it's drawn.
        /// </summary>
        public ChroniclePageSection Section { get; private set; }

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
                line.text = _entryPrefix + section.Entries[firstEntry + i];
                line.gameObject.SetActive(true);
            }

            for (var i = entryCount; i < _entryLines.Count; i++)
                _entryLines[i].gameObject.SetActive(false);

            gameObject.SetActive(true);
        }

        /// <returns>False: the named texture isn't in the installation.</returns>
        public bool ShowIcon(ItemIconService itemIconService, TextureCacheService textureCacheService)
        {
            return GameIconView.Show(_icon, null, Section.IconItem, Section.IconTexture, itemIconService,
                textureCacheService);
        }

        private TMP_Text GetLine(int index)
        {
            if (index < _entryLines.Count)
                return _entryLines[index];

            var line = Instantiate(_entryTemplate, _entriesRoot, false);
            _entryLines.Add(line);
            return line;
        }
    }
}
