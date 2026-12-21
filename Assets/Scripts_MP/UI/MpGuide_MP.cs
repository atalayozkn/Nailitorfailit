using System.Collections.Generic;
using System.Reflection;
using Mirror;
using PlayerScripts;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

// A short card explaining the mode: Together and Compete each have two pages. Opens by itself the first time a player
// picks that mode in the menu (or, for someone who came in by invite, in the match). H reopens it on the Create / Join
// step and in the match, where nothing is paused underneath.
public class MpGuide_MP : MonoBehaviour
{
    private const string PrefabPath = "MpGuidePopup";
    // The demo has its own key: its card is longer (controls + Mixer), so a full-game player still sees it once.
    private static string SeenPrefix => DemoConfig.IsDemo ? "NIOFI.MpGuideDemo." : "NIOFI.MpGuide2.";
    private const float OpenDelay = 2f;
    private const string Hint = "Press H to read this again.";

    private static InfoPopupData together;
    private static InfoPopupData compete;

    private static MpGuide_MP instance;

    private InfoPopup popup;
    private int sceneHandle = -1;
    private float openAt = -1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        if (FindAnyObjectByType<MpGuide_MP>() != null) return;

        var go = new GameObject("MpGuide_MP");
        DontDestroyOnLoad(go);
        go.AddComponent<MpGuide_MP>();
    }

    private void Awake() => instance = this;

    // The menu calls this when a mode is picked.
    public static void ShowFirstTime(bool versus)
    {
        if (instance != null && PlayerPrefs.GetInt(SeenKey(versus), 0) == 0) instance.Open(versus);
    }

    private void Update()
    {
        if (!InMatch(out bool versus))
        {
            if (VersusMenuButton.ModeStepOpen && HPressed()) Open(VersusMenuButton.VersusLobbyPending);
            return;
        }

        Scene scene = SceneManager.GetActiveScene();
        if (scene.handle != sceneHandle)
        {
            sceneHandle = scene.handle;
            openAt = PlayerPrefs.GetInt(SeenKey(versus), 0) == 0 ? Time.unscaledTime + OpenDelay : -1f;
        }

        if (openAt > 0f && Time.unscaledTime >= openAt)
        {
            openAt = -1f;
            Open(versus);
            return;
        }

        if (HPressed()) Open(versus);
    }

    private static bool HPressed() => Keyboard.current != null && Keyboard.current.hKey.wasPressedThisFrame && !ChatUI.IsAnyOpen;

    // True while the local player stands in a level of a running multiplayer match.
    private static bool InMatch(out bool versus)
    {
        versus = false;
        if (!NetworkClient.active || NetworkClient.localPlayer == null) return false;
        if (NetworkClient.localPlayer.GetComponentInChildren<PlayerNetwork_MP>(true) == null) return false;

        string scene = SceneManager.GetActiveScene().name;
        versus = scene.StartsWith("Versus");
        return versus || scene.StartsWith("Level_");
    }

    private static string SeenKey(bool versus) => SeenPrefix + (versus ? "compete" : "together");

    public void Open(bool versus)
    {
        if (popup == null) popup = InfoPopup.Instance;
        if (popup == null)
        {
            GameObject prefab = Resources.Load<GameObject>(PrefabPath);
            if (prefab == null) { Debug.LogWarning($"[MP-GUIDE] Resources/{PrefabPath} missing."); return; }
            popup = Instantiate(prefab).GetComponent<InfoPopup>();
        }

        if (popup == null || popup.IsOpen) return;

        popup.SetHint(Hint);
        string key = SeenKey(versus);
        popup.Show(versus ? Compete() : Together(), () =>
        {
            PlayerPrefs.SetInt(key, 1);
            PlayerPrefs.Save();
        });
        Debug.Log($"[MP-GUIDE] shown ({(versus ? "compete" : "together")}).");
    }

    #region Pages

    private static InfoPopupData Together()
    {
        if (together != null) return together;

        var pages = new List<(string title, string body)>
        {
            ("Together - one house, one team", "Build one house <b>as a team</b> before the timer runs out.\n\nEvery finished room gives extra time and money."),
            ("Teamwork", "You share <b>one wallet</b> and one dog.\n\nPass materials to your teammate: press <b>X</b> and pick <b>Throw</b>."),
        };
        // Demo: no tutorial, so the co-op card also teaches the controls and the Demo Level's Mixer.
        if (DemoConfig.IsDemo) pages.AddRange(DemoPopups.GameplayPages);

        return together = Build(DemoConfig.IsDemo ? "mp_together_demo" : "mp_together", pages.ToArray());
    }

    private static InfoPopupData Compete()
    {
        if (compete != null) return compete;

        return compete = Build("mp_compete",
            ("Compete - build faster", "Each player builds their <b>own house</b>. Finish first to win.\n\nWhen the time is up, the higher percentage wins."),
            ("Sabotage", "Buy a bat and press <b>Q</b> to hit your rival or break their <b>generator</b>.\n\nRepair a broken generator with <b>E</b>."));
    }

    private static InfoPopupData Build(string id, params (string title, string body)[] pages)
    {
        var data = ScriptableObject.CreateInstance<InfoPopupData>();
        data.hideFlags = HideFlags.DontSave;

        var list = new List<InfoPopupData.Page>();
        foreach ((string title, string body) in pages) list.Add(new InfoPopupData.Page { title = title, body = body });

        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(InfoPopupData).GetField("popupId", Private)?.SetValue(data, id);
        typeof(InfoPopupData).GetField("pages", Private)?.SetValue(data, list.ToArray());
        return data;
    }

    #endregion
}
