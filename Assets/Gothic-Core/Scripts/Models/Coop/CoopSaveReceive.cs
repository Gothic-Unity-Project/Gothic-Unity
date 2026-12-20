using System.IO;

namespace Gothic.Core.Models.Coop
{
    /// <summary>
    /// Spectator: the host's save while it arrives.
    /// </summary>
    public class CoopSaveReceive
    {
        public string WorldName;
        public string TempFolder;
        public long TotalBytes;
        public long ReceivedBytes;
        public FileStream CurrentFile;
        public float LastLoggedPercent;
    }
}
