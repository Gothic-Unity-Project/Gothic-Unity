using System.Collections.Generic;

namespace Gothic.Core.Models.Chronicle
{
    /// <summary>
    /// The Chronicle file (StreamingAssets/Chronicle/chronicle.json, Docs/chronicle.md). Releases newest first.
    /// </summary>
    public class ChronicleData
    {
        public int Version;
        public readonly List<ChronicleCategory> Categories = new();
        public readonly List<ChronicleRelease> Releases = new();

        /// <summary>
        /// The newest release's id, null when there is none.
        /// </summary>
        public string NewestReleaseId => Releases.Count > 0 ? Releases[0].Id : null;
    }
}
