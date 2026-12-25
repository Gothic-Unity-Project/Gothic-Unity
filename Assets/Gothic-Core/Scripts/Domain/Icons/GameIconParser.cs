using Gothic.Core.Models.Icons;
using Newtonsoft.Json.Linq;

namespace Gothic.Core.Domain.Icons
{
    /// <summary>
    /// The "icon" object of a data file to a GameIcon: { "items": ["ItMiHammer", "ItMi_Hammer"], "texture": "X.TGA",
    /// "image": "Mods/X/A.jpg", "lockedImage": "Mods/X/A_locked.jpg" }. "item" (one name) and "items" (a name or a
    /// list) are both read, in that order. Images stay relative to the data file (its loader resolves them).
    /// Everything is optional. Used by the achievement definitions and the Changelog.
    /// </summary>
    public static class GameIconParser
    {
        /// <param name="token">The "icon" token. Not an object: the icon stays empty.</param>
        public static void Parse(JToken token, GameIcon icon)
        {
            if (token is not JObject json)
                return;

            icon.Texture = json.Value<string>("texture");
            icon.Image = NullIfEmpty(json.Value<string>("image"));
            icon.LockedImage = NullIfEmpty(json.Value<string>("lockedImage"));
            AddItems(json["item"], icon);
            AddItems(json["items"], icon);
        }

        private static string NullIfEmpty(string text)
        {
            return string.IsNullOrEmpty(text) ? null : text;
        }

        private static void AddItems(JToken token, GameIcon icon)
        {
            switch (token)
            {
                case JArray items:
                    foreach (var item in items)
                        AddItem(item, icon);
                    break;
                case JValue item:
                    AddItem(item, icon);
                    break;
            }
        }

        private static void AddItem(JToken token, GameIcon icon)
        {
            var name = token.Type == JTokenType.String ? token.Value<string>() : null;
            if (!string.IsNullOrEmpty(name))
                icon.Items.Add(name);
        }
    }
}
