namespace Gothic.Core.Models.Achievements
{
    /// <summary>
    /// A mod whose scripts report their own achievements (made for Steam) names those script functions in its
    /// definition file ("scriptCalls"). AchievementScriptCallDomain replaces them on every Gothic VM, so the calls
    /// reach our list instead of the native library behind them. Empty fields aren't replaced.
    /// </summary>
    public class AchievementScriptCalls
    {
        /// <summary>
        /// func void (var string achievement): the scripts unlock an achievement -> fact ScriptUnlock.
        /// </summary>
        public string Unlock;

        /// <summary>
        /// func int (var string stat): the scripts read a stat -> our run counter "script.{stat}".
        /// </summary>
        public string GetStat;

        /// <summary>
        /// func void (var string stat, var int value): the scripts raise a stat -> our run counter "script.{stat}".
        /// </summary>
        public string IncrementStat;
    }
}
