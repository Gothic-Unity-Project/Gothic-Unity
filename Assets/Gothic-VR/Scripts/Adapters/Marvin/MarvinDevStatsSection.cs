using System.Collections.Generic;
using Gothic.Core.Adapters.UI;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Marvin;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Marvin;
using UnityEngine;

namespace Gothic.VR.Adapters.Marvin
{
    /// <summary>
    /// Dev tab: the hero's stats (attributes, level, weapon skills) or an NPC's (hit points, attributes, frozen) as
    /// sliders and toggles. The NPC is the one a hand pointed at last, or the one spawned last.
    /// </summary>
    public class MarvinDevStatsSection : MarvinDevSection
    {
        private const float _refreshSeconds = 0.25f;

        private readonly MarvinDevService _devService;
        private readonly MarvinPropertyListView _propertyList;
        private readonly ToggleButton _heroButton;
        private readonly ToggleButton _focusButton;
        private readonly ToggleButton _lastSpawnedButton;

        private readonly RectTransform _content;
        // The rows start below the top row; the Dev area ends where the status line of the other sections ends.
        private readonly float _contentTop = ListTop;
        private readonly float _availableHeight = ListTop - (StatusY - StatusHeight / 2);

        private NpcContainer _npc;
        private ToggleButton _npcButton;
        private bool _isHeroShown = true;
        private float _nextRefreshTime;

        public override string Title => "Stats";

        public MarvinDevStatsSection(RectTransform root, MarvinUiFactory factory, MarvinDevService devService,
            ResourceCacheService resourceCacheService, MarvinHoverHaptics hoverHaptics) : base(root)
        {
            _devService = devService;

            var buttonSize = new Vector2(MarvinUiFactory.RowButtonWidth(3, Width), TopRowHeight);
            Vector2 At(int index) => new(MarvinUiFactory.RowX(index, 3, Width), TopRowY);
            _heroButton = factory.CreateToggleButton(root, "Hero", At(0), buttonSize, ShowHero);
            _focusButton = factory.CreateToggleButton(root, "NPC in focus", At(1), buttonSize,
                () => ShowNpc(_devService.GetFocusNpc(), "No NPC in focus - point a hand at one", _focusButton));
            _lastSpawnedButton = factory.CreateToggleButton(root, "Last spawned NPC", At(2), buttonSize,
                () => ShowNpc(_devService.GetLastSpawned(), "No spawned NPC alive", _lastSpawnedButton));

            // The rows start at the top left corner below the buttons.
            _content = factory.CreateArea(root, "Properties", Vector2.zero, new Vector2(Width, 310));
            _content.pivot = new Vector2(0, 1);
            _content.anchoredPosition = new Vector2(-Width / 2, _contentTop);
            _propertyList = new MarvinPropertyListView(_content, resourceCacheService, hoverHaptics);
        }

        public override void OnShown()
        {
            if (_isHeroShown)
                ShowHero();
            else
                ShowNpc(_npc, "The NPC is gone", _npcButton);
        }

        public override void Tick()
        {
            if (Time.unscaledTime < _nextRefreshTime)
                return;
            _nextRefreshTime = Time.unscaledTime + _refreshSeconds;

            if (!_isHeroShown)
            {
                if (_npc == null)
                    return;
                // Despawned meanwhile.
                if (_npc.Instance == null || _npc.Go == null)
                {
                    ShowNpc(null, "The NPC is gone", _npcButton);
                    return;
                }
            }
            _propertyList.RefreshValues();
        }

        private void ShowHero()
        {
            _isHeroShown = true;
            _npc = null;
            SetButtons(_heroButton);
            ShowRows(_devService.CollectHeroStats());
        }

        private void ShowNpc(NpcContainer npc, string missingText, ToggleButton button)
        {
            _isHeroShown = false;
            _npc = npc;
            _npcButton = button;
            SetButtons(button);
            ShowRows(npc != null
                ? _devService.CollectNpcStats(npc)
                : new List<object> { new MarvinPropertyHeader(missingText) });
        }

        /// <summary>
        /// A long list (G1 hero: skill and value per weapon talent) shrinks towards the top left to stay inside the
        /// Dev area.
        /// </summary>
        private void ShowRows(IReadOnlyList<object> rows)
        {
            var usedHeight = _propertyList.Show(rows);
            var scale = Mathf.Min(1f, _availableHeight / usedHeight);
            _content.localScale = new Vector3(scale, scale, 1f);
        }

        private void SetButtons(ToggleButton active)
        {
            foreach (var button in new[] { _heroButton, _focusButton, _lastSpawnedButton })
            {
                if (button == active)
                    button.SetActive();
                else
                    button.SetInactive();
            }
        }
    }
}
