using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace Gothic.Core.Domain.Files
{
    /// <summary>
    /// Reads a text file of StreamingAssets on every platform. Android keeps StreamingAssets inside the APK - only
    /// UnityWebRequest reads them there (blocking; call it while loading).
    /// </summary>
    public static class StreamingAssetReader
    {
        /// <returns>The file's text, or null if it's missing or can't be read.</returns>
        public static string ReadText(string path)
        {
            if (Application.platform != RuntimePlatform.Android)
                return File.Exists(path) ? File.ReadAllText(path) : null;

            using var request = UnityWebRequest.Get(path);
            request.SendWebRequest();
            while (!request.isDone)
            { }

            return request.result == UnityWebRequest.Result.Success ? request.downloadHandler.text : null;
        }
    }
}
