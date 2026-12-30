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
        /// End of the rain until its first random roll (0...1 of the sky's day, which starts at noon). Known from
        /// original saves: G1 17:30, G2 18:00.
        /// </summary>
        float DefaultRainEnd { get; }
    }
}
