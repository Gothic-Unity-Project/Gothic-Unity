using Gothic.Core.Models.Icons;
using Newtonsoft.Json.Linq;

namespace Gothic.Core.Domain.Icons
{
    /// <summary>
    /// The "icon" object of a data file to a GameIcon: { "items": ["ItMiHammer", "ItMi_Hammer"], "texture": "X.TGA" }.
    /// "item" (one name) and "items" (a name or a list) are both read, in that order. Everything is optional. Used by
    /// the achievement definitions and the Chronicle.
    /// </summary>
    public static class GameIconParser
    {
        /// <param name="token">The "icon" token. Not an object: the icon stays empty.</param>
        public static void Parse(JToken token, GameIcon icon)
        {
            if (token is not JObject json)
                return;

            icon.Texture = json.Value<string>("texture");
            AddItems(json["item"], icon);
            AddItems(json["items"], icon);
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
