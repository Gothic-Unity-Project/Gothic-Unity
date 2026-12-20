using System;

namespace Gothic.Core.Models.Config
{
    /// <summary>
    /// GameSettings.json "Coop": who this game is in a co-op session (Docs/coop.md).
    /// </summary>
    // Serializable: GameSettings.dev.json is read with JsonUtility, which skips other nested classes.
    [Serializable]
    public class JsonCoopConfig
    {
        // Off, Host or Spectator.
        public string Role = "Off";
        // The host's IP address or name. Only read by a spectator.
        public string HostAddress = "127.0.0.1";
        public int Port = 7777;
        public string Nickname = "Player";
    }
}
