namespace Gothic.Core.Domain.Vm
{
    /// <summary>
    /// The clock of New Balance's Union plugin (Gothic 2 mod, UNION_ABI.DLL): two script functions in turn, each once a
    /// second. While the mod's prologue hasn't started, the next call follows at once. The times are the ones the mod's
    /// Android port measured (matixds99/OpenGothic-Android, MIT).
    /// </summary>
    public class PluginClockDomain
    {
        // Present in New Balance's scripts only: tells whether the running game needs the clock.
        public const string CycleFunction = "RX_MAIN_CYCLETRIGGER";
        public const string GetTimeFunction = "B_GETTIME";
        public const string PrologueCounter = "PROLOGCOUNT";

        // The prologue's last step (PROLOGCOUNT): the next cycle ends it, Xardas starts to talk.
        public const int LastPrologueStep = 58;

        private const float _interval = 0.5f;
        private const float _intervalBeforePrologue = 0.016f;
        private const int _maxFailuresInARow = 5;

        private bool _isGetTimeNext;
        private int _failuresInARow;

        /// <summary>
        /// The scripts kept failing: calling them twice a second would only fill the log.
        /// </summary>
        public bool IsStopped => _failuresInARow >= _maxFailuresInARow;

        public string NextFunction()
        {
            var function = _isGetTimeNext ? GetTimeFunction : CycleFunction;
            _isGetTimeNext = !_isGetTimeNext;
            return function;
        }

        public void ReportResult(bool isSuccess)
        {
            _failuresInARow = isSuccess ? 0 : _failuresInARow + 1;
        }

        /// <summary>
        /// Seconds until the next call.
        /// </summary>
        public static float GetDelay(int prologueCount)
        {
            return prologueCount > 0 ? _interval : _intervalBeforePrologue;
        }
    }
}
