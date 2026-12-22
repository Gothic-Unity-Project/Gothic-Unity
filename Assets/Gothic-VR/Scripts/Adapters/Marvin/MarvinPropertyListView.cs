using System;
using System.Collections.Generic;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Caches;
using Gothic.Core.Models.Marvin;
using Gothic.Core.Services.Caches;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.Marvin
{
    /// <summary>
    /// Marvin properties (MarvinPropertyHeader, MarvinProperty of bool, int, float) as rows of label + toggle or
    /// slider under a content RectTransform (anchored top left). Used by the Inspector tab and the Dev tab's stats.
    /// </summary>
    public class MarvinPropertyListView
    {
        private const int _propertyHeight = 15;
        private const int _propertyMarginBottom = 10;
        private const int _propertyLabelWidth = 300;

        private readonly RectTransform _content;
        private readonly ResourceCacheService _resourceCacheService;
        private readonly MarvinHoverHaptics _hoverHaptics;
        private readonly List<Action> _refreshers = new();

        public MarvinPropertyListView(RectTransform content, ResourceCacheService resourceCacheService,
            MarvinHoverHaptics hoverHaptics)
        {
            _content = content;
            _resourceCacheService = resourceCacheService;
            _hoverHaptics = hoverHaptics;
        }

        /// <summary>
        /// Replaces the rows. Returns the height they take.
        /// </summary>
        public float Show(IReadOnlyList<object> properties)
        {
            Clear();

            var rootMargin = new GameObject("Margin");
            rootMargin.SetParent(_content.gameObject);
            // left: 50% of text move to right + one empty entry. top: one empty entry space.
            rootMargin.transform.localPosition =
                new Vector2(_propertyLabelWidth / 2f + _propertyHeight, -_propertyHeight);
            rootMargin.transform.localRotation = Quaternion.identity;
            rootMargin.transform.localScale = Vector3.one;
            float y = 0;

            for (var i = 0; i < properties.Count; i++)
            {
                var property = properties[i];
                var newElement = new GameObject();
                newElement.SetParent(rootMargin);
                newElement.transform.localScale = Vector3.one;

                y = -(_propertyHeight / 2f) - _propertyHeight * i - _propertyMarginBottom * i;

                switch (property)
                {
                    case MarvinPropertyHeader header:
                        newElement.name = header.Name;
                        var headerGo = CreateField(header, newElement, y);
                        headerGo.GetComponentInChildren<TMP_Text>().fontStyle =
                            FontStyles.Underline | FontStyles.UpperCase;
                        break;
                    case MarvinProperty<bool> boolProperty:
                        newElement.name = boolProperty.Name;
                        CreateField(boolProperty, newElement, y);
                        break;
                    case MarvinProperty<int> intProperty:
                        newElement.name = intProperty.Name;
                        CreateField(intProperty, newElement, y);
                        break;
                    case MarvinProperty<float> floatProperty:
                        newElement.name = floatProperty.Name;
                        CreateField(floatProperty, newElement, y);
                        break;
                    default:
                        Logger.LogWarning($"Unhandled MarvinSelection property type: {property.GetType()}",
                            LogCat.Debug);
                        break;
                }
            }

            _hoverHaptics?.AddTo(rootMargin);
            // + 2.5 * _propertyHeight -> Grant more space at the bottom to ensure we can read all properties.
            return Mathf.Abs(y) + 2.5f * _propertyHeight;
        }

        public void Clear()
        {
            _refreshers.Clear();
            for (var i = _content.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(_content.GetChild(i).gameObject);
        }

        /// <summary>
        /// Shows the current values (a setter can change other values: a level-up raises the maximum hit points)
        /// without calling the setters.
        /// </summary>
        public void RefreshValues()
        {
            foreach (var refresh in _refreshers)
                refresh();
        }

        private GameObject CreateField(MarvinPropertyHeader header, GameObject rootGo, float y)
        {
            var headerGo = _resourceCacheService.TryGetPrefabObject(PrefabType.UiDebugText, parent: rootGo);
            headerGo.GetComponentInChildren<TMP_Text>().text = header.Name;

            var headerTransform = headerGo!.GetComponent<RectTransform>();
            headerTransform.anchorMin = new Vector2(0, 1);
            headerTransform.anchorMax = new Vector2(0, 1);
            headerTransform.localPosition = new Vector2(0, y);
            headerTransform.sizeDelta = new Vector2(_propertyLabelWidth, _propertyHeight);

            return headerGo;
        }

        private GameObject CreateField(MarvinProperty<bool> boolProperty, GameObject rootGo, float y)
        {
            var labelGo = CreateField(new MarvinPropertyHeader(boolProperty.Name), rootGo, y);

            var toggleGo = _resourceCacheService.TryGetPrefabObject(PrefabType.UiDebugToggle, parent: rootGo);

            var toggleTransform = toggleGo!.GetComponent<RectTransform>();
            toggleTransform.anchorMin = new Vector2(0, 1);
            toggleTransform.anchorMax = new Vector2(0, 1);
            toggleTransform.localPosition = new Vector2(labelGo.GetComponent<RectTransform>().sizeDelta.x, y);
            toggleTransform.sizeDelta = new Vector2(_propertyLabelWidth, _propertyHeight);

            var toggleComp = toggleGo.GetComponentInChildren<Toggle>();
            toggleComp.isOn = boolProperty.Getter();
            toggleComp.onValueChanged.AddListener(value => boolProperty.Setter(value));
            _refreshers.Add(() => toggleComp.SetIsOnWithoutNotify(boolProperty.Getter()));

            return toggleGo;
        }

        private GameObject CreateField(MarvinProperty<int> intProperty, GameObject rootGo, float y)
        {
            var marvinLabel = new MarvinProperty<float>(intProperty.Name, () => intProperty.Getter(),
                value => intProperty.Setter((int)value), intProperty.MinValue, intProperty.MaxValue);
            var sliderGo = CreateField(marvinLabel, rootGo, y);

            // The only difference to float handling!
            sliderGo.GetComponentInChildren<Slider>().wholeNumbers = true;

            return sliderGo;
        }

        private GameObject CreateField(MarvinProperty<float> floatProperty, GameObject rootGo, float y)
        {
            // Label + (InitialValue -> Remove trailing zeroes but show up to 3 fraction elements)
            var labelGo = CreateField(
                new MarvinPropertyHeader($"{floatProperty.Name} ({floatProperty.Getter():0.###})"), rootGo, y);
            var labelWidth = labelGo.GetComponent<RectTransform>().sizeDelta.x;

            // Slider
            var sliderGo = _resourceCacheService.TryGetPrefabObject(PrefabType.UiDebugSlider, parent: rootGo);

            var sliderTransform = sliderGo!.GetComponent<RectTransform>();
            sliderTransform.anchorMin = new Vector2(0, 1);
            sliderTransform.anchorMax = new Vector2(0, 1);
            sliderTransform.localPosition = new Vector2(labelWidth, y);
            sliderTransform.sizeDelta = new Vector2(_propertyLabelWidth, _propertyHeight);

            // A value beyond the range would be clamped - and written back.
            var sliderComp = sliderGo.GetComponentInChildren<Slider>();
            var startValue = floatProperty.Getter();
            sliderComp.minValue = Mathf.Min(floatProperty.MinValue, startValue);
            sliderComp.maxValue = Mathf.Max(floatProperty.MaxValue, startValue);

            sliderComp.wholeNumbers = false;

            // Current Slider value
            var valueGo = CreateField(new MarvinPropertyHeader(string.Empty), rootGo, y);
            var valueText = valueGo.GetComponentInChildren<TMP_Text>();
            // Align right of Slider
            valueGo.transform.localPosition = new Vector2(labelWidth + _propertyLabelWidth + _propertyMarginBottom, y);

            sliderComp.onValueChanged.AddListener(value =>
            {
                floatProperty.Setter(value);
                valueText.text = value.ToString("0.###");
            });
            void ShowValue()
            {
                var value = floatProperty.Getter();
                sliderComp.SetValueWithoutNotify(value);
                valueText.text = value.ToString("0.###");
            }

            ShowValue();
            _refreshers.Add(ShowValue);

            return sliderGo;
        }
    }
}
