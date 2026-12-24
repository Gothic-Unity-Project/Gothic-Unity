using System.Collections.Generic;

namespace Gothic.Core.Models.Changelog
{
    /// <summary>
    /// The Changelog file (StreamingAssets/Changelog/changelog.json, Docs/changelog.md). Releases newest first.
    /// </summary>
    public class ChangelogData
    {
        public int Version;
        public readonly List<ChangelogCategory> Categories = new();
        public readonly List<ChangelogRelease> Releases = new();

        /// <summary>
        /// The newest release's id, null when there is none.
        /// </summary>
        public string NewestReleaseId => Releases.Count > 0 ? Releases[0].Id : null;
    }
}
