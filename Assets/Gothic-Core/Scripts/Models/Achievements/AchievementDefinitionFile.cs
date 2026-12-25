using System.Collections.Generic;
using Gothic.Core.Models.Localization;

namespace Gothic.Core.Models.Achievements
{
    /// <summary>
    /// One definition file (StreamingAssets/Achievements/g1.json, g2.json, a bundled mod list or a mod's own file):
    /// its achievements and what belongs to the whole list.
    /// </summary>
    public class AchievementDefinitionFile
    {
        public readonly List<AchievementDefinition> Definitions = new();

        /// <summary>
        /// Who made the list's titles, texts or icons ("credit"), shown on the achievements page. Null: none.
        /// </summary>
        public LocalizedText Credit;

        /// <summary>
        /// The scripts' own achievement functions ("scriptCalls"), null if the file names none.
        /// </summary>
        public AchievementScriptCalls ScriptCalls;
    }
}
