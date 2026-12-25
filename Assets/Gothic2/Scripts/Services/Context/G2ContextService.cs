using System;
using System.Collections.Generic;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Context;
using Gothic.Core;
using Reflex.Attributes;
using ZenKit;

namespace Gothic.G2.Services.Context
{
    public class G2ContextService : IContextGameVersionService
    {
        [Inject] private readonly ConfigService _configService;


        public GameVersion Version => GameVersion.Gothic2;
        string IContextGameVersionService.RootPath =>
            _configService.EffectiveModPath ?? _configService.Root.Gothic2Path;
        public string CutsceneFileSuffix => "LSC";

        // FIXME - Load from GothicGame.ini
        public string InitialWorld => "newworld.zen";

        public bool PrefersCompiledModelScript => true;

        // Quiet open spots to test fights (Marvin dev panel): Gothic world name -> waypoint.
        private static readonly Dictionary<string, string> _devSpots = new(StringComparer.OrdinalIgnoreCase)
        {
            // An open crossing by Onar's fields; field raiders and farmers keep 40 m off.
            { "NEWWORLD", "NW_BIGFARM_CROSS" }
        };

        public bool TryGetDevSpot(string worldName, out string waypoint)
        {
            return _devSpots.TryGetValue(worldName ?? string.Empty, out waypoint);
        }
    }
}
