using ZenKit;

namespace Gothic.Core.Services.Context
{
    public interface IContextGameVersionService
    {
        GameVersion Version { get; }
        string RootPath { get; }
        string CutsceneFileSuffix { get; }

        /// <summary>
        /// Start world from GothicGame.ini
        /// </summary>
        string InitialWorld { get;  }

        /// <summary>
        /// Load the compiled model script (.msb) before the text one (.mds). Like the G2 engine, mods ship changed
        /// animations only in the .msb.
        /// </summary>
        bool PrefersCompiledModelScript { get; }

        /// <summary>
        /// A quiet open spot of the world (Gothic world name, e.g. WORLD) to test fights in - Marvin's dev panel
        /// teleports there. False for worlds without one (mods' own worlds).
        /// </summary>
        bool TryGetDevSpot(string worldName, out string waypoint);
    }
}
