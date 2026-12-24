using System;
using System.IO;
using Gothic.Core.Const;
using Gothic.Core.Domain.Files;
using Gothic.Core.Logging;
using Gothic.Core.Models.Changelog;
using Newtonsoft.Json;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Changelog
{
    /// <summary>
    /// The player file &lt;persistentDataPath&gt;/Changelog.json (which release was opened last), plain JSON, the same
    /// for every game and mod, not in save games. A missing file: nothing seen. An unreadable one is kept as
    /// &lt;name&gt;.unreadable and nothing is seen. Holds the seen rule: a release is unseen while the newest id of
    /// the file isn't the stored one; opening the page marks the newest, paging back changes nothing.
    /// </summary>
    public class ChangelogSeenDomain
    {
        private static string FilePath => Path.Combine(Application.persistentDataPath,
            Constants.Changelog.SeenFileName);


        public ChangelogSeenData Load()
        {
            var path = FilePath;
            if (!File.Exists(path))
                return new ChangelogSeenData();

            try
            {
                return JsonConvert.DeserializeObject<ChangelogSeenData>(File.ReadAllText(path)) ??
                       new ChangelogSeenData();
            }
            catch (Exception e)
            {
                var keptPath = path + ".unreadable";
                Logger.LogWarning($"[Changelog] {path} can't be read ({e.Message}). It's kept as {keptPath}.",
                    LogCat.Changelog);
                PlayerFileWriter.KeepAside(path, keptPath, LogCat.Changelog);
                return new ChangelogSeenData();
            }
        }

        /// <param name="newestReleaseId">The newest release of the file, null when it has none.</param>
        public bool IsUnseen(ChangelogSeenData data, string newestReleaseId)
        {
            return !string.IsNullOrEmpty(newestReleaseId) && newestReleaseId != data.LastSeenReleaseId;
        }

        /// <returns>True if it changed (needs writing).</returns>
        public bool MarkSeen(ChangelogSeenData data, string newestReleaseId)
        {
            if (!IsUnseen(data, newestReleaseId))
                return false;

            data.LastSeenReleaseId = newestReleaseId;
            return true;
        }

        /// <summary>
        /// Written at once: only when the page opens on a release not seen yet.
        /// </summary>
        public void Save(ChangelogSeenData data)
        {
            PlayerFileWriter.WriteAtomically(FilePath, JsonConvert.SerializeObject(data, Formatting.Indented),
                LogCat.Changelog);
        }
    }
}
