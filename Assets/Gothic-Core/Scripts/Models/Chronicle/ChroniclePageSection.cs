using System.Collections.Generic;

namespace Gothic.Core.Models.Chronicle
{
    /// <summary>
    /// A section as the page shows it. IconItem / IconTexture: null when there is nothing to draw (no game loaded, or
    /// neither exists in the installation).
    /// </summary>
    public class ChroniclePageSection
    {
        public string CategoryId;
        public string Title;
        public string Subtitle;
        public string IconItem;
        public string IconTexture;
        public readonly List<string> Entries = new();
    }
}
