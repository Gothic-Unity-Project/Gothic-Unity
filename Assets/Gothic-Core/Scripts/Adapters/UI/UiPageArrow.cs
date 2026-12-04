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
    /// includes it.
    /// </summary>
    public static class UiPageArrow
    {
        /// <param name="texture">Gothic's arrow (TextureService.ArrowUpMaterial/ArrowDownMaterial) or a fallback.
        /// None: a plain square (still clickable), with a warning.</param>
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
            image.texture = texture;
            image.SetUpright(isGothicTexture);
            if (image.texture == null)
                Logger.LogWarning($"[UiPageArrow] No picture for {arrowName}.", logCat);

            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(onClick);

            return go;
        }
    }
}
