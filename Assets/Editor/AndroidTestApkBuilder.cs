using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// One-click Android test build: Build > Android Test APK.
/// Uses the scenes enabled in Build Profiles and writes Builds/Android/F1_Test.apk.
/// </summary>
public static class AndroidTestApkBuilder
{
    private const string OutputPath = "Builds/Android/F1_Test.apk";

    [MenuItem("Build/Android Test APK")]
    public static void BuildFromMenu()
    {
        BuildReport report = Build();
        if (report != null && report.summary.result == BuildResult.Succeeded)
            EditorUtility.RevealInFinder(OutputPath);
    }

    // Also usable from the command line: Unity.exe -batchmode -quit -projectPath . -executeMethod AndroidTestApkBuilder.BuildFromCommandLine
    public static void BuildFromCommandLine()
    {
        BuildReport report = Build();
        EditorApplication.Exit(report != null && report.summary.result == BuildResult.Succeeded ? 0 : 1);
    }

    private static BuildReport Build()
    {
        if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
        {
            Debug.LogError("[AndroidTestApkBuilder] Android Build Support is not installed for this Unity version. " +
                           "Add it in Unity Hub > Installs > (this version) > Add modules.");
            return null;
        }

        string[] scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
        if (scenes.Length == 0)
        {
            Debug.LogError("[AndroidTestApkBuilder] No scenes are enabled in the build settings.");
            return null;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(OutputPath));
        EditorUserBuildSettings.buildAppBundle = false; // plain APK for side-loading onto test phones

        var options = new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = OutputPath,
            target = BuildTarget.Android,
            targetGroup = BuildTargetGroup.Android,
            options = BuildOptions.Development // keeps Debug.Log output (e.g. time-to-top-speed) visible via logcat
        };

        BuildReport report = BuildPipeline.BuildPlayer(options);
        BuildSummary summary = report.summary;
        if (summary.result == BuildResult.Succeeded)
            Debug.Log($"[AndroidTestApkBuilder] APK built: {Path.GetFullPath(OutputPath)} ({summary.totalSize / (1024f * 1024f):0.0} MB)");
        else
            Debug.LogError($"[AndroidTestApkBuilder] Build {summary.result} with {summary.totalErrors} error(s). See the Console.");

        return report;
    }
}
