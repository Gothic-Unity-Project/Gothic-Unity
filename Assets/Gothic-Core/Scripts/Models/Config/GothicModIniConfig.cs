using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace Gothic.Core.Models.Config
{
    public class GothicModIniConfig
    {
        private readonly Dictionary<string, string> _config;

        public readonly string IniFilePath;
        public readonly bool IsLoaded;

        public string Player => _config.GetValueOrDefault("player", "PC_HERO");

        // Mod inis may prefix the world with its subfolder (G2 Renovation: "NewWorld\NEWWORLD.ZEN").
        // Our VFS lookup is flat by file name, so only the name part is meaningful here.
        public string World => Path.GetFileName(_config.GetValueOrDefault("world", "World.zen"));

        // [FILES] vdf=... lists the exact .mod/.vdf archives this ini wants mounted. Multi-language mod
        // packages (e.g. Dolina Zombie) ship every language's archives side by side in Data/, relying on
        // the chosen ini to pick just one set — without this, all languages get merged together.
        public IReadOnlyList<string> Vdfs => _config.GetValueOrDefault("vdf", "")
            .Split((char[])null, StringSplitOptions.RemoveEmptyEntries);

        // Safety hatch, not a user setting (the in-game music toggle only mutes, see Gothic.ini musicEnabled).
        // Set unitySkipMusicPlayback=1 for mods whose music crashes dmusic natively, e.g. Gothic II New Balance
        // (EGE_DAY_Std.sgt segues into a segment with incomplete instruments; no C# try/catch can stop it).
        // Music is then never initialized for the whole runtime.
        public bool UnitySkipMusicPlayback =>
            Convert.ToBoolean(Convert.ToInt16(_config.GetValueOrDefault("unitySkipMusicPlayback", "0")));


        /// <summary>
        /// Time of day a new game starts at ([OPTIONS] force_parameters="-time:23:00", a Gothic.exe parameter), null
        /// without one. Dolina Zombie (Gothic 1 mod) starts at night.
        /// </summary>
        public TimeSpan? StartTime
        {
            get
            {
                var match = Regex.Match(_config?.GetValueOrDefault("force_parameters", "") ?? "",
                    @"-time:(\d{1,2}):(\d{1,2})", RegexOptions.IgnoreCase);
                if (!match.Success)
                    return null;

                return new TimeSpan(int.Parse(match.Groups[1].Value) % 24, int.Parse(match.Groups[2].Value) % 60, 0);
            }
        }

        // Language used when auto-detection fails. Mods often rename MOBNAME_CRATE (the probe constant), e.g.
        // G2 Renovation uses 'Skrzynka'. One of: cs, pl, ru, de, en, es, fr, it. Empty = fail the boot.
        public string UnityFallbackLanguage => _config.GetValueOrDefault("unityFallbackLanguage", string.Empty);


        public GothicModIniConfig(Dictionary<string, string> config, string iniFilePath)
        {
            _config = config;
            IniFilePath = iniFilePath;

            // Safety check if the mod file selected doesn't exist.
            if (_config != null)
                IsLoaded = true;
        }
    }
}
