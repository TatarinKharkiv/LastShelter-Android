using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace LastShelter
{
    /// <summary>
    /// Точка сборки для облака GameCI (GitHub Actions).
    /// Запуск: unity-editor -batchmode -executeMethod LastShelter.CIBuild.PerformBuild
    /// GameCI передаёт аргументы: -buildTarget, -customBuildPath, -projectPath.
    /// </summary>
    public static class CIBuild
    {
        public static void PerformBuild()
        {
            try
            {
                string targetArg = GetArg("-buildTarget");
                if (string.IsNullOrEmpty(targetArg) || !Enum.TryParse(targetArg, out BuildTarget target))
                    target = BuildTarget.Android;

                string outputPath = GetArg("-customBuildPath");
                if (string.IsNullOrEmpty(outputPath))
                    outputPath = target == BuildTarget.Android ? "build/Android/LastShelter.apk" : "build/LastShelter";

                ConfigurePlayerSettings(target);
                EnsureSceneExists();

                string[] scenes = EditorBuildSettings.scenes
                    .Where(s => s.enabled && File.Exists(s.path))
                    .Select(s => s.path)
                    .ToArray();
                if (scenes.Length == 0)
                    throw new InvalidOperationException("EditorBuildSettings не содержит сцен для сборки.");

                string dir = Path.GetDirectoryName(outputPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = scenes,
                    locationPathName = outputPath,
                    target = target,
                    options = BuildOptions.None
                });

                BuildSummary summary = report.summary;
                Debug.Log("[LastShelter] Результат: " + summary.result
                    + ", ошибок: " + summary.totalErrors
                    + ", предупреждений: " + summary.totalWarnings
                    + ", размер: " + summary.totalSize + " байт");
                EditorApplication.Exit(summary.result == BuildResult.Succeeded ? 0 : 1);
            }
            catch (Exception e)
            {
                Debug.LogError("[LastShelter] Сборка упала: " + e);
                EditorApplication.Exit(1);
            }
        }

        private static string GetArg(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            return null;
        }

        private static void ConfigurePlayerSettings(BuildTarget target)
        {
            PlayerSettings.companyName = "LastShelter";
            PlayerSettings.productName = "LastShelter";
            PlayerSettings.bundleVersion = "0.1.0";

            if (target != BuildTarget.Android) return;

            PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, "com.lastshelter.prototype");
            PlayerSettings.Android.bundleVersionCode = 1;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;
            PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
            Debug.Log("[LastShelter] Android: IL2CPP, ARM64, minSdk 26, альбомная ориентация.");
        }

        private static void EnsureSceneExists()
        {
            const string scenePath = "Assets/_LastShelter/Scenes/InventoryDemo.unity";
            if (!File.Exists(scenePath))
            {
                Debug.Log("[LastShelter] Сцена не найдена — создаю через DemoSceneBuilder.Create()...");
                DemoSceneBuilder.Create();
            }
            if (!File.Exists(scenePath))
                throw new FileNotFoundException("Не удалось создать сцену: " + scenePath);

            if (!EditorBuildSettings.scenes.Any(s => s.path == scenePath && s.enabled))
                EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(scenePath, true) };
        }
    }
}
