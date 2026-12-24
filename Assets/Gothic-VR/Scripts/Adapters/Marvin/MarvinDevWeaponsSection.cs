using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Gothic.Core.Adapters.UI;
using Gothic.Core.Models.Marvin;
using Gothic.Core.Services.Marvin;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static Gothic.Core.Models.Vm.VmGothicEnums;

namespace Gothic.VR.Adapters.Marvin
{
    /// <summary>
    /// Dev tab: the game's melee and ranged weapons as a swipeable list, by group (1H, 2H, bow, crossbow) and keyboard
    /// filter. A tap puts the weapon into a free hand - a bow or crossbow with ammunition into the inventory.
    /// </summary>
    public class MarvinDevWeaponsSection : MarvinDevSection
    {
        private static readonly (string Label, WeaponState Group)[] _groups =
        {
            ("All", WeaponState.NoWeapon),
            ("1H", WeaponState.W1H),
            ("2H", WeaponState.W2H),
            ("Bow", WeaponState.Bow),
            ("Crossbow", WeaponState.CBow)
        };

        private readonly MarvinDevService _devService;
        private readonly Action<string, Action<string>> _openFilterKeyboard;
        private readonly Func<string, string> _takeWeapon;
        private readonly ToggleButton[] _groupButtons = new ToggleButton[_groups.Length];
        private readonly Button _filterButton;
        private readonly MarvinPagedListView _list;
        private readonly TMP_Text _status;
        private readonly List<(string Label, Action OnClick)> _entries = new();

        private Task<List<MarvinWeaponEntry>> _weapons;
        private WeaponState _group = WeaponState.NoWeapon;
        private string _filter = string.Empty;
        private string _lastAction = string.Empty;
        private bool _isFilled;

        public override string Title => "Weapons";

        /// <param name="takeWeapon">Puts the weapon instance into a hand, returns what happened.</param>
        public MarvinDevWeaponsSection(RectTransform root, MarvinUiFactory factory, MarvinDevService devService,
            Action<string, Action<string>> openFilterKeyboard, Func<string, string> takeWeapon) : base(root)
        {
            _devService = devService;
            _openFilterKeyboard = openFilterKeyboard;
            _takeWeapon = takeWeapon;

            // Group buttons fill the row left of the filter button, all a gap apart.
            const float filterWidth = 160;
            var groupsWidth = Width - filterWidth - MarvinUiFactory.Gap;
            var groupsCenter = -Width / 2 + groupsWidth / 2;
            var groupButtonSize = new Vector2(MarvinUiFactory.RowButtonWidth(_groups.Length, groupsWidth),
                TopRowHeight);
            for (var i = 0; i < _groups.Length; i++)
            {
                var group = _groups[i].Group;
                var x = groupsCenter + MarvinUiFactory.RowX(i, _groups.Length, groupsWidth);
                _groupButtons[i] = factory.CreateToggleButton(root, _groups[i].Label, new Vector2(x, TopRowY),
                    groupButtonSize, () => SetGroup(group));
            }
            _filterButton = factory.CreateButton(root, string.Empty, new Vector2(Width / 2 - filterWidth / 2, TopRowY),
                new Vector2(filterWidth, TopRowHeight), () => _openFilterKeyboard(_filter, SetFilter));

            var listArea = factory.CreateArea(root, "List", new Vector2(0, ListY), new Vector2(Width, ListHeight));
            _list = listArea.gameObject.AddComponent<MarvinPagedListView>();
            _list.Init(factory, 2, ListRows, MarvinUiFactory.Gap);
            _list.PageChanged += UpdateStatus;

            _status = factory.CreateText(root, string.Empty, new Vector2(0, StatusY), new Vector2(Width, StatusHeight),
                TextAlignmentOptions.Center);
            UpdateButtons();
        }

        public override void OnShown()
        {
            // Built over a few frames the first time (every item instance of the scripts is read).
            if (_weapons is { IsFaulted: true })
                _weapons = null;
            _weapons ??= _devService.GetWeapons();
            if (!_isFilled)
                _status.text = "Reading the weapons...";
        }

        public override void Tick()
        {
            if (!_isFilled && _weapons is { IsCompleted: true })
                ApplyFilter();
        }

        private void SetGroup(WeaponState group)
        {
            _group = group;
            UpdateButtons();
            ApplyFilter();
        }

        private void SetFilter(string filter)
        {
            _filter = filter ?? string.Empty;
            UpdateButtons();
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            if (_weapons is not { IsCompleted: true })
                return;
            if (_weapons.IsFaulted)
            {
                _status.text = "The weapons couldn't be read - see the log";
                return;
            }

            _isFilled = true;
            _entries.Clear();
            foreach (var weapon in _weapons.Result)
            {
                if (_group != WeaponState.NoWeapon && weapon.Group != _group)
                    continue;
                if (_filter.Length > 0 && weapon.Name.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) < 0 &&
                    weapon.Instance.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                _entries.Add(($"{weapon.Name} ({weapon.Damage})", () => Take(weapon)));
            }
            _list.SetEntries(_entries);
        }

        private void Take(MarvinWeaponEntry weapon)
        {
            _lastAction = _takeWeapon(weapon.Instance);
            UpdateStatus();
        }

        private void UpdateButtons()
        {
            for (var i = 0; i < _groups.Length; i++)
            {
                if (_groups[i].Group == _group)
                    _groupButtons[i].SetActive();
                else
                    _groupButtons[i].SetInactive();
            }
            MarvinUiFactory.SetLabel(_filterButton, _filter.Length > 0 ? $"Filter: {_filter}" : "Filter");
        }

        private void UpdateStatus()
        {
            var page = _list.EntryCount == 0
                ? "No weapon matches"
                : $"Page {_list.PageIndex + 1} / {_list.PageCount} - swipe to turn";
            _status.text = _lastAction.Length > 0 ? $"{page}   |   {_lastAction}" : page;
        }
    }
}
