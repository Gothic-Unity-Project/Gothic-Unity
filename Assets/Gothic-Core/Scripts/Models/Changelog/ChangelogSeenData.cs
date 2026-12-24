namespace Gothic.Core.Models.Changelog
{
    /// <summary>
    /// The player file &lt;persistentDataPath&gt;/Changelog.json: the id of the newest release the player opened. The seen
    /// rule lives in ChangelogSeenDomain.
    /// </summary>
    public class ChangelogSeenData
    {
        public string LastSeenReleaseId;
    }
}
