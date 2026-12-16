using Gothic.Core.Extensions;
using Gothic.Core.Services.Caches;
using UnityEngine;
using UnityEngine.UI;

namespace Gothic.Core.Adapters.UI.Icons
{
    /// <summary>
    /// One rule for an icon drawn from the player's installation (achievement toast and page line, Chronicle
    /// categories): the item's picture first, then the texture, else the placeholder. It only draws what it's given -
    /// which item or texture is the caller's (service's) decision. Item pictures are drawn upright, Gothic textures
    /// need the flip.
    /// </summary>
    public static class GameIconView
    {
        /// <param name="placeholder">Optional: shown when there is no picture.</param>
        /// <returns>False: a texture was named but isn't in the installation (the caller logs it).</returns>
        public static bool Show(RawImage image, GameObject placeholder, string item, string texture,
            ItemIconService itemIconService, TextureCacheService textureCacheService)
        {
            Texture icon = itemIconService.TryGetIcon(item);
            var isGothicTexture = icon == null && !string.IsNullOrEmpty(texture);
            if (isGothicTexture)
                icon = textureCacheService.TryGetTexture(texture);

            image.texture = icon;
            image.SetUpright(isGothicTexture);
            image.gameObject.SetActive(icon != null);
            if (placeholder != null)
                placeholder.SetActive(icon == null);
            return !isGothicTexture || icon != null;
        }
    }
}
