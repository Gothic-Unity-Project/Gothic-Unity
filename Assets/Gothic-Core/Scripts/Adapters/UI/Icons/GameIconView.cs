using Gothic.Core.Extensions;
using Gothic.Core.Services.Caches;
using UnityEngine;
using UnityEngine.UI;

namespace Gothic.Core.Adapters.UI.Icons
{
    /// <summary>
    /// One rule for an icon (achievement toast and page line, Changelog categories): a picture file shipped with a
    /// data file first (e.g. a mod team's icons), then the item's picture, then the texture of the installation, else
    /// the placeholder. It only draws what it's given - which picture, item or texture is the caller's (service's)
    /// decision. Picture files and item pictures are drawn upright, Gothic textures need the flip.
    /// </summary>
    public static class GameIconView
    {
        /// <param name="placeholder">Optional: shown when there is no picture.</param>
        /// <param name="imageFile">Optional: full path of a picture file (ImageFileCacheService logs a missing one).
        /// </param>
        /// <returns>False: a texture was named but isn't in the installation (the caller logs it).</returns>
        public static bool Show(RawImage image, GameObject placeholder, string item, string texture,
            ItemIconService itemIconService, TextureCacheService textureCacheService, string imageFile = null,
            ImageFileCacheService imageFileCacheService = null)
        {
            Texture icon = imageFileCacheService?.TryGetImage(imageFile);
            if (icon == null)
                icon = itemIconService.TryGetIcon(item);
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
