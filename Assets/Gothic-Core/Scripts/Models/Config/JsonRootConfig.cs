using System.Collections.Generic;

namespace Gothic.Core.Models.Config
{
    public class JsonRootConfig
    {
        public string Gothic1Path;
        public string Gothic2Path;
        // Mods in their own game copies, offered in the game selection next to the games' own inis.
        public List<JsonModFolder> ModFolders;
        public string LogLevel;
        public string LogCategories;
        // Local achievements (Docs/achievements.md). Off: nothing is recorded, no pop-ups.
        public bool AchievementsEnabled = true;
        // PC builds: the keyboard/mouse device simulator instead of a headset (the Editor uses DeveloperConfig's).
        public bool EnableVRDeviceSimulator;
        // Co-op session role and host address (Docs/coop.md). Missing: no co-op.
        public JsonCoopConfig Coop = new();
    }
}
