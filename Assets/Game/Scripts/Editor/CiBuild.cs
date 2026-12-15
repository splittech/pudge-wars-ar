using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace Game.Editor
{
    public static class CiBuild
    {
        private const string DefaultOutput = "Builds/Android/pudge-wars-ar.apk";
        private const string BootScene = "Assets/Game/Scenes/Boot Scene.unity";

        public static void BuildLaboratoryWindows()
        {
            string output = GetOutputPath("Builds/LaboratoryGameplay/PudgeLaboratory.exe", ".exe");
            string[] scenes = EditorBuildSettings.scenes
                .Where(scene => scene.enabled)
                .Select(scene => scene.path)
                .ToArray();
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                target = BuildTarget.StandaloneWindows64,
                locationPathName = output,
                options = BuildOptions.Development | BuildOptions.DetailedBuildReport
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            if (report == null || report.summary.result != BuildResult.Succeeded || !File.Exists(output))
            {
                throw new BuildFailedException("Laboratory gameplay Player build failed.");
            }
        }

        public static void BuildAndroid()
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
            {
                throw new BuildFailedException("Android Build Support is required.");
            }

            string output = GetOutputPath();
            string[] scenes = EditorBuildSettings.scenes
                .Where(scene => scene.enabled)
                .Select(scene => scene.path)
                .ToArray();
            if (scenes.Length == 0 || scenes[0] != BootScene || scenes.Any(scene => !File.Exists(scene)))
            {
                throw new BuildFailedException("Enabled build scenes must exist and start with Boot Scene.");
            }

            ScriptingImplementation previousBackend = PlayerSettings.GetScriptingBackend(NamedBuildTarget.Android);
            AndroidArchitecture previousArchitectures = PlayerSettings.Android.targetArchitectures;
            bool previousKeystore = PlayerSettings.Android.useCustomKeystore;
            bool previousDevelopment = EditorUserBuildSettings.development;
            bool previousBundle = EditorUserBuildSettings.buildAppBundle;
            bool previousExport = EditorUserBuildSettings.exportAsGoogleAndroidProject;
            try
            {
                PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
                PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
                PlayerSettings.Android.useCustomKeystore = false;
                EditorUserBuildSettings.development = true;
                EditorUserBuildSettings.buildAppBundle = false;
                EditorUserBuildSettings.exportAsGoogleAndroidProject = false;
                Directory.CreateDirectory(Path.GetDirectoryName(output));
                var options = new BuildPlayerOptions
                {
                    scenes = scenes,
                    target = BuildTarget.Android,
                    targetGroup = BuildTargetGroup.Android,
                    locationPathName = output,
                    options = BuildOptions.Development | BuildOptions.DetailedBuildReport
                };
                BuildReport report = BuildPipeline.BuildPlayer(options);
                if (report == null || report.summary.result != BuildResult.Succeeded || !File.Exists(output))
                {
                    throw new BuildFailedException("Android development APK build failed or produced no APK.");
                }
            }
            finally
            {
                PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, previousBackend);
                PlayerSettings.Android.targetArchitectures = previousArchitectures;
                PlayerSettings.Android.useCustomKeystore = previousKeystore;
                EditorUserBuildSettings.development = previousDevelopment;
                EditorUserBuildSettings.buildAppBundle = previousBundle;
                EditorUserBuildSettings.exportAsGoogleAndroidProject = previousExport;
            }
        }

        private static string GetOutputPath(string defaultOutput = DefaultOutput, string requiredExtension = ".apk")
        {
            string[] arguments = Environment.GetCommandLineArgs();
            string output = defaultOutput;
            for (int i = 0; i < arguments.Length; i++)
            {
                if (arguments[i] != "-buildOutput")
                {
                    continue;
                }

                if (i + 1 >= arguments.Length || string.IsNullOrWhiteSpace(arguments[i + 1])
                    || arguments[i + 1].StartsWith("-", StringComparison.Ordinal))
                {
                    throw new BuildFailedException("-buildOutput requires an output path.");
                }

                output = arguments[i + 1];
            }

            if (!string.Equals(Path.GetExtension(output), requiredExtension, StringComparison.OrdinalIgnoreCase))
            {
                throw new BuildFailedException("Build output must have the " + requiredExtension + " extension.");
            }

            return Path.GetFullPath(output);
        }
    }
}
