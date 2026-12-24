using System;
using System.Collections.Generic;
using System.IO;
using Gothic.Core.Logging;
using Gothic.Core.Models.Config;
using UnityEngine;
using UnityEngine.Networking;
using ZenKit;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Config
{
    public static class JsonRootLoader
    {
        private const string _windowsSteamCommon = @"C:\Program Files (x86)\Steam\steamapps\common\";
        private const string _linuxSteamCommon = ".local/share/Steam/steamapps/common/";

        public static readonly string DefaultSteamGothic1Folder = GetSteamCommonFolder() + "Gothic" + GetSeparator();
        public static readonly string DefaultSteamGothic2Folder = GetSteamCommonFolder() + "Gothic II" + GetSeparator();

        // Set by Steam when a game runs through Proton: ':'-separated "<library>/steamapps" and the Steam root.
        private const string _protonLibraryPathsEnv = "STEAM_COMPAT_LIBRARY_PATHS";
        private const string _protonClientPathEnv = "STEAM_COMPAT_CLIENT_INSTALL_PATH";

        private const string _settingsFileName = "GameSettings.json";
        private const string _settingsFileNameDev = "GameSettings.dev.json";

        private const string _speechToTextFolder = "SpeechToText";
        private const string _speechToTextHowto = "HOWTO.txt";
        


        private static string GetSeparator()
        {
            return Application.platform == RuntimePlatform.LinuxPlayer ||
                   Application.platform == RuntimePlatform.LinuxEditor
                ? "/"
                : @"\";
        }

        private static string GetSteamCommonFolder()
        {
            if (Application.platform == RuntimePlatform.LinuxPlayer ||
                Application.platform == RuntimePlatform.LinuxEditor)
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                return $"{home}/{_linuxSteamCommon}";
            }

            return _windowsSteamCommon;
        }

        public static JsonRootConfig Load()
        {
            PrepareAndroidFolders();

            var rootPath = GetGameSettingsRootPath();
            var settingsFilePath = $"{rootPath}/{_settingsFileName}";

            if (!File.Exists(settingsFilePath))
            {
                throw new ArgumentException($"No >GameSettings.json< file exists at >{settingsFilePath}<.");
            }

            var settingsJson = File.ReadAllText(settingsFilePath);
            var loadedSettings = JsonUtility.FromJson<JsonRootConfig>(settingsJson);

            // Overwrite data with GameSettings.dev.json if it exists (git-ignored local override).
            var settingsDevFilePath = $"{rootPath}/{_settingsFileNameDev}";
            if (File.Exists(settingsDevFilePath))
            {
                var devJson = File.ReadAllText(settingsDevFilePath);
                JsonUtility.FromJsonOverwrite(devJson, loadedSettings);
            }

            loadedSettings.ConfiguredGothic1Path = loadedSettings.Gothic1Path;
            loadedSettings.ConfiguredGothic2Path = loadedSettings.Gothic2Path;

            // We need to do a final check for Gothic installation path and which one to ultimately use.
            loadedSettings.Gothic1Path = AlterGothicInstallationPath(loadedSettings.Gothic1Path, GameVersion.Gothic1);
            loadedSettings.Gothic2Path = AlterGothicInstallationPath(loadedSettings.Gothic2Path, GameVersion.Gothic2);
            
            return loadedSettings;
        }

        /// <summary>
        /// We prepare use of app by copying GameSettings.json and empty Gothic installation directories where gamers
        /// will place their game data into.
        ///
        /// HINT: With Android 10+, there is no easy way to use data from a different folder. i.e. we can create files and folders wherever we want,
        /// but if we upload or alter them from another app (like SideQuest), we loose access (Androids new Scoped Storage/Shared Storage feature).
        /// Therefore, let's stick with the installation folder as it's the official place where other apps (SideQuest etc.) can update/upload our files
        /// and Gothic Unity can still read the data later on.
        /// </summary>
        private static void PrepareAndroidFolders()
        {
            if (Application.platform != RuntimePlatform.Android)
                return;

            // If directory exists and GameSettings.json is placed, we assume everything is created already.
            if (File.Exists($"{Application.persistentDataPath}/{_settingsFileName}"))
                return;

            
            // Create folder(s)
            Directory.CreateDirectory($"{Application.persistentDataPath}/Gothic1");
            Directory.CreateDirectory($"{Application.persistentDataPath}/Gothic2");

            // Copy GameSettings.json into app's shared folder
            {
                var gameSettingsPath = Path.Combine($"{Application.streamingAssetsPath}/{_settingsFileName}");

                var www = UnityWebRequest.Get(gameSettingsPath);
                www.SendWebRequest();

                // Wait until async download is done
                while (!www.isDone)
                { }

                var result = www.downloadHandler.text;
                File.WriteAllText($"{Application.persistentDataPath}/{_settingsFileName}", result);
            }

            // If existing, copy GameSettings.dev.json into writable shared storage folder of our app.
            {
                var gameSettingsPath = Path.Combine($"{Application.streamingAssetsPath}/{_settingsFileName}");

                var gameSettingsDevPath = Path.Combine($"{Application.streamingAssetsPath}/{_settingsFileNameDev}");
                if (File.Exists(gameSettingsDevPath))
                {
                    var devresult = File.ReadAllText(gameSettingsPath);
                    File.WriteAllText($"{Application.persistentDataPath}/{_settingsFileNameDev}", devresult);
                }
            }

            // Copy SpeechToText folder with README information
            {
                var speechToTextFolder = Path.Combine($"{Application.streamingAssetsPath}/{_speechToTextFolder}");
                var howtoFile = Path.Combine($"{speechToTextFolder}/{_speechToTextHowto}");
                var destFolder = Path.Combine($"{Application.persistentDataPath}/{_speechToTextFolder}");
                var destHowtoFile = Path.Combine($"{destFolder}/{_speechToTextHowto}");

                Directory.CreateDirectory(destFolder);
                
                var www = UnityWebRequest.Get(howtoFile);
                www.SendWebRequest();

                // Wait until async download is done
                while (!www.isDone)
                { }

                var result = www.downloadHandler.text;
                File.WriteAllText(destHowtoFile, result);
            }
        }

        /// <summary>
        /// Return path of settings file based on target architecture.
        /// </summary>
        private static string GetGameSettingsRootPath()
        {
            // https://docs.unity3d.com/ScriptReference/Application-persistentDataPath.html
            // Will be: /storage/emulated/<userid>/Android/data/<packagename>/files
            if (Application.platform == RuntimePlatform.Android)
            {
                return Application.persistentDataPath;
            }

            // https://docs.unity3d.com/ScriptReference/Application-streamingAssetsPath.html
            // Will be:
            // 1. Editor: Assets\StreamingAssets\
            // 2. Standalone: Build\Gothic-Unity_Data\StreamingAssets\
            return Application.streamingAssetsPath;
        }

        /// <summary>
        /// A Windows build under Proton can't tell it's on Linux (Application.platform says Windows), so the default
        /// C:\Program Files (x86)\Steam\... doesn't exist. Steam passes its library folders as environment
        /// variables, which we map to Wine's Z: drive (= Linux root).
        /// </summary>
        private static bool TryFindProtonSteamFolder(GameVersion version, out string folder)
        {
            folder = null;

            var libraries = new List<string>();
            var libraryPaths = Environment.GetEnvironmentVariable(_protonLibraryPathsEnv);
            if (!string.IsNullOrEmpty(libraryPaths))
            {
                libraries.AddRange(libraryPaths.Split(':', StringSplitOptions.RemoveEmptyEntries));
            }

            var clientPath = Environment.GetEnvironmentVariable(_protonClientPathEnv);
            if (!string.IsNullOrEmpty(clientPath))
            {
                libraries.Add($"{clientPath.TrimEnd('/')}/steamapps");
            }

            var gameFolder = version == GameVersion.Gothic1 ? "Gothic" : "Gothic II";
            foreach (var library in libraries)
            {
                var candidate = $"Z:{library.TrimEnd('/')}/common/{gameFolder}/";
                if (!Directory.Exists(candidate))
                    continue;

                Logger.Log($"Proton detected: using >{candidate}< for {version}.", LogCat.Loading);
                folder = candidate;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Check if the specified path inside GameSettings is a valid Gothic installation. If not, use a platform specific fallback:
        /// Standalone: C:\Program Files (x86)\Steam\steamapps\common\Gothic\
        /// Android: /storage/emulated/0/Android/data/org.gothic.unity/files/Gothic1/
        /// </summary>
        private static string AlterGothicInstallationPath(string gothicInstallationPath, GameVersion version)
        {
            // GameSettings (or its dev) entry already provides a valid installation directory.
            if (Directory.Exists(gothicInstallationPath))
            {
                return gothicInstallationPath;
            }

            // Try platform specific fallbacks.
            if (Application.platform == RuntimePlatform.Android)
            {
                if (version == GameVersion.Gothic1)
                {
                    return $"{Application.persistentDataPath}/Gothic1";
                }
                else
                {
                    return $"{Application.persistentDataPath}/Gothic2";
                }
            }
            // Windows build running on Linux via Proton/Wine: Steam's Linux libraries are mapped to drive Z:.
            else if (TryFindProtonSteamFolder(version, out var protonFolder))
            {
                return protonFolder;
            }
            // Standalone
            else
            {
                if (version == GameVersion.Gothic1)
                {
                    return DefaultSteamGothic1Folder;
                }
                else
                {
                    return DefaultSteamGothic2Folder;
                }
            }
        }
    }
}
