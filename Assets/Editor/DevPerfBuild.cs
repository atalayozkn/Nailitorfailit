using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

// Windows Development build for perf testing (PerfLogger is active only in Development builds).
// Menu: Tools > NailIt > Dev Perf Build. Command line: -executeMethod DevPerfBuild.Build
// Output: %USERPROFILE%\NailItBuilds\DevPerf (outside OneDrive so the build is not synced).
public static class DevPerfBuild
{
    static string OutputDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "NailItBuilds", "DevPerf");

    [MenuItem("Tools/NailIt/Dev Perf Build")]
    public static void BuildFromMenu() => Run(false);

    public static void Build() => Run(true, OutputDir, BuildOptions.Development);

    // Release (non-Development) build for the Steam depot: %USERPROFILE%\NailItBuilds\Steam. Dev-only perf tools are compiled out.
    static string SteamDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "NailItBuilds", "Steam");

    [MenuItem("Tools/NailIt/Steam Release Build")]
    public static void BuildSteamFromMenu() => Run(false, SteamDir, BuildOptions.None);

    public static void BuildSteam() => Run(true, SteamDir, BuildOptions.None);

    static void Run(bool exitWhenDone) => Run(exitWhenDone, OutputDir, BuildOptions.Development);

    static void Run(bool exitWhenDone, string dir, BuildOptions options)
    {
        string[] scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
        BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = scenes,
            target = BuildTarget.StandaloneWindows64,
            targetGroup = BuildTargetGroup.Standalone,
            locationPathName = Path.Combine(dir, "NailItOrFailIt.exe"),
            options = options,
        });

        // Unity's own "do not ship" folder stays out of the Steam depot.
        if (options == BuildOptions.None)
        {
            string burst = Path.Combine(dir, "NailItOrFailIt_BurstDebugInformation_DoNotShip");
            if (Directory.Exists(burst)) Directory.Delete(burst, true);
        }

        Debug.Log("[DEVPERF-BUILD] result=" + report.summary.result + " errors=" + report.summary.totalErrors +
                  " size=" + report.summary.totalSize / (1024 * 1024) + "MB time=" + report.summary.totalTime +
                  " version=" + PlayerSettings.bundleVersion + " options=" + options + " out=" + dir);
        if (exitWhenDone) EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
    }
}
