using System;
using System.Collections.Generic;
using Gothic.Core.Services.Marvin;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Gothic.VR.Adapters.Marvin
{
    /// <summary>
    /// Dev tab: every NPC instance of the scripts (story characters too, like Gothic's insert) as a swipeable list. A
    /// tap spawns the chosen count in front of the hero; the keyboard filters the list.
    /// </summary>
    public class MarvinDevSpawnSection : MarvinDevSection
    {
        private static readonly int[] _counts = { 1, 2, 3, 5, 10 };

        private readonly MarvinDevService _devService;
        private readonly Action<string, Action<string>> _openFilterKeyboard;
        private readonly Button _filterButton;
        private readonly Button _countButton;
        private readonly Button _clearButton;
        private readonly MarvinPagedListView _list;
        private readonly TMP_Text _status;
        private readonly List<(string Label, Action OnClick)> _entries = new();

        private string _filter = string.Empty;
        private string _lastAction = string.Empty;
        private int _countIndex;
        private int _shownSpawnCount = -1;
        private bool _isFilled;

        public override string Title => "Spawn";

        public MarvinDevSpawnSection(RectTransform root, MarvinUiFactory factory, MarvinDevService devService,
            Action<string, Action<string>> openFilterKeyboard) : base(root)
        {
            _devService = devService;
            _openFilterKeyboard = openFilterKeyboard;

            // Filter | count | clear, centered, a gap apart.
            const float sideWidth = 280;
            const float countWidth = 130;
            const float sideX = countWidth / 2 + MarvinUiFactory.Gap + sideWidth / 2;
            _filterButton = factory.CreateButton(root, string.Empty, new Vector2(-sideX, TopRowY),
                new Vector2(sideWidth, TopRowHeight), () => _openFilterKeyboard(_filter, SetFilter));
            _countButton = factory.CreateButton(root, string.Empty, new Vector2(0, TopRowY),
                new Vector2(countWidth, TopRowHeight), CycleCount);
            _clearButton = factory.CreateButton(root, string.Empty, new Vector2(sideX, TopRowY),
                new Vector2(sideWidth, TopRowHeight), () => _devService.ClearSpawned());

            var listArea = factory.CreateArea(root, "List", new Vector2(0, ListY), new Vector2(Width, ListHeight));
            _list = listArea.gameObject.AddComponent<MarvinPagedListView>();
            _list.Init(factory, 3, ListRows, MarvinUiFactory.Gap);
            _list.PageChanged += UpdateStatus;

            _status = factory.CreateText(root, string.Empty, new Vector2(0, StatusY), new Vector2(Width, StatusHeight),
                TextAlignmentOptions.Center);
            UpdateButtons();
        }

        public override void OnShown()
        {
            if (!_isFilled)
                ApplyFilter();
            _shownSpawnCount = -1;
        }

        public override void Tick()
        {
            var spawnCount = _devService.Spawned.Count;
            if (spawnCount == _shownSpawnCount)
                return;
            _shownSpawnCount = spawnCount;
            MarvinUiFactory.SetLabel(_clearButton, $"Clear spawned ({spawnCount})");
            MarvinUiFactory.SetInteractable(_clearButton, spawnCount > 0);
        }

        private void SetFilter(string filter)
        {
            _filter = filter ?? string.Empty;
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            _isFilled = true;
            _entries.Clear();
            foreach (var instance in _devService.GetNpcInstances())
            {
                if (_filter.Length > 0 && instance.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                _entries.Add((instance, () => Spawn(instance)));
            }
            _list.SetEntries(_entries);
            UpdateButtons();
        }

        private void Spawn(string instance)
        {
            var count = _devService.Spawn(instance, _counts[_countIndex]);
            _lastAction = count > 0 ? $"Spawned {count} x {instance}" : $"{instance} couldn't be spawned";
            UpdateStatus();
        }

        private void CycleCount()
        {
            _countIndex = (_countIndex + 1) % _counts.Length;
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            MarvinUiFactory.SetLabel(_filterButton, _filter.Length > 0 ? $"Filter: {_filter}" : "Filter (keyboard)");
            MarvinUiFactory.SetLabel(_countButton, $"Count: {_counts[_countIndex]}");
        }

        private void UpdateStatus()
        {
            var page = _list.EntryCount == 0
                ? "No NPC matches"
                : $"Page {_list.PageIndex + 1} / {_list.PageCount} - swipe to turn";
            _status.text = _lastAction.Length > 0 ? $"{page}   |   {_lastAction}" : page;
        }
    }
}
