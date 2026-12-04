using System;
using Gothic.Core.Models.Localization;
using Newtonsoft.Json.Linq;

namespace Gothic.Core.Domain.Localization
{
    /// <summary>
    /// A language map of a data file ({ "en": "...", "de": "..." }) to a LocalizedText. Language codes are stored
    /// lower case. Used by the achievement definitions and the Chronicle.
    /// </summary>
    public static class LocalizedTextParser
    {
        /// <param name="name">What the text is ("title"), named in the error.</param>
        /// <exception cref="FormatException">The token isn't an object.</exception>
        public static LocalizedText Parse(JToken token, string name = "text")
        {
            var text = new LocalizedText();
            Parse(token, text, name);
            return text;
        }

        /// <summary>
        /// Fills an existing text.
        /// </summary>
        /// <param name="name">What the text is ("title"), named in the error.</param>
        /// <exception cref="FormatException">The token isn't an object.</exception>
        public static void Parse(JToken token, LocalizedText text, string name = "text")
        {
            if (token is not JObject translations)
                throw new FormatException($"the {name} is missing");

            foreach (var property in translations.Properties())
                text.Translations[property.Name.ToLowerInvariant()] = property.Value.Value<string>() ?? string.Empty;
        }
    }
}
