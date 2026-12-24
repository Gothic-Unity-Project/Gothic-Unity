using Gothic.VR.Interaction.Models;
using Gothic.VR.Interaction.Ports;
using Gothic.VR.Services;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Gothic.VR.Adapters.Marvin
{
    /// <summary>
    /// A soft tick in the hand whose laser pointer moves onto a button, toggle or slider of the Marvin panel. Owned by
    /// MarvinRootHandler; elements created at runtime (Inspector fields, Dev tab lists) are added by their tab.
    /// </summary>
    public class MarvinHoverHaptics
    {
        // Moving across a slider's handle and fill enters the slider once, but a fast pointer can leave and come back.
        private const float _minSecondsBetweenTicks = 0.08f;

        private readonly IVrUiPointers _uiPointers;
        private readonly VrHapticsService _hapticsService;

        private float _lastTickTime = float.MinValue;
        private Selectable _lastTicked;

        public MarvinHoverHaptics(IVrUiPointers uiPointers, VrHapticsService hapticsService)
        {
            _uiPointers = uiPointers;
            _hapticsService = hapticsService;
        }

        /// <summary>
        /// Every Selectable below root (inactive ones too) ticks on hover. Adding twice is fine.
        /// </summary>
        public void AddTo(GameObject root)
        {
            foreach (var selectable in root.GetComponentsInChildren<Selectable>(true))
            {
                if (!selectable.TryGetComponent<MarvinHoverHapticsTarget>(out _))
                    selectable.gameObject.AddComponent<MarvinHoverHapticsTarget>().Init(this, selectable);
            }
        }

        public void OnHovered(Selectable selectable, PointerEventData eventData)
        {
            if (!selectable.IsInteractable())
                return;
            if (selectable == _lastTicked && Time.unscaledTime - _lastTickTime < _minSecondsBetweenTicks)
                return;
            // Mouse in the editor's Game view: no hand.
            if (!_uiPointers.TryGetHandSide(eventData, out var side))
                return;

            _lastTicked = selectable;
            _lastTickTime = Time.unscaledTime;
            _hapticsService.Vibrate(side, VrHapticPreset.Touch);
        }
    }
}
