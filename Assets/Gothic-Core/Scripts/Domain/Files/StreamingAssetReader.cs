using System.Diagnostics;
using System.IO;
using Gothic.Core.Logging;
using UnityEngine;
using UnityEngine.Networking;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Files
{
    /// <summary>
    /// Reads a text file of StreamingAssets on every platform. Android keeps StreamingAssets inside the APK - only
    /// UnityWebRequest reads them there (blocking; call it while loading).
    /// </summary>
    public static class StreamingAssetReader
    {
        private const int _timeoutMilliseconds = 5000;

        /// <returns>The file's text, or null if it's missing or can't be read (incl. timeout).</returns>
        public static string ReadText(string path)
        {
            if (Application.platform != RuntimePlatform.Android)
                return File.Exists(path) ? File.ReadAllText(path) : null;

            using var request = UnityWebRequest.Get(path);
            request.SendWebRequest();
            var stopwatch = Stopwatch.StartNew();
            while (!request.isDone)
            {
                if (stopwatch.ElapsedMilliseconds < _timeoutMilliseconds)
                    continue;

                Logger.LogWarning($"[StreamingAssetReader] Reading {path} took longer than "
                                  + $"{_timeoutMilliseconds / 1000} s. Giving up.", LogCat.Misc);
                return null;
            }

            return request.result == UnityWebRequest.Result.Success ? request.downloadHandler.text : null;
        }
    }
}
