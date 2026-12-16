using System.Collections.Generic;
using System.IO;
using Gothic.Core.Const;
using Gothic.Core.Domain.Files;
using Gothic.Core.Logging;
using Gothic.Core.Models.Chronicle;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Chronicle
{
    /// <summary>
    /// Reads StreamingAssets/Chronicle/chronicle.json (also inside the Android APK) and parses it (ChronicleParser).
    /// Once per session, while loading.
    /// </summary>
    public class ChronicleFileDomain
    {
        /// <summary>
        /// A missing or unreadable file is an empty Chronicle (warning). Parts that don't parse are skipped, each
        /// with a warning.
        /// </summary>
        public ChronicleData Load()
        {
            var path = Path.Combine(Application.streamingAssetsPath, Constants.Chronicle.FolderName,
                Constants.Chronicle.FileName);
            var text = StreamingAssetReader.ReadText(path);
            if (text == null)
            {
                Logger.LogWarning($"[Chronicle] {path} is missing or can't be read: no Chronicle.", LogCat.Chronicle);
                return new ChronicleData();
            }

            var errors = new List<string>();
            var data = ChronicleParser.Parse(text, errors);
            foreach (var error in errors)
                Logger.LogWarning($"[Chronicle] Skipped: {error}", LogCat.Chronicle);

            return data;
        }
    }
}
