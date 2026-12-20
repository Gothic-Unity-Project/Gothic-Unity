namespace Gothic.Core.Models.Coop
{
    public enum CoopRole
    {
        Off,
        // Plays and runs the story. Sends what happens to the spectators.
        Host,
        // Runs no scripts or AI: shows the host's world, can only hold items.
        Spectator
    }
}
