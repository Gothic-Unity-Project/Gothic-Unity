using Gothic.Core.Adapters.Debugging.Fighting;
using Gothic.Core.Adapters.UI;
using Gothic.Core.Manager;
using Gothic.Core.Models.Marvin;
using Gothic.Core.Services.Marvin;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Gothic.VR.Adapters.Marvin
{
    /// <summary>
    /// Dev tab: hitbox view, freeze of the spawned NPCs, god mode, clear the spawned NPCs, teleport to the world's
    /// quiet spot.
    /// </summary>
    public class MarvinDevTogglesSection : MarvinDevSection
    {
        private const float _refreshSeconds = 0.25f;

        private static readonly Vector2 _buttonSize = new(340, 50);

        private readonly MarvinDevService _devService;
        private readonly MarvinService _marvinService;
        private readonly ToggleButton _hitboxesButton;
        private readonly ToggleButton _freezeButton;
        private readonly ToggleButton _godModeButton;
        private readonly Button _clearButton;
        private readonly Button _teleportButton;
        private readonly TMP_Text _status;

        private float _nextRefreshTime;
        private int _shownSpawnCount = -1;

        public override string Title => "Switches";

        public MarvinDevTogglesSection(RectTransform root, MarvinUiFactory factory, MarvinDevService devService,
            MarvinService marvinService) : base(root)
        {
            _devService = devService;
            _marvinService = marvinService;

            // Two columns, rows a gap apart from the section buttons (top 175) down.
            const float column = 185;
            var row1 = 175 - MarvinUiFactory.Gap - _buttonSize.y / 2;
            var row2 = row1 - _buttonSize.y - MarvinUiFactory.Gap;
            var row3 = row2 - _buttonSize.y - MarvinUiFactory.Gap;
            _hitboxesButton = factory.CreateToggleButton(root, "Show hitboxes", new Vector2(-column, row1), _buttonSize,
                () => _marvinService.SetView(MarvinView.Hitboxes, !_marvinService.IsViewOn(MarvinView.Hitboxes)));
            _freezeButton = factory.CreateToggleButton(root, "Freeze spawned NPCs", new Vector2(column, row1),
                _buttonSize, () => _devService.SetFreeze(!_devService.IsFreezeOn));
            _godModeButton = factory.CreateToggleButton(root, "God mode", new Vector2(-column, row2), _buttonSize,
                () => _devService.ToggleGodMode());
            _clearButton = factory.CreateButton(root, "Clear spawned NPCs", new Vector2(column, row2), _buttonSize,
                () => _devService.ClearSpawned());
            _teleportButton = factory.CreateButton(root, "Teleport to quiet spot", new Vector2(-column, row3),
                _buttonSize, Teleport);
            factory.CreateText(root, ColliderDebugVisual.BuildLegend(), new Vector2(0, -92),
                new Vector2(Width - 60, 70), TextAlignmentOptions.Center, true);
            _status = factory.CreateText(root, string.Empty, new Vector2(0, StatusY), new Vector2(Width, StatusHeight),
                TextAlignmentOptions.Center);
        }

        public override void OnShown()
        {
            var hasSpot = _devService.TryGetDevSpot(out var waypoint);
            MarvinUiFactory.SetInteractable(_teleportButton, hasSpot);
            MarvinUiFactory.SetLabel(_teleportButton,
                hasSpot ? $"Teleport to quiet spot ({waypoint})" : "No quiet spot in this world");
            _shownSpawnCount = -1;
            Refresh();
        }

        public override void Tick()
        {
            if (Time.unscaledTime < _nextRefreshTime)
                return;
            Refresh();
        }

        /// <summary>
        /// The console (show hitboxes, god mode) and the panel switch the same states - shown as they are.
        /// </summary>
        private void Refresh()
        {
            _nextRefreshTime = Time.unscaledTime + _refreshSeconds;
            SetState(_hitboxesButton, _marvinService.IsViewOn(MarvinView.Hitboxes));
            SetState(_freezeButton, _devService.IsFreezeOn);
            SetState(_godModeButton, _devService.IsGodMode);

            var spawnCount = _devService.Spawned.Count;
            if (spawnCount == _shownSpawnCount)
                return;
            _shownSpawnCount = spawnCount;
            MarvinUiFactory.SetLabel(_clearButton, $"Clear spawned NPCs ({spawnCount})");
            MarvinUiFactory.SetInteractable(_clearButton, spawnCount > 0);
        }

        private void Teleport()
        {
            _status.text = _devService.TeleportToDevSpot() ? "Teleported" : "Teleport failed";
        }

        private static void SetState(ToggleButton button, bool isOn)
        {
            if (button.IsActiveState == isOn)
                return;
            if (isOn)
                button.SetActive();
            else
                button.SetInactive();
        }
    }
}
