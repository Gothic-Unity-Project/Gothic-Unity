using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Gothic.Core.Adapters.UI
{
    /// <summary>
    /// Brightens a menu slider (bar and handle) while a pointer is on it, like UIEvents does with the font of
    /// clickable items. Each slider has its own materials, so only this one lights up.
    /// </summary>
    public class SliderHighlight : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        private const float _brightness = 2.5f;

        // Both hands can point at the same slider.
        private readonly HashSet<int> _pointers = new();

        private Image _handle;
        private Color _handleColor;
        private MeshRenderer _bar;
        private Color _barColor;

        /// <summary>
        /// Call it once the slider has its pictures.
        /// </summary>
        public void Init()
        {
            _handle = GetComponentInChildren<Image>(true);
            _handleColor = _handle.material.color;

            // A slider without a back picture has no bar.
            _bar = GetComponentInChildren<MeshRenderer>(true);
            if (_bar != null)
                _barColor = _bar.sharedMaterial.color;

            // The bar is a mesh, which UI pointers don't hit. This invisible picture is hit in its place.
            var hitArea = gameObject.AddComponent<RawImage>();
            hitArea.color = Color.clear;
            hitArea.canvasRenderer.cullTransparentMesh = true;
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _pointers.Add(eventData.pointerId);
            SetBrightness(_brightness);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _pointers.Remove(eventData.pointerId);
            if (_pointers.Count == 0)
                SetBrightness(1f);
        }

        /// <summary>
        /// Pointer exit doesn't fire once the slider is hidden (menu closed, other page).
        /// </summary>
        private void OnDisable()
        {
            _pointers.Clear();
            SetBrightness(1f);
        }

        /// <summary>
        /// The materials are looked up each time: VR replaces them with on-top copies when the menu opens.
        /// </summary>
        private void SetBrightness(float brightness)
        {
            if (_handle != null)
                _handle.material.color = Brighten(_handleColor, brightness);
            if (_bar != null)
                _bar.sharedMaterial.color = Brighten(_barColor, brightness);
        }

        private static Color Brighten(Color color, float brightness)
        {
            return new Color(color.r * brightness, color.g * brightness, color.b * brightness, color.a);
        }
    }
}
