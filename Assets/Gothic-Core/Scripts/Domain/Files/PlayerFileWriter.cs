using System;
using System.IO;
using Gothic.Core.Logging;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Files
{
    /// <summary>
    /// Writes a player file (persistentDataPath) so a crash or power loss never leaves half a file: the text goes to
    /// &lt;path&gt;.tmp first, which then replaces the file. Where File.Replace isn't supported (some Android file
    /// systems) the old file is moved aside, the new one moved in, and only then the old one deleted.
    /// </summary>
    public static class PlayerFileWriter
    {
        /// <returns>False: writing failed (logged as an error in the given category).</returns>
        public static bool WriteAtomically(string path, string text, LogCat logCat)
        {
            var tmpPath = path + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(tmpPath, text);
                if (File.Exists(path))
                    File.Replace(tmpPath, path, null);
                else
                    File.Move(tmpPath, path);
                return true;
            }
            catch (PlatformNotSupportedException)
            {
                return ReplaceByMoving(path, tmpPath, logCat);
            }
            catch (Exception e)
            {
                Logger.LogError($"[PlayerFileWriter] Writing {path} failed: {e.Message}", logCat);
                return false;
            }
        }

        /// <summary>
        /// An unreadable player file is kept for a bug report (copied to keptPath, then deleted) instead of being
        /// overwritten. Failing is logged as a warning.
        /// </summary>
        public static void KeepAside(string path, string keptPath, LogCat logCat)
        {
            try
            {
                File.Copy(path, keptPath, true);
                File.Delete(path);
            }
            catch (Exception e)
            {
                Logger.LogWarning($"[PlayerFileWriter] Keeping {path} as {keptPath} failed: {e.Message}", logCat);
            }
        }

        /// <summary>
        /// A failed move puts the old file back.
        /// </summary>
        private static bool ReplaceByMoving(string path, string tmpPath, LogCat logCat)
        {
            var oldPath = path + ".old";
            try
            {
                if (File.Exists(oldPath))
                    File.Delete(oldPath);
                File.Move(path, oldPath);
                try
                {
                    File.Move(tmpPath, path);
                }
                catch (Exception)
                {
                    File.Move(oldPath, path);
                    throw;
                }
            }
            catch (Exception e)
            {
                Logger.LogError($"[PlayerFileWriter] Writing {path} failed: {e.Message}", logCat);
                return false;
            }

            try
            {
                File.Delete(oldPath);
            }
            catch (Exception e)
            {
                Logger.LogWarning($"[PlayerFileWriter] Deleting {oldPath} failed: {e.Message}", logCat);
            }

            return true;
        }
    }
}
