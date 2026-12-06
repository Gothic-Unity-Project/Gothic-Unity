using System;
using System.IO;
using Gothic.Core.Const;
using Gothic.Core.Domain.Files;
using Gothic.Core.Logging;
using Gothic.Core.Models.Chronicle;
using Newtonsoft.Json;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Chronicle
{
    /// <summary>
    /// The player file &lt;persistentDataPath&gt;/Chronicle.json (which release was opened last), plain JSON, the same
    /// for every game and mod, not in save games. A missing file: nothing seen. An unreadable one is kept as
    /// &lt;name&gt;.unreadable and nothing is seen. Holds the seen rule: a release is unseen while the newest id of
    /// the file isn't the stored one; opening the page marks the newest, paging back changes nothing.
    /// </summary>
    public class ChronicleSeenDomain
    {
        private static string FilePath => Path.Combine(Application.persistentDataPath,
            Constants.Chronicle.SeenFileName);


        public ChronicleSeenData Load()
        {
            var path = FilePath;
            if (!File.Exists(path))
                return new ChronicleSeenData();

            try
            {
                return JsonConvert.DeserializeObject<ChronicleSeenData>(File.ReadAllText(path)) ??
                       new ChronicleSeenData();
            }
            catch (Exception e)
            {
                var keptPath = path + ".unreadable";
                Logger.LogWarning($"[Chronicle] {path} can't be read ({e.Message}). It's kept as {keptPath}.",
                    LogCat.Chronicle);
                PlayerFileWriter.KeepAside(path, keptPath, LogCat.Chronicle);
                return new ChronicleSeenData();
            }
        }

        /// <param name="newestReleaseId">The newest release of the file, null when it has none.</param>
        public bool IsUnseen(ChronicleSeenData data, string newestReleaseId)
        {
            return !string.IsNullOrEmpty(newestReleaseId) && newestReleaseId != data.LastSeenReleaseId;
        }

        /// <returns>True if it changed (needs writing).</returns>
        public bool MarkSeen(ChronicleSeenData data, string newestReleaseId)
        {
            if (!IsUnseen(data, newestReleaseId))
                return false;

            data.LastSeenReleaseId = newestReleaseId;
            return true;
        }

        /// <summary>
        /// Written at once: only when the page opens on a release not seen yet.
        /// </summary>
        public void Save(ChronicleSeenData data)
        {
            PlayerFileWriter.WriteAtomically(FilePath, JsonConvert.SerializeObject(data, Formatting.Indented),
                LogCat.Chronicle);
        }
    }
}
