namespace Gothic.Core.Models.Chronicle
{
    /// <summary>
    /// The player file &lt;persistentDataPath&gt;/Chronicle.json: the id of the newest release the player opened. The seen
    /// rule lives in ChronicleSeenDomain.
    /// </summary>
    public class ChronicleSeenData
    {
        public string LastSeenReleaseId;
    }
}
