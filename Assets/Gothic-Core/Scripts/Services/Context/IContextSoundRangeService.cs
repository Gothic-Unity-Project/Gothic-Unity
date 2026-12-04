namespace Gothic.Core.Services.Context
{
    /// <summary>
    /// The range (m) in which an animation sound (*eventSFX) is heard. Core (AudioService) asks, a game version module
    /// may answer differently than Gothic's own range (R:), e.g. an improvement for a single NPC.
    /// </summary>
    public interface IContextSoundRangeService
    {
        /// <param name="npcInstanceIndex">Daedalus instance index of the NPC playing the sound, -1 if none (a mob).
        /// </param>
        /// <param name="sfxName">Name of the sound (C_SFX_DEF instance), e.g. HAMMER.</param>
        /// <param name="gothicRangeMeters">Gothic's range of the sound event (R:, in meters).</param>
        float GetRangeMeters(int npcInstanceIndex, string sfxName, float gothicRangeMeters);
    }
}
