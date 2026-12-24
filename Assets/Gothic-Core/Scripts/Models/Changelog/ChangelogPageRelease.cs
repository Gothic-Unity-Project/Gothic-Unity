using System.Collections.Generic;

namespace Gothic.Core.Models.Changelog
{
    /// <summary>
    /// A release as the page shows it: texts in the current language, icons resolved for the running game.
    /// Built by ChangelogService.GetReleases().
    /// </summary>
    public class ChangelogPageRelease
    {
        public string Id;
        public string Date;
        public string Title;
        public readonly List<ChangelogPageSection> Sections = new();
    }
}
