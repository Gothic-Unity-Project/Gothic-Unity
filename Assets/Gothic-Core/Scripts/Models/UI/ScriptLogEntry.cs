namespace Gothic.Core.Models.UI
{
    /// <summary>
    /// One line of a ScriptLogPage's list, as the scripts insert it (zCMenuItemList::InsertEnd): its title and the
    /// text the engine would show for it. What an opened entry shows is set by the scripts on the page's viewer items.
    /// </summary>
    public class ScriptLogEntry
    {
        public string Title;
        public string Text;

        public ScriptLogEntry(string title, string text)
        {
            Title = title;
            Text = text;
        }
    }
}
