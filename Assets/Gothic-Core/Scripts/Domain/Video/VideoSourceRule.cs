using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Gothic.Core.Extensions;

namespace Gothic.Core.Domain.Video
{
    /// <summary>
    /// Where a video comes from, stateless: the _work/Data/Video folder on disk first, then the mounted archives (mods
    /// like The Chronicles of Myrtana 2.0, a Gothic 2 mod, ship their videos only inside a .mod archive). An archive
    /// video is played from a copy extracted once to a cache folder; a marker file next to the copy says which archive
    /// state it was taken from.
    /// </summary>
    public static class VideoSourceRule
    {
        public const string BinkExtension = ".bik";
        public const string MarkerExtension = ".source";

        /// <summary>
        /// The disk path of the video a script asks for (name with or without extension), null if not on disk.
        /// </summary>
        public static string FindDiskPath(string fileName, IEnumerable<string> diskPaths)
        {
            var name = Path.GetFileNameWithoutExtension(fileName);
            return diskPaths.FirstOrDefault(i => Path.GetFileNameWithoutExtension(i).EqualsIgnoreCase(name));
        }

        /// <summary>
        /// The archive entry (file name) of the video a script asks for, null if no archive has it.
        /// </summary>
        public static string FindArchiveEntry(string fileName, IEnumerable<string> archiveNames)
        {
            var name = Path.GetFileNameWithoutExtension(fileName);
            return archiveNames.FirstOrDefault(i => Path.GetFileNameWithoutExtension(i).EqualsIgnoreCase(name));
        }

        /// <summary>
        /// The Bink videos of the archives that aren't on disk too - the disk one wins.
        /// </summary>
        public static List<string> ArchiveOnlyVideos(IEnumerable<string> archiveNames, IReadOnlyList<string> diskPaths)
        {
            return archiveNames
                .Where(i => Path.GetExtension(i).EqualsIgnoreCase(BinkExtension))
                .Where(i => FindDiskPath(i, diskPaths) == null)
                .Distinct(System.StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>
        /// Marker content of an extracted copy: its length and the timestamp of the archive entry it came from.
        /// </summary>
        public static string CreateMarker(long length, long sourceTimestamp)
        {
            return $"{length.ToString(CultureInfo.InvariantCulture)};" +
                   $"{sourceTimestamp.ToString(CultureInfo.InvariantCulture)}";
        }

        /// <summary>
        /// True if the cached copy is complete (same length as written) and taken from the same archive entry (same
        /// timestamp - a rebuilt archive gets a new one). cachedLength is null when there is no copy.
        /// </summary>
        public static bool IsCachedCopyCurrent(long? cachedLength, string marker, long sourceTimestamp)
        {
            if (cachedLength == null || cachedLength <= 0 || string.IsNullOrEmpty(marker))
                return false;

            var parts = marker.Trim().Split(';');
            if (parts.Length != 2
                || !long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var length)
                || !long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var timestamp))
                return false;

            return length == cachedLength && timestamp == sourceTimestamp;
        }
    }
}
