using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Demo build only: the Single Player button of the main menu starts the demo level right away, instead of opening
// the Tutorial / Level select step. Co-op keeps its lobby (its level picker is locked in MpLevelSelectUI).
public static class DemoMenuSetup
{
    private const string MenuScene = "MenuScene";
    private const string SinglePlayerButtonName = "Button_SinglePlayer";
    private const string LogoName = "Title_Image";
    private const string BadgeName = "DemoBadge";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Init()
    {
        if (!DemoConfig.IsDemo) return;

        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        Install(SceneManager.GetActiveScene());
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Install(scene);

    private static void Install(Scene scene)
    {
        if (scene.name != MenuScene) return;

        AddDemoBadge(scene);

        Button singlePlayer = FindButton(scene, SinglePlayerButtonName);
        if (singlePlayer == null)
        {
            Debug.LogWarning($"[DEMO] '{SinglePlayerButtonName}' not found in {MenuScene}; Single Player opens the normal menu.");
            return;
        }

        // Switch off the authored listeners (they open Buttons_AfterStart) and start the demo level instead.
        for (int i = 0; i < singlePlayer.onClick.GetPersistentEventCount(); i++)
            singlePlayer.onClick.SetPersistentListenerState(i, UnityEngine.Events.UnityEventCallState.Off);

        singlePlayer.onClick.RemoveListener(StartDemoLevel);
        singlePlayer.onClick.AddListener(StartDemoLevel);
    }

    private static void StartDemoLevel()
    {
        if (GameManager.Instance != null) GameManager.Instance.PlayLevel(DemoConfig.LevelIndex);
    }

    private static Button FindButton(Scene scene, string name)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Button button in root.GetComponentsInChildren<Button>(true))
            {
                if (button.name == name) return button;
            }
        }

        return null;
    }

    // "DEMO" stamped on the bottom right corner of the game logo.
    private static void AddDemoBadge(Scene scene)
    {
        Transform logo = FindTransform(scene, LogoName);
        if (logo == null)
        {
            Debug.LogWarning($"[DEMO] '{LogoName}' not found in {MenuScene}; no DEMO badge on the logo.");
            return;
        }
        if (logo.Find(BadgeName) != null) return;

        TMP_Text fontSource = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            fontSource = root.GetComponentInChildren<TMP_Text>(true);
            if (fontSource != null) break;
        }

        var go = new GameObject(BadgeName, typeof(RectTransform));
        go.layer = logo.gameObject.layer;
        var rect = (RectTransform)go.transform;
        rect.SetParent(logo, false);
        rect.anchorMin = new Vector2(0.55f, -0.05f);
        rect.anchorMax = new Vector2(1.05f, 0.3f);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        rect.localRotation = Quaternion.Euler(0f, 0f, 8f);

        var text = go.AddComponent<TextMeshProUGUI>();
        if (fontSource != null) text.font = fontSource.font;
        text.text = "DEMO";
        text.alignment = TextAlignmentOptions.Center;
        text.fontStyle = FontStyles.Bold;
        text.enableAutoSizing = true;
        text.fontSizeMin = 10f;
        text.fontSizeMax = 300f;
        text.color = new Color(1f, 0.82f, 0.2f, 1f);
        text.outlineColor = new Color32(60, 32, 16, 255);
        text.outlineWidth = 0.25f;
        text.raycastTarget = false;
    }

    private static Transform FindTransform(Scene scene, string name)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == name) return t;
            }
        }

        return null;
    }
}
