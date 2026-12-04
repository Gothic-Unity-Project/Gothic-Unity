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
    /// &lt;name&gt;.unreadable and nothing is seen.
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
