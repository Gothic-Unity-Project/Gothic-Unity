using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UberLogger;
using UnityEngine;
using ZenKit;

namespace Gothic.Core.Logging
{
    /// <summary>
    /// Hint: Unity ignores StackTrace elements only if:
    /// * Class is named *Logger
    /// * Method is named Log*()
    ///
    /// Therefore, we use Logger.Log*() for all log methods.
    /// For UberLogger to ignore elements in StackTrace, we also use [StackTraceIgnore]
    /// </summary>
    public static class Logger
    {
        private static readonly HashSet<string> _warnedOnceKeys = new();

        /// <summary>
        /// A mod whose scripts call back and forth between native and managed code deeper than Mono can walk: collecting a
        /// call stack for a log in there crashed the whole process (The Chronicles Of Myrtana, VmIkarusLeGoDomain).
        /// </summary>
        public static bool AreStackTracesOff;

        [StackTraceIgnore]
        [HideInCallstack]
        public static void Log(string message, LogCat cat)
        {
            if (AreStackTracesOff)
                LogWithoutStackTrace(UnityEngine.LogType.Log, message, cat);
            else
                UberDebug.LogChannel(cat.ToString(), message);
        }

        [StackTraceIgnore]
        [HideInCallstack]
        public static void LogWarning(string message, LogCat cat)
        {
            if (AreStackTracesOff)
                LogWithoutStackTrace(UnityEngine.LogType.Warning, message, cat);
            else
                UberDebug.LogWarningChannel(cat.ToString(), message);
        }

        /// <summary>
        /// Logs the warning only the first time <paramref name="key"/> is seen for this category. Keys are forgotten
        /// by <see cref="ResetWarningsOnce"/> (called on world change), so "once" means once per world.
        /// </summary>
        /// <returns>True if the warning was logged, false if it was suppressed.</returns>
        [StackTraceIgnore]
        [HideInCallstack]
        public static bool LogWarningOnce(string key, string message, LogCat cat)
        {
            if (!_warnedOnceKeys.Add(string.Concat(cat.ToString(), "|", key)))
                return false;

            LogWarning(message, cat);
            return true;
        }

        public static void ResetWarningsOnce()
        {
            _warnedOnceKeys.Clear();
        }

        [StackTraceIgnore]
        [HideInCallstack]
        public static void LogError(string message, LogCat cat)
        {
            if (AreStackTracesOff)
                LogWithoutStackTrace(UnityEngine.LogType.Error, message, cat);
            else
                UberDebug.LogErrorChannel(cat.ToString(), message);
        }


        [StackTraceIgnore]
        [HideInCallstack]
        [Conditional("UNITY_EDITOR")]
        public static void LogEditor(string message, LogCat cat)
        {
            Log(message, cat);
        }

        [StackTraceIgnore]
        [HideInCallstack]
        [Conditional("UNITY_EDITOR")]
        public static void LogWarningEditor(string message, LogCat cat)
        {
            LogWarning(message, cat);
        }

        [StackTraceIgnore]
        [HideInCallstack]
        [Conditional("UNITY_EDITOR")]
        public static void LogErrorEditor(string message, LogCat cat)
        {
            LogError(message, cat);
        }



        // Too spammy by default!
        private static string[] _ignoredLogWarningMessages = new[] { "Object not fully loaded: zCCSAtomicBlock" };

        // Script errors of mods repeat every frame (Ikarus memory access, the VM's call stack dump): 20 per pattern, then
        // every 1000th. Thousands of logs a second froze the game (UberLogger collects a callstack per log).
        private const int _repeatedLogLimit = 20;
        private const int _repeatedLogEvery = 1000;
        private static readonly Dictionary<string, int> _repeatedLogCounts = new();
        private static readonly Regex _repeatedLogNumbers = new(@"0x[0-9A-Fa-f]+|\d+", RegexOptions.Compiled);

        /// <summary>
        /// False when this message (numbers ignored) was logged too often - log it rarely, with its count.
        /// </summary>
        public static bool ShouldLogRepeated(ref string message)
        {
            var key = _repeatedLogNumbers.Replace(message, "#");
            lock (_repeatedLogCounts)
            {
                _repeatedLogCounts.TryGetValue(key, out var count);
                _repeatedLogCounts[key] = ++count;
                if (count == _repeatedLogLimit)
                    message += $" (repeats - logged every {_repeatedLogEvery}th from now on)";
                else if (count > _repeatedLogLimit && count % _repeatedLogEvery == 0)
                    message += $" ({count}x)";
                return count <= _repeatedLogLimit || count % _repeatedLogEvery == 0;
            }
        }

        public static void OnZenKitLogMessage(LogLevel level, string name, string message)
        {
            // Using the fastest string concatenation as we might have a lot of logs here.
            var messageString = string.Concat("level=", level, ", name=", name, ", message=", message);

            if (level is LogLevel.Error or LogLevel.Warning && !ShouldLogRepeated(ref messageString))
                return;

            switch (level)
            {
                case LogLevel.Error:
                    LogWithoutStackTrace(UnityEngine.LogType.Error, messageString, LogCat.ZenKit);
                    break;
                case LogLevel.Warning:
                    if (_ignoredLogWarningMessages.Contains(message))
                    {
                        break;
                    }
                    LogWithoutStackTrace(UnityEngine.LogType.Warning, messageString, LogCat.ZenKit);
                    break;
                case LogLevel.Info:
                case LogLevel.Debug:
                case LogLevel.Trace:
                    Log(messageString, LogCat.ZenKit);
                    break;
            }
        }

        /// <summary>
        /// ZenKit calls back from native code, often in the middle of a script call (Wld_InsertNpc -> InitInstance
        /// inside a Daedalus function). UberLogger collects a callstack for every log, and walking these mixed
        /// native/managed frames crashed Mono hard (The Chronicles Of Myrtana's new game). Unity's log without a stack
        /// trace still reaches UberLogger's console and file sinks.
        /// </summary>
        private static void LogWithoutStackTrace(UnityEngine.LogType type, string message, LogCat cat)
        {
            UnityEngine.Debug.LogFormat(type, UnityEngine.LogOption.NoStacktrace, null, "[{0}] {1}", cat, message);
        }

        public static void OnDirectMusicLogMessage(DirectMusic.LogLevel level, string message)
        {
            // Using the fastest string concatenation as we might have a lot of logs here.
            var messageString = string.Concat("level=", level, ", message=", message);

            switch (level)
            {
                case DirectMusic.LogLevel.Error:
                    LogError(messageString, LogCat.Audio);
                    break;
                case DirectMusic.LogLevel.Warning:
                    if (message.EndsWith("bytes remaining")) // Spammy
                        break;
                    LogWarningEditor(messageString, LogCat.Audio);
                    break;
                case DirectMusic.LogLevel.Info:
                case DirectMusic.LogLevel.Debug:
                case DirectMusic.LogLevel.Trace:
                    Log(messageString, LogCat.Audio);
                    break;
            }
        }
    }
}
