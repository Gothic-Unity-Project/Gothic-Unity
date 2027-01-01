using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Gothic.Core.Extensions;

namespace Gothic.Core.Domain.SaveGames
{
    /// <summary>
    /// Identifies the Gothic files of a save slot: names and sizes of all *.SAV files, content of the small ones which
    /// change with every save (SAVEDAT: script state, SAVEINFO: date and play time). The worlds (up to 30 MB) aren't
    /// read. File names count in any case (Windows, Wine).
    /// </summary>
    public static class SaveSlotFingerprint
    {
        private const string _saveFileExtension = ".SAV";
        private static readonly string[] _hashedFiles = { "SAVEDAT.SAV", "SAVEINFO.SAV" };


        public static string Create(string folder)
        {
            var files = new DirectoryInfo(folder).EnumerateFiles()
                .Where(i => i.Extension.EqualsIgnoreCase(_saveFileExtension))
                .OrderBy(i => i.Name.ToUpperInvariant(), StringComparer.Ordinal)
                .ToList();

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (var file in files)
                hash.AppendData(Encoding.UTF8.GetBytes($"{file.Name.ToUpperInvariant()}:{file.Length}\n"));

            foreach (var file in files.Where(i => _hashedFiles.Any(i.Name.EqualsIgnoreCase)))
                hash.AppendData(File.ReadAllBytes(file.FullName));

            return BitConverter.ToString(hash.GetHashAndReset()).Replace("-", string.Empty);
        }
    }
}
