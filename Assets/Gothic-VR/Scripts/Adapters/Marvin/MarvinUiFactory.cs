using System;
using Gothic.Core.Adapters.UI;
using Gothic.Core.Models.Caches;
using Gothic.Core.Services.Caches;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Gothic.VR.Adapters.Marvin
{
    /// <summary>
    /// Builds the Dev tab's elements at runtime from the debug UI prefabs (like the Inspector's fields), placed by
    /// center and size. Every button ticks on hover (MarvinHoverHaptics).
    /// </summary>
    public class MarvinUiFactory
    {
        // The ToggleButton prefab's light text - the Button prefab's dark one is hard to read on its dark background.
        private static readonly Color _textColor = new(0.933f, 0.933f, 0.933f, 1f);
        private const float _disabledTextAlpha = 0.35f;

        private readonly ResourceCacheService _resourceCacheService;
        private readonly MarvinHoverHaptics _hoverHaptics;

        public MarvinUiFactory(ResourceCacheService resourceCacheService, MarvinHoverHaptics hoverHaptics)
        {
            _resourceCacheService = resourceCacheService;
            _hoverHaptics = hoverHaptics;
        }

        public RectTransform CreateArea(RectTransform parent, string name, Vector2 position, Vector2 size)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            Place(rect, position, size);
            return rect;
        }

        /// <summary>
        /// A plain button for actions (list entries, clear, teleport).
        /// </summary>
        public Button CreateButton(RectTransform parent, string label, Vector2 position, Vector2 size, Action onClick)
        {
            var button = Create<Button>(PrefabType.UiDebugButton, parent, label, position, size, onClick);
            button.GetComponentInChildren<TMP_Text>().color = _textColor;
            return button;
        }

        /// <summary>
        /// A button that shows a state (sections, switches): its owner sets SetActive/SetInactive after a click.
        /// </summary>
        public ToggleButton CreateToggleButton(RectTransform parent, string label, Vector2 position, Vector2 size,
            Action onClick)
        {
            return Create<ToggleButton>(PrefabType.UiDebugToggleButton, parent, label, position, size, onClick);
        }

        /// <param name="isWrapped">Several lines (the prefab's text stays on one).</param>
        public TMP_Text CreateText(RectTransform parent, string text, Vector2 position, Vector2 size,
            TextAlignmentOptions alignment, bool isWrapped = false)
        {
            var go = _resourceCacheService.TryGetPrefabObject(PrefabType.UiDebugText, parent: parent.gameObject);
            Place((RectTransform)go!.transform, position, size);
            var textComp = go.GetComponentInChildren<TMP_Text>();
            textComp.text = text;
            textComp.alignment = alignment;
            if (isWrapped)
                textComp.textWrappingMode = TextWrappingModes.Normal;
            return textComp;
        }

        public static void SetLabel(Selectable button, string label)
        {
            button.GetComponentInChildren<TMP_Text>().text = label;
        }

        /// <summary>
        /// The button's tint dims only its background - the label dims too.
        /// </summary>
        public static void SetInteractable(Selectable button, bool isInteractable)
        {
            if (button.interactable == isInteractable)
                return;
            button.interactable = isInteractable;
            var text = button.GetComponentInChildren<TMP_Text>();
            var color = text.color;
            color.a = isInteractable ? 1f : _disabledTextAlpha;
            text.color = color;
        }

        private T Create<T>(PrefabType prefab, RectTransform parent, string label, Vector2 position, Vector2 size,
            Action onClick) where T : Button
        {
            var go = _resourceCacheService.TryGetPrefabObject(prefab, label, parent.gameObject);
            Place((RectTransform)go!.transform, position, size);
            var button = go.GetComponent<T>();
            SetLabel(button, label);
            if (onClick != null)
                button.onClick.AddListener(() => onClick());
            _hoverHaptics?.AddTo(go);
            return button;
        }

        private static void Place(RectTransform rect, Vector2 position, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            rect.localRotation = Quaternion.identity;
            rect.localScale = Vector3.one;
        }
    }
}
