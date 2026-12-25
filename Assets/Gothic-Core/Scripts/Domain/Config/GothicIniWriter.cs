using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Gothic.Core.Logging;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Config
{
    public class GothicIniWriter
    {
        // Latin-1 maps every byte to one char and back: bytes we don't understand (ANSI umlauts, UTF-8) stay as they were.
        private const int _byteTransparentCodePage = 28591;
        // A UTF-8 byte order mark as Latin-1 reads it.
        private const string _utf8BomAsLatin1 = "\u00EF\u00BB\u00BF";

        private string _iniFilePath;

        public GothicIniWriter(string iniFilePath)
        {
            _iniFilePath = iniFilePath;
        }

        /// <summary>
        /// A failed write is logged, never thrown: the menus keep working and the value stays active for this session.
        /// isCreateAllowed: a missing section or key is created (a mod's scripts' own settings), otherwise only our VR
        /// sections may create theirs.
        /// </summary>
        public void WriteSetting(string section, string key, string value, bool isCreateAllowed = false)
        {
            // Mods (MEM_SetGothOpt) hand us any string: a line break or a bracket would break the file's structure.
            if (string.IsNullOrWhiteSpace(section) || string.IsNullOrWhiteSpace(key) ||
                section.IndexOfAny(new[] { '[', ']', '\r', '\n' }) >= 0 ||
                key.IndexOfAny(new[] { '=', '[', ']', ';', '\r', '\n' }) >= 0)
            {
                Logger.LogWarning($"Couldn't write setting [{section}]{key}: invalid section or key.", LogCat.Misc);
                return;
            }
            value = (value ?? string.Empty).Replace("\r", string.Empty).Replace("\n", " ");

            try
            {
                // Linux and Android are case-sensitive (e.g. Wine/Proton writes GOTHIC.INI). Like IniLoader,
                // write into the file that exists, whatever its casing.
                var iniFilePath = IniLoader.FindFileCaseInsensitive(_iniFilePath);
                if (iniFilePath == null)
                {
                    Logger.LogError($"Couldn't write setting [{section}]{key}: {_iniFilePath} doesn't exist.",
                        LogCat.Misc);
                    return;
                }

                TryCreateIniBackup(iniFilePath);
                WriteSetting(iniFilePath, section, key, value, isCreateAllowed || IsGothicUnitySetting(section));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Logger.LogError($"Couldn't write setting [{section}]{key} to {_iniFilePath}: {e.Message}", LogCat.Misc);
            }
        }

        /// <summary>
        /// Check if an Gothic Unity backup file already exists before saving Gothic.ini for the first time.
        /// If not, create backup now.
        /// </summary>
        private void TryCreateIniBackup(string iniFilePath)
        {
            // aka $GOTHICPATH\system\Gothic.ini.Gothic.Unity.bak - any casing counts, the first backup is the original.
            var backupPath = iniFilePath + ".Gothic.Unity.bak";
            if (IniLoader.FindFileCaseInsensitive(backupPath) == null)
                File.Copy(iniFilePath, backupPath);
        }

        private static bool IsGothicUnitySetting(string section)
        {
            return section.Contains("VR");
        }

        /// <summary>
        /// Like the original engine (zCOption), a key that doesn't exist yet is created: mods write their own options
        /// (e.g. [AST] bMainDiff of New Balance) and read them back after a restart. The file keeps its line endings,
        /// its bytes and all other lines.
        /// </summary>
        private static void WriteSetting(string iniFilePath, string section, string key, string value,
            bool isGothicUnitySetting)
        {
            var encoding = Encoding.GetEncoding(_byteTransparentCodePage);
            var text = File.ReadAllText(iniFilePath, encoding);
            var newLine = text.Contains("\r\n") ? "\r\n" : "\n";
            var isEndingWithNewLine = text.EndsWith("\n");

            var lines = text.Length == 0
                ? new List<string>()
                : text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None).ToList();
            if (isEndingWithNewLine)
                lines.RemoveAt(lines.Count - 1);

            if (WriteSettingInSection(lines, section, key, value, isGothicUnitySetting))
                Logger.Log($"Gothic.ini: created [{section}] {key}={value}", LogCat.Misc);

            File.WriteAllText(iniFilePath, string.Join(newLine, lines) + (isEndingWithNewLine ? newLine : ""),
                encoding);
        }

        /// <summary>
        /// A key goes to the end of its own section, a missing section to the end of the file. Appending a key to the
        /// end of the file put it into the last section, where it wasn't found the next time: every change added
        /// another line (marvinPanel 20 times), and the loader takes the last value of a key in the whole file.
        /// Duplicates in the own section are removed, and for our VR settings also stray copies in other VR sections
        /// (from that bug). Comment lines (;) are never touched.
        /// </summary>
        /// <returns>True if the key didn't exist and was created.</returns>
        private static bool WriteSettingInSection(List<string> lines, string section, string key, string value,
            bool isGothicUnitySetting)
        {
            var currentSection = string.Empty;
            var insertAt = -1;
            var isKeyWritten = false;
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i].Trim();
                if (i == 0 && line.StartsWith(_utf8BomAsLatin1, StringComparison.Ordinal))
                    line = line.Substring(_utf8BomAsLatin1.Length).Trim();
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    currentSection = line.Substring(1, line.Length - 2);
                    // An empty own section gets the key right below its header.
                    if (currentSection.Equals(section, StringComparison.OrdinalIgnoreCase))
                        insertAt = i + 1;
                    continue;
                }

                var isOwnSection = currentSection.Equals(section, StringComparison.OrdinalIgnoreCase);
                if (isOwnSection && line.Length > 0)
                    insertAt = i + 1;

                if (line.StartsWith(";"))
                    continue;

                var separator = line.IndexOf('=');
                if (separator <= 0 ||
                    !line.Substring(0, separator).Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (isOwnSection && !isKeyWritten)
                {
                    // Keep the key as the file spells it, and any indentation.
                    lines[i] = lines[i].Substring(0, lines[i].IndexOf('=') + 1) + value;
                    isKeyWritten = true;
                }
                else if (isOwnSection || (isGothicUnitySetting && currentSection.Contains("VR")))
                {
                    lines.RemoveAt(i);
                    if (insertAt > i)
                        insertAt--;
                    i--;
                }
            }

            if (isKeyWritten)
                return false;

            if (insertAt < 0)
            {
                lines.Add($"[{section}]");
                lines.Add($"{key}={value}");
                return true;
            }
            lines.Insert(insertAt, $"{key}={value}");
            return true;
        }
    }
}
