using System;
using System.Collections.Generic;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Context;
using Gothic.Core;
using Reflex.Attributes;
using ZenKit;

namespace Gothic.G1
{
    public class G1ContextService : IContextGameVersionService
    {
        [Inject] private readonly ConfigService _configService;


        public GameVersion Version => GameVersion.Gothic1;
        string IContextGameVersionService.RootPath =>
            _configService.EffectiveModPath ?? _configService.Root.Gothic1Path;
        public string CutsceneFileSuffix => "CSL";

        // FIXME - Load from GothicGame.ini
        public string InitialWorld => "world.zen";

        public bool PrefersCompiledModelScript => false;

        // Quiet open spots to test fights (Marvin dev panel): Gothic world name -> waypoint.
        private static readonly Dictionary<string, string> _devSpots = new(StringComparer.OrdinalIgnoreCase)
        {
            // The open plateau above the game start, nobody within 50 m.
            { "WORLD", "WP_INTRO_WI01" }
        };

        public bool TryGetDevSpot(string worldName, out string waypoint)
        {
            return _devSpots.TryGetValue(worldName ?? string.Empty, out waypoint);
        }
    }
}
