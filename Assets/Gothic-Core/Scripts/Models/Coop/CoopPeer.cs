using LiteNetLib;
using LiteNetLib.Utils;

namespace Gothic.Core.Models.Coop
{
    /// <summary>
    /// Host: one connected spectator.
    /// </summary>
    public class CoopPeer
    {
        public NetPeer NetPeer;
        public string Nickname;
        // Hello was accepted; the host saves for it as soon as it can.
        public bool IsWaitingForSave;
        // The save is sent; the spectator loads it.
        public bool IsLoading;
        // The spectator's world runs; it gets everything that happens.
        public bool IsLive;
        // The id table of the save sent to it, sent once it is live.
        public NetDataWriter IdTable;

        public int Id => NetPeer.Id;
    }
}
