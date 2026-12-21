using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

// Steam demo build: Tools > Demo > Build Demo (Windows) makes Builds/Demo/ with only the demo's scenes, the DEMO_BUILD
// define and steam_appid.txt set to the demo's App ID. The full game's build settings and defines are not touched.
// Tools > Demo > Demo Mode In Editor switches DEMO_BUILD on in the project, to try the demo in Play mode.
public static class DemoBuild
{
    private const string Define = "DEMO_BUILD";
    private const string OutputDir = "Builds/Demo";
    private const string ExeName = "NailItOrFailIt Demo.exe";
    private const string EditorToggleMenu = "Tools/Demo/Demo Mode In Editor";

    // Boot -> Menu (single player + co-op lobby) -> the demo level. Nothing else ships in the demo.
    private static readonly string[] Scenes =
    {
        "Assets/Scenes/BootScene.unity",
        "Assets/Scenes/MenuScene.unity",
        DemoConfig.LevelScenePath,
    };

    [MenuItem("Tools/Demo/Build Demo (Windows)")]
    public static void BuildWindows()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog("Demo build", "Unity is still compiling scripts or in Play mode. Wait until it finishes (or leave Play mode), then run Build Demo again.", "OK");
            return;
        }

        foreach (string scene in Scenes)
        {
            if (!File.Exists(scene))
            {
                Debug.LogError($"[DEMO] {scene} not found; demo build cancelled.");
                return;
            }
        }

        string outputPath = Path.Combine(OutputDir, ExeName);

        BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = Scenes,
            locationPathName = outputPath,
            target = BuildTarget.StandaloneWindows64,
            targetGroup = BuildTargetGroup.Standalone,
            options = BuildOptions.None,
            extraScriptingDefines = new[] { Define },
        });

        if (report.summary.result != BuildResult.Succeeded)
        {
            Debug.LogError($"[DEMO] Demo build failed: {report.summary.result} ({report.summary.totalErrors} errors).");
            return;
        }

        // SteamAppIdPostProcessor copied the full game's steam_appid.txt; the demo runs as its own app.
        File.WriteAllText(Path.Combine(OutputDir, "steam_appid.txt"), DemoConfig.DemoAppId.ToString());

        Debug.Log($"[DEMO] Demo build ready: {Path.GetFullPath(outputPath)} " +
                  $"({report.summary.totalSize / (1024 * 1024)} MB, App ID {DemoConfig.DemoAppId}). " +
                  "steam_appid.txt is only for local testing; leave it out of the Steam upload.");
        EditorUtility.RevealInFinder(outputPath);
    }

    [MenuItem(EditorToggleMenu)]
    private static void ToggleEditorDemoMode()
    {
        NamedBuildTarget target = NamedBuildTarget.Standalone;
        var defines = PlayerSettings.GetScriptingDefineSymbols(target).Split(';')
            .Where(d => !string.IsNullOrWhiteSpace(d)).ToList();

        if (defines.Contains(Define)) defines.Remove(Define);
        else defines.Add(Define);

        PlayerSettings.SetScriptingDefineSymbols(target, string.Join(";", defines));
        Debug.Log($"[DEMO] Demo mode in editor: {(defines.Contains(Define) ? "ON" : "OFF")} (scripts recompile). " +
                  "Turn it OFF before committing or building the full game.");
    }

    [MenuItem(EditorToggleMenu, true)]
    private static bool ToggleEditorDemoModeValidate()
    {
        Menu.SetChecked(EditorToggleMenu, PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.Standalone)
            .Split(';').Contains(Define));
        return true;
    }
}
