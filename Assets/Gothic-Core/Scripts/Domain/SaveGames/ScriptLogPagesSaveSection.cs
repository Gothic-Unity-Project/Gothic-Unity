using System.Collections.Generic;
using Gothic.Core.Services.UI;
using Gothic.Core.Services.World;
using Newtonsoft.Json.Linq;
using Reflex.Attributes;

namespace Gothic.Core.Domain.SaveGames
{
    /// <summary>
    /// What a mod's own quest log pages hold (ScriptLogPageService): The Chronicles Of Myrtana 2.0 keeps its bestiary
    /// and wanted posters in LeGo objects, which are saved in LeGo's own file - not loaded here. Per page id the
    /// names of the script instances in it. Null without such pages. Docs/script-log-pages.md
    /// </summary>
    public class ScriptLogPagesSaveSection : ISaveStateSection
    {
        public string Key => "core.scriptLogPages";
        public int Version => 1;

        [Inject] private readonly ScriptLogPageService _pageService;


        public JToken Capture()
        {
            var entries = _pageService.CaptureEntries();
            return entries == null ? null : JObject.FromObject(entries);
        }

        public void Reset()
        {
            _pageService.ResetEntries();
        }

        /// <summary>
        /// Before the world exists: the scripts make the arrays in INIT_GLOBAL, the entries go in when they are read.
        /// The order of SaveGameService.LoadSavedGame: LoadGameStart makes the new VM, which registers the page source
        /// (KmLogPagesDomain.Init, synchronously); then SAVEDAT's script globals - the saved, now invalid array handles
        /// too; then Reset() clears those handles, then Restore() keeps the entries until the arrays exist.
        /// </summary>
        public void Restore(JToken data, int savedVersion)
        {
            var entries = data?.ToObject<Dictionary<string, List<string>>>();
            if (entries != null)
                _pageService.RestoreEntries(entries);
        }
    }
}
