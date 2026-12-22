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

        private NpcContainer _npc;
        private ToggleButton _npcButton;
        private bool _isHeroShown = true;
        private float _nextRefreshTime;

        public override string Title => "Stats";

        public MarvinDevStatsSection(RectTransform root, MarvinUiFactory factory, MarvinDevService devService,
            ResourceCacheService resourceCacheService, MarvinHoverHaptics hoverHaptics) : base(root)
        {
            _devService = devService;

            var buttonSize = new Vector2(230, TopRowHeight);
            _heroButton = factory.CreateToggleButton(root, "Hero", new Vector2(-250, TopRowY), buttonSize, ShowHero);
            _focusButton = factory.CreateToggleButton(root, "NPC in focus", new Vector2(0, TopRowY), buttonSize,
                () => ShowNpc(_devService.GetFocusNpc(), "No NPC in focus - point a hand at one", _focusButton));
            _lastSpawnedButton = factory.CreateToggleButton(root, "Last spawned NPC", new Vector2(250, TopRowY),
                buttonSize, () => ShowNpc(_devService.GetLastSpawned(), "No spawned NPC alive", _lastSpawnedButton));

            // The rows start at the top left corner below the buttons.
            var content = factory.CreateArea(root, "Properties", Vector2.zero, new Vector2(Width, 310));
            content.pivot = new Vector2(0, 1);
            content.anchoredPosition = new Vector2(-Width / 2, TopRowY - TopRowHeight / 2 - 5);
            _propertyList = new MarvinPropertyListView(content, resourceCacheService, hoverHaptics);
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
            _propertyList.Show(_devService.CollectHeroStats());
        }

        private void ShowNpc(NpcContainer npc, string missingText, ToggleButton button)
        {
            _isHeroShown = false;
            _npc = npc;
            _npcButton = button;
            SetButtons(button);
            _propertyList.Show(npc != null
                ? _devService.CollectNpcStats(npc)
                : new List<object> { new MarvinPropertyHeader(missingText) });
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
