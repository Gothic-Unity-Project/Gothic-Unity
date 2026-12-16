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
    /// Where save slots live on disk.
    ///
    /// Gothic-Unity writes into its own folder (Saves_GothicUnity, a mod: Saves_GothicUnity_mod_ini). Gothic's own
    /// slots (Saves/ of the installation) are read only: a slot number without our save shows and loads Gothic's.
    /// </summary>
    public class SaveSlotFolderDomain
    {
        private const string _savesFolderName = "Saves_GothicUnity";
        private const string _gothicSavesFolderName = "Saves";
        private const string _slotFolderPrefix = "savegame";

        [Inject] private readonly ContextGameVersionService _contextGameVersionService;
        [Inject] private readonly ConfigService _configService;


        /// <summary>
        /// Our saves never go into Gothic's own folder (Saves/) or a mod's GothicStarter saves.
        /// Each mod gets its own folder: e.g. Saves_GothicUnity_mod_DM_E/
        /// </summary>
        public string SavesFolderPath => Path.GetFullPath(Path.Join(_contextGameVersionService.RootPath,
            $"{_savesFolderName}{_configService.ModCacheSuffix}"));

        /// <summary>
        /// Gothic's own Saves/ folder (any case), null if it doesn't exist. Not for mods yet: GothicStarter keeps a
        /// mod's saves in another folder.
        /// </summary>
        [CanBeNull]
        public string GothicSavesFolderPath => _configService.IsModActive
            ? null
            : PathExtension.FindIgnoringCase(_contextGameVersionService.RootPath, _gothicSavesFolderName);

        /// <summary>
        /// The slot we write into.
        /// </summary>
        public string GetSlotPath(int slot)
        {
            return Path.GetFullPath(Path.Join(SavesFolderPath, $"{_slotFolderPrefix}{slot}"));
        }

        /// <summary>
        /// The slot to read: ours, otherwise Gothic's own one (if it exists).
        /// </summary>
        public string GetReadableSlotPath(int slot)
        {
            var slotPath = GetSlotPath(slot);
            if (Directory.Exists(slotPath))
                return slotPath;

            var gothicSlotPath = GetGothicSlotPath(slot);
            return gothicSlotPath != null && Directory.Exists(gothicSlotPath) ? gothicSlotPath : slotPath;
        }

        /// <summary>
        /// Slot numbers with a save folder in our or Gothic's folder (ascending, no duplicates).
        /// </summary>
        public SortedSet<int> GetExistingSlots()
        {
            var slots = new SortedSet<int>();
            AddSlots(slots, SavesFolderPath);
            AddSlots(slots, GothicSavesFolderPath);
            return slots;
        }

        [CanBeNull]
        private string GetGothicSlotPath(int slot)
        {
            var gothicSavesPath = GothicSavesFolderPath;
            return gothicSavesPath == null
                ? null
                : PathExtension.FindIgnoringCase(gothicSavesPath, $"{_slotFolderPrefix}{slot}");
        }

        private static void AddSlots(SortedSet<int> slots, [CanBeNull] string folderPath)
        {
            if (folderPath == null || !Directory.Exists(folderPath))
                return;

            foreach (var path in Directory.EnumerateDirectories(folderPath))
            {
                var name = Path.GetFileName(path);
                if (!name.StartsWith(_slotFolderPrefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                // G1 save games start with ID 1. Leftovers (savegame1.tmp, .bak) don't parse.
                if (int.TryParse(name[_slotFolderPrefix.Length..], out var slot) && slot > 0)
                    slots.Add(slot);
            }
        }

        /// <summary>
        /// A save interrupted between the two moves of ReplaceSlotFolder() (crash, power loss) left savegameN.bak
        /// without savegameN: the old slot comes back. Leftover .tmp folders (half-written saves) are removed.
        /// </summary>
        public void RecoverInterruptedSaves()
        {
            if (!Directory.Exists(SavesFolderPath))
                return;

            try
            {
                foreach (var backupPath in Directory.GetDirectories(SavesFolderPath, "savegame*.bak"))
                {
                    var slotPath = backupPath[..^".bak".Length];
                    if (Directory.Exists(slotPath))
                        Directory.Delete(backupPath, true);
                    else
                    {
                        Directory.Move(backupPath, slotPath);
                        Logger.LogWarning($"[SaveGame] Restored {slotPath} from an interrupted save.", LogCat.Loading);
                    }
                }

                foreach (var tmpPath in Directory.GetDirectories(SavesFolderPath, "savegame*.tmp"))
                    Directory.Delete(tmpPath, true);
            }
            catch (Exception e)
            {
                Logger.LogError($"[SaveGame] Recovering interrupted saves failed: {e}", LogCat.Loading);
            }
        }

        /// <summary>
        /// The old slot is removed only once the new one is in place. If moving fails, the old slot comes back.
        /// A crash in between is recovered by RecoverInterruptedSaves().
        /// </summary>
        public void ReplaceSlotFolder(string newSlotPath, string slotPath)
        {
            var backupPath = slotPath + ".bak";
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
    }
}
