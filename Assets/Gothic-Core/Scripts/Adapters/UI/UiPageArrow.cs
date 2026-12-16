using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Adapters.UI
{
    /// <summary>
    /// One of Gothic's page arrows (O.TGA, U.TGA, as in the game menus: AbstractMenu.CreatePageArrow) in the
    /// top/bottom right corner of a list, for pages built from prefabs (achievements, Chronicle). A UI picture, not
    /// the menus' MeshRenderer button (UiButtonTextured): the VR help panel's background is a UI picture too, and the
    /// on-top pass (VRUiOnTop) draws meshes before it. Create it before the page's first show, so the on-top pass
    /// includes it. Where Gothic's arrows aren't loaded yet (game profile menu: no game chosen), a drawn triangle in
    /// Gothic's menu gold stands in.
    /// </summary>
    public static class UiPageArrow
    {
        private const int _drawnArrowSize = 64;
        private static readonly Color _drawnArrowColor = new(1f, 0.85f, 0.55f, 1f);
        private static Texture2D _drawnArrowUp;
        private static Texture2D _drawnArrowDown;

        /// <param name="texture">Gothic's arrow (TextureService.ArrowUpMaterial/ArrowDownMaterial) or a fallback.
        /// None: a drawn triangle.</param>
        /// <param name="isGothicTexture">Gothic textures are drawn flipped (SetUpright).</param>
        /// <param name="size">Width and height (Canvas units).</param>
        /// <param name="margin">Distance from the parent's right and top/bottom edge (Canvas units).</param>
        public static GameObject Create(RectTransform parent, string arrowName, Texture texture, bool isGothicTexture,
            bool isTop, float size, float margin, UnityAction onClick, LogCat logCat)
        {
            var go = new GameObject(arrowName, typeof(RectTransform), typeof(RawImage), typeof(Button))
            {
                layer = parent.gameObject.layer
            };
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            var corner = new Vector2(1f, isTop ? 1f : 0f);
            rect.anchorMin = corner;
            rect.anchorMax = corner;
            rect.pivot = corner;
            rect.sizeDelta = new Vector2(size, size);
            rect.anchoredPosition = new Vector2(-margin, isTop ? -margin : margin);

            var image = go.GetComponent<RawImage>();
            if (texture == null)
            {
                Logger.Log($"[UiPageArrow] No Gothic picture for {arrowName} yet: a drawn arrow.", logCat);
                texture = GetDrawnArrow(isTop);
                isGothicTexture = false;
            }

            image.texture = texture;
            image.SetUpright(isGothicTexture);

            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(onClick);

            return go;
        }

        /// <summary>
        /// A filled triangle, drawn once per direction and kept for the session.
        /// </summary>
        private static Texture2D GetDrawnArrow(bool isTop)
        {
            if (isTop && _drawnArrowUp != null)
                return _drawnArrowUp;
            if (!isTop && _drawnArrowDown != null)
                return _drawnArrowDown;

            var texture = new Texture2D(_drawnArrowSize, _drawnArrowSize, TextureFormat.RGBA32, false)
            {
                name = isTop ? "DrawnArrowUp" : "DrawnArrowDown",
                wrapMode = TextureWrapMode.Clamp
            };
            var pixels = new Color32[_drawnArrowSize * _drawnArrowSize];
            var last = _drawnArrowSize - 1f;
            for (var y = 0; y < _drawnArrowSize; y++)
            {
                // Row 0 is the bottom. The tip is at the top for "up", at the bottom for "down".
                var fromTip = isTop ? (last - y) / last : y / last;
                var halfWidth = 0.5f * fromTip;
                for (var x = 0; x < _drawnArrowSize; x++)
                {
                    var fromCenter = Mathf.Abs(x / last - 0.5f);
                    // One pixel of soft edge against jaggies.
                    var alpha = Mathf.Clamp01((halfWidth - fromCenter) * last + 0.5f);
                    var color = _drawnArrowColor;
                    color.a = alpha;
                    pixels[y * _drawnArrowSize + x] = color;
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, true);

            if (isTop)
                _drawnArrowUp = texture;
            else
                _drawnArrowDown = texture;
            return texture;
        }
    }
}
