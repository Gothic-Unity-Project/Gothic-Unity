using System.Collections.Generic;
using Gothic.Core.Models.Localization;

namespace Gothic.Core.Models.Changelog
{
    /// <summary>
    /// The entries of one category in a release.
    /// </summary>
    public class ChangelogSection
    {
        public ChangelogCategory Category;
        public readonly List<LocalizedText> Entries = new();
    }
}
