namespace Gothic.Core.Models.Coop
{
    public enum CoopRole
    {
        Off,
        // Plays and runs the story. Sends what happens to the spectators.
        Host,
        // Full co-op (every player his own hero in the host's story) - not built yet, greyed out in the menu.
        Coop,
        // Runs no scripts or AI: shows the host's world, can only hold items.
        Spectator
    }
}
