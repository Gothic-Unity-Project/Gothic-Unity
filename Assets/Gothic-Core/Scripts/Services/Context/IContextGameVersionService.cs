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
        /// vobFarClipZScale of an item VOB the engine creates (inventory, chest content, dropped items), as the
        /// game's own saves have it.
        /// </summary>
        float ItemFarClipScale { get; }

        /// <summary>
        /// Version the game's own saves write into SAVEINFO.SAV (G1 1.87, G2 2.6). G2 also names the application
        /// there, G1 has no such field (ZenKit writes it for G2 only).
        /// </summary>
        int SaveVersionMajor { get; }

        int SaveVersionMinor { get; }

        /// <summary>
        /// G1 keeps LOG.SAV (the hero's stats per in-game hour) in its saves, G2 doesn't.
        /// </summary>
        bool WritesSaveLog { get; }

        /// <summary>
        /// G1 writes the overlays of the fight/acrobatics talents (HUMANS_1HST1.MDS) into an NPC's overlay list, G2
        /// doesn't (SaveCompare dumps: only scripts' overlays, e.g. its skeletons apply HUMANS_1HST1.MDS themselves).
        /// </summary>
        bool SavesTalentOverlays { get; }
    }
}
