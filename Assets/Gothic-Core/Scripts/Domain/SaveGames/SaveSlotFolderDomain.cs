using System;
using System.Collections.Generic;
using System.IO;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Context;
using JetBrains.Annotations;
using Reflex.Attributes;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.SaveGames
{
    /// <summary>
    /// Where save slots live on disk: in Gothic's own folder, shared with the original game. Saves/ for the base game,
    /// saves_&lt;ini name&gt;/ for a mod started by its own game ini (like GothicStarter).
    ///
    /// We only touch savegameN folders and our own working folders next to them. Everything else in there (current/,
    /// quicksave/, Steam's cloud file, a player's own copies) belongs to others.
    /// </summary>
    public class SaveSlotFolderDomain
    {
        private const string _savesFolderName = "Saves";
        private const string _modSavesFolderPrefix = "saves_";
        private const string _slotFolderPrefix = "savegame";

        // Unmistakably ours: leftovers with these endings are moved or deleted by RecoverInterruptedSaves().
        private const string _temporarySuffix = ".gothic-unity-tmp";
        private const string _backupSuffix = ".gothic-unity-bak";

        [Inject] private readonly ContextGameVersionService _contextGameVersionService;
        [Inject] private readonly ConfigService _configService;


        /// <summary>
        /// The existing folder (any case), otherwise the path to create.
        /// </summary>
        public string SavesFolderPath => FindOrJoin(_contextGameVersionService.RootPath,
            GetSavesFolderName(_configService.EffectiveModIniFileName));

        /// <summary>
        /// GothicStarter: g2_classic.ini -> saves_g2_classic. GothicGame.ini -> Saves.
        /// </summary>
        public static string GetSavesFolderName(string gameIniFileName)
        {
            return gameIniFileName.EqualsIgnoreCase(ConfigService.VanillaGameIni)
                ? _savesFolderName
                : $"{_modSavesFolderPrefix}{Path.GetFileNameWithoutExtension(gameIniFileName)}";
        }

        /// <summary>
        /// The slot's existing folder (any case), otherwise the path to create.
        /// </summary>
        public string GetSlotPath(int slot)
        {
            return FindOrJoin(SavesFolderPath, $"{_slotFolderPrefix}{slot}");
        }

        /// <summary>
        /// A save is written here first. ReplaceSlotFolder() makes it the slot.
        /// </summary>
        public string GetTemporaryPath(string slotPath)
        {
            return slotPath + _temporarySuffix;
        }

        /// <summary>
        /// Slot numbers with a save folder (ascending).
        /// </summary>
        public SortedSet<int> GetExistingSlots()
        {
            return GetExistingSlots(SavesFolderPath);
        }

        public static SortedSet<int> GetExistingSlots(string savesFolderPath)
        {
            var slots = new SortedSet<int>();
            if (!Directory.Exists(savesFolderPath))
                return slots;

            foreach (var path in Directory.EnumerateDirectories(savesFolderPath))
            {
                if (TryGetSlot(Path.GetFileName(path), out var slot))
                    slots.Add(slot);
            }

            return slots;
        }

        /// <summary>
        /// A save interrupted between the two moves of ReplaceSlotFolder() (crash, power loss) left its backup
        /// without a slot: the old slot comes back. Half-written saves are removed.
        /// </summary>
        public void RecoverInterruptedSaves()
        {
            RecoverInterruptedSaves(SavesFolderPath);
        }

        public static void RecoverInterruptedSaves(string savesFolderPath)
        {
            if (!Directory.Exists(savesFolderPath))
                return;

            try
            {
                foreach (var backupPath in FindWorkingFolders(savesFolderPath, _backupSuffix))
                {
                    var slotPath = backupPath[..^_backupSuffix.Length];
                    if (PathExtension.FindIgnoringCase(savesFolderPath, Path.GetFileName(slotPath)) != null)
                        Directory.Delete(backupPath, true);
                    else
                    {
                        Directory.Move(backupPath, slotPath);
                        Logger.LogWarning($"[SaveGame] Restored {slotPath} from an interrupted save.", LogCat.Loading);
                    }
                }

                foreach (var temporaryPath in FindWorkingFolders(savesFolderPath, _temporarySuffix))
                    Directory.Delete(temporaryPath, true);
            }
            catch (Exception e)
            {
                Logger.LogError($"[SaveGame] Recovering interrupted saves failed: {e}", LogCat.Loading);
            }
        }

        /// <summary>
        /// The new save replaces the whole slot: files of the old one (also of other tools) belong to another game.
        /// The old slot is removed only once the new one is in place. If moving fails, the old slot comes back.
        /// A crash in between is recovered by RecoverInterruptedSaves().
        /// </summary>
        public static void ReplaceSlotFolder(string newSlotPath, string slotPath)
        {
            var backupPath = slotPath + _backupSuffix;
            if (Directory.Exists(backupPath))
                Directory.Delete(backupPath, true);

            if (Directory.Exists(slotPath))
                Directory.Move(slotPath, backupPath);

            try
            {
                Directory.Move(newSlotPath, slotPath);
            }
            catch
            {
                if (Directory.Exists(backupPath) && !Directory.Exists(slotPath))
                    Directory.Move(backupPath, slotPath);
                throw;
            }

            if (Directory.Exists(backupPath))
                Directory.Delete(backupPath, true);
        }

        private static List<string> FindWorkingFolders(string savesFolderPath, string suffix)
        {
            var result = new List<string>();
            foreach (var path in Directory.EnumerateDirectories(savesFolderPath))
            {
                var name = Path.GetFileName(path);
                if (name.EndsWith(suffix, StringComparison.Ordinal) && TryGetSlot(name[..^suffix.Length], out _))
                    result.Add(path);
            }

            return result;
        }

        /// <summary>
        /// G1 and G2 slots start with 1. savegame01 or savegame1.bak are no slots.
        /// </summary>
        private static bool TryGetSlot([NotNull] string folderName, out int slot)
        {
            slot = 0;
            return folderName.StartsWith(_slotFolderPrefix, StringComparison.OrdinalIgnoreCase) &&
                   int.TryParse(folderName[_slotFolderPrefix.Length..], out slot) && slot > 0 &&
                   folderName.Length == _slotFolderPrefix.Length + slot.ToString().Length;
        }

        private static string FindOrJoin(string folderPath, string name)
        {
            return Path.GetFullPath(PathExtension.FindIgnoringCase(folderPath, name) ?? Path.Join(folderPath, name));
        }
    }
}
