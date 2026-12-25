using System.Diagnostics;
using System.IO;
using Gothic.Core.Logging;
using UnityEngine;
using UnityEngine.Networking;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Files
{
    /// <summary>
    /// Reads a text or binary file of StreamingAssets on every platform. Android keeps StreamingAssets inside the
    /// APK - only UnityWebRequest reads them there (blocking; call it while loading or for a few small files).
    /// </summary>
    public static class StreamingAssetReader
    {
        private const int _timeoutMilliseconds = 5000;

        /// <returns>The file's text, or null if it's missing or can't be read (incl. timeout).</returns>
        public static string ReadText(string path)
        {
            if (Application.platform != RuntimePlatform.Android)
                return File.Exists(path) ? File.ReadAllText(path) : null;

            using var request = Request(path);
            return request != null ? request.downloadHandler.text : null;
        }

        /// <returns>The file's bytes, or null if it's missing or can't be read (incl. timeout). A plain file (also a
        /// mod folder on Android) is read directly.</returns>
        public static byte[] ReadBytes(string path)
        {
            if (File.Exists(path))
                return File.ReadAllBytes(path);
            if (Application.platform != RuntimePlatform.Android)
                return null;

            using var request = Request(path);
            return request?.downloadHandler.data;
        }

        /// <returns>The finished request, null if it failed or timed out.</returns>
        private static UnityWebRequest Request(string path)
        {
            var request = UnityWebRequest.Get(path);
            request.SendWebRequest();
            var stopwatch = Stopwatch.StartNew();
            while (!request.isDone)
            {
                if (stopwatch.ElapsedMilliseconds < _timeoutMilliseconds)
                    continue;

                Logger.LogWarning($"[StreamingAssetReader] Reading {path} took longer than "
                                  + $"{_timeoutMilliseconds / 1000} s. Giving up.", LogCat.Misc);
                request.Dispose();
                return null;
            }

            if (request.result == UnityWebRequest.Result.Success)
                return request;

            request.Dispose();
            return null;
        }
    }
}
