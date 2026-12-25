using System.Collections.Generic;
using Gothic.Core.Domain.Files;
using Gothic.Core.Logging;
using JetBrains.Annotations;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Services.Caches
{
    /// <summary>
    /// Picture files (PNG/JPG) shipped next to a data file, e.g. a mod team's own achievement icons
    /// (StreamingAssets/Achievements/Mods/...). Loaded on request (the shown page's lines, a toast), once per file for
    /// the whole session; the pixels stay on the GPU only (not readable). A file that can't be read is remembered as
    /// missing and logged once.
    /// </summary>
    public class ImageFileCacheService
    {
        // null value: tried, but the file is missing or isn't a picture.
        private readonly Dictionary<string, Texture2D> _images = new();


        /// <param name="path">Full path (StreamingAssets or a mod folder).</param>
        [CanBeNull]
        public Texture2D TryGetImage(string path)
        {
            if (string.IsNullOrEmpty(path))
                return null;

            if (_images.TryGetValue(path, out var cached))
                return cached;

            var image = Load(path);
            _images[path] = image;
            return image;
        }

        private static Texture2D Load(string path)
        {
            var bytes = StreamingAssetReader.ReadBytes(path);
            if (bytes == null)
            {
                Logger.LogWarning($"[ImageFileCache] Picture {path} is missing or can't be read.", LogCat.Misc);
                return null;
            }

            var image = new Texture2D(2, 2, TextureFormat.RGBA32, false)
            {
                name = System.IO.Path.GetFileNameWithoutExtension(path),
                wrapMode = TextureWrapMode.Clamp
            };
            if (image.LoadImage(bytes, true))
                return image;

            Logger.LogWarning($"[ImageFileCache] {path} isn't a PNG or JPG picture.", LogCat.Misc);
            Object.Destroy(image);
            return null;
        }
    }
}
