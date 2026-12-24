using System;
using System.Collections.Generic;
using Unity.XR.OpenXR.Features.PICOSupport;
using UnityEditor;
using UnityEngine;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Interactions;
using UnityEngine.XR.OpenXR.Features.MetaQuestSupport;

namespace Gothic.VR.Editor
{
    public class VRBuilderActions
    {
        private static readonly string[] _scenes = FindEnabledEditorScenes();

        private const string _appName = "Gothic-Unity";
        private const string _targetDir = "Builds";


        [MenuItem("Gothic/Build/PCVR", priority = 20)]
        private static void PerformWindows64Build()
        {
            if (!EnsurePlatform(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64))
                return;

            var targetPath = _targetDir + "/Windows64/" + _appName + ".exe";
            GenericBuild(_scenes, targetPath, BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64, BuildOptions.None);
        }

        [MenuItem("Gothic/Build/Pico", priority = 21)]
        private static void PerformPicoBuild()
        {
            if (!EnsurePlatform(BuildTargetGroup.Android, BuildTarget.Android))
                return;

            var targetPath = _targetDir + "/Pico/" + _appName + ".apk";
            SetPicoSettings();
            GenericBuild(_scenes, targetPath, BuildTargetGroup.Android, BuildTarget.Android, BuildOptions.None);
        }

        [MenuItem("Gothic/Build/Quest", priority = 22)]
        private static void PerformQuestBuild()
        {
            if (!EnsurePlatform(BuildTargetGroup.Android, BuildTarget.Android))
                return;

            var targetPath = _targetDir + "/Quest/" + _appName + ".apk";
            SetQuestSettings();
            GenericBuild(_scenes, targetPath, BuildTargetGroup.Android, BuildTarget.Android, BuildOptions.None);
        }

        /// <summary>
        /// Returns false if the platform had to be switched first. The build needs to be started again then.
        /// </summary>
        private static bool EnsurePlatform(BuildTargetGroup buildTargetGroup, BuildTarget buildTarget)
        {
            // The platform selected in the Editor can differ from the active one. Unity checks the scripting backend of
            // the selected one: with Android (IL2CPP) selected, a Windows build on Linux fails with
            // "Unable to build with the current configuration".
            EditorUserBuildSettings.selectedBuildTargetGroup = buildTargetGroup;

            if (EditorUserBuildSettings.activeBuildTarget == buildTarget)
                return true;


            // Nobody starts it again there: without an error code it looked like a build.
            if (Application.isBatchMode)
            {
                Debug.LogError($"Start Unity with -buildTarget {buildTarget}: the platform is " +
                               $"{EditorUserBuildSettings.activeBuildTarget}.");
                EditorApplication.Exit(1);
                return false;
            }

            // Switching the platform recompiles the scripts, which must finish before a build can start.
            // In the same call Unity 6 built with what URP remembered of the other platform (a PCVR build after
            // a Quest build had no SSAO shader). CI starts with -buildTarget, so the platform already matches there.
            EditorUserBuildSettings.SwitchActiveBuildTarget(buildTargetGroup, buildTarget);
            Debug.LogWarning($"Switched the platform to {buildTarget}. Wait for the compilation to finish " +
                             "and start the build again.");
            return false;
        }

        private static void GenericBuild(string[] scenes, string targetPath, BuildTargetGroup buildTargetGroup,
            BuildTarget buildTarget, BuildOptions buildOptions)
        {
            // Set BuildPlayerOptions
            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = targetPath,
                target = buildTarget,
                targetGroup = buildTargetGroup,
                options = buildOptions
            };

            if (buildTarget == BuildTarget.Android)
            {
                SetKeystoreInformation();
            }

            // Build the project
            BuildPipeline.BuildPlayer(options);
        }

        private static void SetKeystoreInformation()
        {
            var args = Environment.GetCommandLineArgs();

            var keystoreName = GetArg(args, "-keystoreName");
            var keystorePass = GetArg(args, "-keystorePass");
            var keyaliasName = GetArg(args, "-keyaliasName");
            var keyaliasPass = GetArg(args, "-keyaliasPass");

            // If nothing's set, it's a local build. Keep everything as it is.
            if (keystorePass == null && keyaliasName == null && keyaliasPass == null)
                return;
            
            PlayerSettings.Android.useCustomKeystore = true;
            PlayerSettings.Android.keystoreName = keystoreName;
            PlayerSettings.Android.keystorePass = keystorePass;
            PlayerSettings.Android.keyaliasName = keyaliasName;
            PlayerSettings.Android.keyaliasPass = keyaliasPass;
        }
        
        private static string GetArg(string[] args, string name)
        {
            for (var i = 0; i < args.Length; i++)
            {
                if (args[i] == name && i + 1 < args.Length)
                {
                    return args[i + 1];
                }
            }
            return null;
        }

        private static string[] FindEnabledEditorScenes()
        {
            var editorScenes = new List<string>();
            foreach (var scene in EditorBuildSettings.scenes)
            {
                if (!scene.enabled)
                {
                    continue;
                }

                editorScenes.Add(scene.path);
            }

            return editorScenes.ToArray();
        }

        private static void SetPicoSettings()
        {
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;

            //Enable Pico
            OpenXRSettings.ActiveBuildTargetInstance.GetFeature<PICO4ControllerProfile>().enabled = true;
            OpenXRSettings.ActiveBuildTargetInstance.GetFeature<PICOFeature>().enabled = true;

            //Disable Meta
            OpenXRSettings.ActiveBuildTargetInstance.GetFeature<MetaQuestFeature>().enabled = false;
            OpenXRSettings.ActiveBuildTargetInstance.GetFeature<OculusTouchControllerProfile>().enabled = false;

            Debug.Log("OpenXR settings set for: Pico");
        }

        private static void SetQuestSettings()
        {
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            
            //Enable Meta
            OpenXRSettings.ActiveBuildTargetInstance.GetFeature<OculusTouchControllerProfile>().enabled = true;
            OpenXRSettings.ActiveBuildTargetInstance.GetFeature<MetaQuestFeature>().enabled = true;

            //Disable Pico
            OpenXRSettings.ActiveBuildTargetInstance.GetFeature<PICOFeature>().enabled = false;
            OpenXRSettings.ActiveBuildTargetInstance.GetFeature<PICO4ControllerProfile>().enabled = false;

            Debug.Log("OpenXR settings set for: Quest");
        }
    }
}
