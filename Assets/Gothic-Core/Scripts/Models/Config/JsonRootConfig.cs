using System;
using System.Collections.Generic;

namespace Gothic.Core.Models.Config
{
    public class JsonRootConfig
    {
        public string Gothic1Path;
        public string Gothic2Path;
        // The paths as written in GameSettings(.dev).json, before a missing folder got replaced by a default one.
        [NonSerialized] public string ConfiguredGothic1Path;
        [NonSerialized] public string ConfiguredGothic2Path;
        // Mods in their own game copies, offered in the game selection next to the games' own inis.
        public List<JsonModFolder> ModFolders;
        public string LogLevel;
        public string LogCategories;
        // PC builds: the keyboard/mouse device simulator instead of a headset (the Editor uses DeveloperConfig's).
        public bool EnableVRDeviceSimulator;

        // Local achievements (Docs/achievements.md). Off: nothing is recorded, no pop-ups.
        public bool AchievementsEnabled = true;
        // Co-op session role and host address (Docs/coop.md). Missing: no co-op.
        public JsonCoopConfig Coop = new();
    }
}
