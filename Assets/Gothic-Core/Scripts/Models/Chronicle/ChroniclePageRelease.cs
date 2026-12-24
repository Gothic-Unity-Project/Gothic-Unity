using System.Collections.Generic;

namespace Gothic.Core.Models.Chronicle
{
    /// <summary>
    /// A release as the page shows it: texts in the current language, icons resolved for the running game.
    /// Built by ChronicleService.GetReleases().
    /// </summary>
    public class ChroniclePageRelease
    {
        public string Id;
        public string Date;
        public string Title;
        public readonly List<ChroniclePageSection> Sections = new();
    }
}
