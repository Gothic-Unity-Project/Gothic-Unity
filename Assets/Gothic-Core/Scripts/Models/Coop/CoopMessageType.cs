namespace Gothic.Core.Models.Coop
{
    /// <summary>
    /// First byte of every co-op message. Docs/coop.md lists who sends which and on which channel.
    /// </summary>
    public enum CoopMessageType : byte
    {
        // Spectator -> host: protocol version, game, mod, nickname.
        Hello = 1,
        // Host -> spectator: generation, accepted, reason.
        Welcome = 2,
        // Host -> spectator: the host's save (begin, one file, a chunk of it, end).
        SaveBegin = 3,
        SaveFile = 4,
        SaveChunk = 5,
        SaveEnd = 6,
        // Spectator -> host: the save is loaded, the world runs.
        Ready = 7,
        // Host -> spectator: net ids of the NPCs and items of the save.
        IdTable = 8,
        // Host -> spectator, unreliable: positions of changed NPCs.
        NpcPoses = 9,
        NpcAnimationPlayed = 10,
        NpcAnimationStopped = 11,
        // An NPC or the host's hero says a line (voice + subtitles).
        Output = 12,
        GameTime = 13,
        // Both ways, unreliable: head and hands of the player.
        AvatarPose = 14,
        // Both ways: what the player holds in each hand changed.
        AvatarItems = 15,
        DialogShown = 16,
        DialogHovered = 17,
        DialogHidden = 18,
        // Spectator -> host: an item the ghost let go, where it is now.
        ItemMoved = 19,
        // Host -> spectator: an item left the world (the host took it).
        ItemRemoved = 20
    }
}
