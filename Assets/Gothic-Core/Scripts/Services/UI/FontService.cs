using System.Reflection;
using Gothic.Core.Const;
using Gothic.Core.Logging;
using Gothic.Core.Services.Caches;
using JetBrains.Annotations;
using Reflex.Attributes;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Services.UI
{
    public class FontService
    {
        public TMP_FontAsset DefaultFont;
        public TMP_SpriteAsset DefaultSpriteAsset;
        public TMP_SpriteAsset HighlightSpriteAsset;

        [Inject] private readonly TextureCacheService _textureCacheService;
        [Inject] private readonly MultiTypeCacheService _multiTypeCacheService;
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly ResourceCacheService _resourceCacheService;

        public void Create()
        {
            DefaultSpriteAsset = TryGetFont("font_old_20_white.FNT");
            HighlightSpriteAsset = TryGetFont("font_old_20_white_hi.FNT");

            TMP_Settings.defaultSpriteAsset = DefaultSpriteAsset;
            TMP_Settings.defaultFontAsset = DefaultFont;
        }

        [CanBeNull]
        public TMP_SpriteAsset TryGetFont(string fontName)
        {
            var preparedKey = $"{_resourceCacheService.GetPreparedKey(fontName)}.fnt";
            if (_multiTypeCacheService.FontCache.TryGetValue(preparedKey, out var data))
            {
                return data;
            }

            var font = _resourceCacheService.TryGetFont(preparedKey);
            var fontTexture = _textureCacheService.TryGetTexture(preparedKey);

            if (font == null || fontTexture == null)
            {
                Logger.LogError($"[{nameof(FontService)}]: Could not find font {fontName}", LogCat.Misc);
                return null;
            }
            var spriteAsset = ScriptableObject.CreateInstance<TMP_SpriteAsset>();

            for (var i = 0; i < font.Glyphs.Count; i++)
            {
                var glyph = font.Glyphs[i];
                var x = glyph.topLeft.X * fontTexture.width;
                x = x < 0 ? 0 : x;
                var y = glyph.topLeft.Y * fontTexture.height;
                var w = glyph.width;
                var h = font.Height;
                // The cut-out from both corners (texture coordinates, like the engine): a mod's higher-resolution font
                // texture keeps the game's .fnt (The Chronicles of Myrtana 2.0, Gothic 2 mod) - its pixel sizes cut
                // only a corner of each letter there. The letter's size on screen stays the .fnt's.
                var rectWidth = Mathf.RoundToInt((glyph.bottomRight.X - glyph.topLeft.X) * fontTexture.width);
                var rectHeight = Mathf.RoundToInt((glyph.bottomRight.Y - glyph.topLeft.Y) * fontTexture.height);
                if (rectWidth <= 0 || rectHeight <= 0)
                {
                    rectWidth = w;
                    rectHeight = h;
                }

                var spriteGlyph = new TMP_SpriteGlyph
                {
                    glyphRect = new GlyphRect
                    {
                        width = rectWidth,
                        height = rectHeight,
                        x = (int)x,
                        y = (int)y
                    },
                    metrics = new GlyphMetrics
                    {
                        width = w,
                        height = -h,
                        horizontalBearingY = 0,
                        horizontalBearingX = 0,
                        horizontalAdvance = w
                    },
                    index = (uint)i,
                    sprite = null,
                    scale = -1
                };

                // Convert the glyph index (treated as a codepage-byte) to its Unicode equivalent
                var unicodeChars = _gameStateService.Encoding.GetChars(new[]{(byte)i});
                var unicodeValue = (uint)unicodeChars[0];  // Return the Unicode character's code point
                var spriteCharacter = new TMP_SpriteCharacter(unicodeValue, spriteGlyph);

                spriteAsset.spriteGlyphTable.Add(spriteGlyph);
                spriteAsset.spriteCharacterTable.Add(spriteCharacter);
            }

            spriteAsset.name = preparedKey;
            spriteAsset.material = GetDefaultSpriteMaterial(fontTexture);
            spriteAsset.spriteSheet = fontTexture;

            // Get the Type of the TMP_SpriteAsset
            var spriteAssetType = spriteAsset.GetType();

            // Get the FieldInfo of the 'm_Version' field
            var versionField = spriteAssetType.GetField("m_Version", BindingFlags.NonPublic | BindingFlags.Instance);

            versionField.SetValue(spriteAsset, "1.0.0"); // setting this as to skip "UpgradeSpriteAsset"

            spriteAsset.UpdateLookupTables();

            _multiTypeCacheService.FontCache[preparedKey] = spriteAsset;

            return spriteAsset;
        }

        /// <summary>
        /// Width in pixels of the text in Gothic's font (zCFont::GetFontX): the sum of its letters' widths from the
        /// .fnt. 0 if the font doesn't exist.
        /// </summary>
        public int GetTextWidth(string fontName, string text)
        {
            if (string.IsNullOrEmpty(text) || !TryGetFontData(fontName, out var font))
                return 0;

            var width = 0;
            foreach (var letter in _gameStateService.Encoding.GetBytes(text))
            {
                if (letter < font.Glyphs.Count)
                    width += font.Glyphs[letter].width;
            }
            return width;
        }

        /// <summary>
        /// Height in pixels of a line in Gothic's font (zCFont::GetFontY). 0 if the font doesn't exist.
        /// </summary>
        public int GetFontHeight(string fontName)
        {
            return TryGetFontData(fontName, out var font) ? (int)font.Height : 0;
        }

        private bool TryGetFontData(string fontName, out ZenKit.IFont font)
        {
            font = string.IsNullOrEmpty(fontName) ? null : _resourceCacheService.TryGetFont(fontName);
            if (font == null)
                Logger.LogWarningOnce($"FontService.Metrics.{fontName}",
                    $"[{nameof(FontService)}] No font {fontName} to measure text with - 0 px (logged once).",
                    LogCat.Ui);
            return font != null;
        }

        private Material GetDefaultSpriteMaterial(Texture2D spriteSheet = null)
        {
            ShaderUtilities.GetShaderPropertyIDs();

            // Add a new material
            var shader = Constants.ShaderTMPSprite;
            var tempMaterial = new Material(shader);
            tempMaterial.SetTexture(ShaderUtilities.ID_MainTex, spriteSheet);

            return tempMaterial;
        }
    }
}
