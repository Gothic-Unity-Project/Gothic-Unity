using System.Collections.Generic;

namespace Gothic.Core.Models.Localization
{
    /// <summary>
    /// A text in every language a data file brings ("en", "de", ...), e.g. achievements and the Chronicle.
    /// Missing language: English.
    /// </summary>
    public class LocalizedText
    {
        private const string _fallbackLanguage = "en";

        public readonly Dictionary<string, string> Translations = new();


        public string Get(string language)
        {
            if (!string.IsNullOrEmpty(language) && Translations.TryGetValue(language.ToLowerInvariant(), out var text))
                return text;

            return Translations.TryGetValue(_fallbackLanguage, out var fallback) ? fallback : string.Empty;
        }
    }
}
