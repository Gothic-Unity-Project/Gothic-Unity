using Gothic.Core.Models.Icons;
using Gothic.Core.Models.Localization;

namespace Gothic.Core.Models.Chronicle
{
    /// <summary>
    /// A kind of entries ("new", "improved", "fixed", ...) with its Gothic name, a subtitle and an icon.
    /// </summary>
    public class ChronicleCategory
    {
        public string Id;
        public readonly LocalizedText Title = new();
        public readonly LocalizedText Subtitle = new();
        public readonly GameIcon Icon = new();
    }
}
