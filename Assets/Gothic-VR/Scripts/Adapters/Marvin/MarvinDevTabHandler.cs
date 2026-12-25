using System;
using System.Collections.Generic;
using Gothic.Core.Adapters.UI;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Marvin;
using Gothic.VR.Adapters.UI;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Models.UI;
using Gothic.VR.Services;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.Marvin
{
    /// <summary>
    /// Dev tab: test fights fast - switches (hitboxes, freeze, god mode, teleport), spawn NPCs, take weapons, edit
    /// stats. Section buttons on top; long lists turn their pages by swiping. Built at runtime the first time the tab
    /// opens; the logic is MarvinDevService's.
    /// </summary>
    public class MarvinDevTabHandler : MonoBehaviour
    {
        [SerializeField, Tooltip("Where the filter keyboard stands (below the canvas; position, rotation, scale).")]
        private Transform _keyboardAnchor;

        [Inject] private readonly MarvinDevService _devService;
        [Inject] private readonly MarvinService _marvinService;
        [Inject] private readonly ResourceCacheService _resourceCacheService;
        [Inject] private readonly VRPlayerService _vrPlayerService;

        private const int _filterMaxLength = 24;
        // Same row as the Logs and Inspector tabs' buttons.
        private const float _sectionRowY = 200;
        private const float _sectionButtonHeight = 50;
        private static readonly Vector2 _sectionSize = new(750, 350);

        private readonly List<(MarvinDevSection Section, ToggleButton Button)> _sections = new();

        private MarvinDevSection _shown;
        private VirtualKeyboard _keyboard;

        private void OnEnable()
        {
            if (_sections.Count == 0)
                Build();
            Show(_shown ?? _sections[0].Section);
        }

        private void OnDisable()
        {
            CloseKeyboard();
        }

        private void Update()
        {
            _shown?.Tick();
        }

        private void Build()
        {
            var root = (RectTransform)transform;
            var hoverHaptics = GetComponentInParent<MarvinRootHandler>(true)?.HoverHaptics;
            var factory = new MarvinUiFactory(_resourceCacheService, hoverHaptics);

            RectTransform Area(string name) => factory.CreateArea(root, name, Vector2.zero, _sectionSize);
            Add(factory, new MarvinDevTogglesSection(Area("Switches"), factory, _devService, _marvinService));
            Add(factory, new MarvinDevSpawnSection(Area("Spawn"), factory, _devService, OpenFilterKeyboard));
            Add(factory, new MarvinDevWeaponsSection(Area("Weapons"), factory, _devService, OpenFilterKeyboard,
                TakeWeapon));
            Add(factory, new MarvinDevStatsSection(Area("Stats"), factory, _devService, _resourceCacheService,
                hoverHaptics));
            PlaceSectionButtons();
            Logger.Log("[MarvinDevTabHandler] Built", LogCat.Ui);
        }

        private void Add(MarvinUiFactory factory, MarvinDevSection section)
        {
            var button = factory.CreateToggleButton((RectTransform)transform, section.Title, Vector2.zero,
                Vector2.zero, () => Show(section));
            section.Root.gameObject.SetActive(false);
            _sections.Add((section, button));
        }

        private void PlaceSectionButtons()
        {
            var width = MarvinUiFactory.RowButtonWidth(_sections.Count, _sectionSize.x);
            for (var i = 0; i < _sections.Count; i++)
            {
                var x = MarvinUiFactory.RowX(i, _sections.Count, _sectionSize.x);
                MarvinUiFactory.Place((RectTransform)_sections[i].Button.transform, new Vector2(x, _sectionRowY),
                    new Vector2(width, _sectionButtonHeight));
            }
        }

        private void Show(MarvinDevSection section)
        {
            CloseKeyboard();
            _shown = section;
            foreach (var (other, button) in _sections)
            {
                other.Root.gameObject.SetActive(other == section);
                if (other == section)
                    button.SetActive();
                else
                    button.SetInactive();
            }
            section.OnShown();
        }

        /// <summary>
        /// Filters a list while typing.
        /// </summary>
        private void OpenFilterKeyboard(string current, Action<string> onChanged)
        {
            CloseKeyboard();
            _keyboard = VirtualKeyboard.Show(new VirtualKeyboardOptions
            {
                InitialText = current,
                MaxLength = _filterMaxLength,
                IsForcedUpperCase = true,
                IsClosedOnSubmit = true,
                FollowTarget = _keyboardAnchor,
                OnTextChanged = onChanged,
                OnSubmit = text =>
                {
                    onChanged(text);
                    _keyboard = null;
                },
                OnCancel = () => _keyboard = null
            });
        }

        private void CloseKeyboard()
        {
            if (_keyboard != null)
                _keyboard.Close();
            _keyboard = null;
        }

        /// <summary>
        /// Into a free hand (as if grabbed, so it's in the inventory too); a bow or crossbow brings ammunition.
        /// </summary>
        private string TakeWeapon(string instance)
        {
            var side = _vrPlayerService.PutNewItemIntoFreeHand(instance);
            if (side == null)
                return $"{instance} couldn't be created";

            _devService.AddAmmoFor(instance);
            return $"{instance} into the {side.Value.ToString().ToLowerInvariant()} hand";
        }
    }
}
