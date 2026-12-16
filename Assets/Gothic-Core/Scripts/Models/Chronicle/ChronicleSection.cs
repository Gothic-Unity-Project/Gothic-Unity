using System.Collections.Generic;
using Gothic.Core.Models.Localization;

namespace Gothic.Core.Models.Chronicle
{
    /// <summary>
    /// The entries of one category in a release.
    /// </summary>
    public class ChronicleSection
    {
        public ChronicleCategory Category;
        public readonly List<LocalizedText> Entries = new();
    }
}
