namespace Gothic.Core.Models.Chronicle
{
    /// <summary>
    /// The player file &lt;persistentDataPath&gt;/Chronicle.json: the id of the newest release the player opened. Holds
    /// the seen rule: a release is unseen while the newest id of the file isn't the stored one; opening the page marks
    /// the newest, paging back changes nothing.
    /// </summary>
    public class ChronicleSeenData
    {
        public string LastSeenReleaseId;


        /// <param name="newestReleaseId">The newest release of the file, null when it has none.</param>
        public bool IsUnseen(string newestReleaseId)
        {
            return !string.IsNullOrEmpty(newestReleaseId) && newestReleaseId != LastSeenReleaseId;
        }

        /// <returns>True if it changed (needs writing).</returns>
        public bool MarkSeen(string newestReleaseId)
        {
            if (!IsUnseen(newestReleaseId))
                return false;

            LastSeenReleaseId = newestReleaseId;
            return true;
        }
    }
}
