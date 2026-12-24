using System.Collections.Generic;
using System.IO;
using Gothic.Core.Const;
using Gothic.Core.Domain.Files;
using Gothic.Core.Logging;
using Gothic.Core.Models.Changelog;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Changelog
{
    /// <summary>
    /// Reads StreamingAssets/Changelog/changelog.json (also inside the Android APK) and parses it (ChangelogParser).
    /// Once per session, while loading.
    /// </summary>
    public class ChangelogFileDomain
    {
        /// <summary>
        /// A missing or unreadable file is an empty Changelog (warning). Parts that don't parse are skipped, each
        /// with a warning.
        /// </summary>
        public ChangelogData Load()
        {
            var path = Path.Combine(Application.streamingAssetsPath, Constants.Changelog.FolderName,
                Constants.Changelog.FileName);
            var text = StreamingAssetReader.ReadText(path);
            if (text == null)
            {
                Logger.LogWarning($"[Changelog] {path} is missing or can't be read: no Changelog.", LogCat.Changelog);
                return new ChangelogData();
            }

            var errors = new List<string>();
            var data = ChangelogParser.Parse(text, errors);
            foreach (var error in errors)
                Logger.LogWarning($"[Changelog] Skipped: {error}", LogCat.Changelog);

            return data;
        }
    }
}
