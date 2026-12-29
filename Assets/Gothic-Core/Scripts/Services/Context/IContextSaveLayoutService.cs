using Gothic.Core.Models.Vm;

namespace Gothic.Core.Services.Context
{
    /// <summary>
    /// How the game's own saves differ between G1 and G2 (known from SaveCompare dumps of original saves).
    /// </summary>
    public interface IContextSaveLayoutService
    {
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
        /// G2 stores every value of a script's int array in SAVEDAT.SAV, G1 only the first one.
        /// </summary>
        bool SavesWholeScriptArrays { get; }

        /// <summary>
        /// Amount of AiVars (C_NPC.aivar) of an NPC.
        /// </summary>
        int AiVarCount { get; }

        /// <summary>
        /// G1 writes the overlays of the fight/acrobatics talents (HUMANS_1HST1.MDS) into an NPC's overlay list, G2
        /// doesn't (only scripts' overlays, e.g. its skeletons apply HUMANS_1HST1.MDS themselves).
        /// </summary>
        bool SavesTalentOverlays { get; }

        /// <summary>
        /// G2 packs an NPC's inventory into one string, G1 into one per category.
        /// </summary>
        bool PacksInventoryIntoOneString { get; }

        /// <summary>
        /// The weapon a monster only holds (Npc_SetToFightMode): G1 has its object in the item list too, instead of
        /// in packed. In G2 it stays in packed.
        /// </summary>
        bool SavesHeldWeaponAsItemObject { get; }

        /// <summary>
        /// The flag on top of the script flags of the weapon a monster only holds.
        /// </summary>
        VmGothicEnums.ItemFlags HeldWeaponFlag { get; }

        /// <summary>
        /// vobFarClipZScale of an item VOB the engine creates (inventory, chest content, dropped items).
        /// </summary>
        float ItemFarClipScale { get; }
    }
}
