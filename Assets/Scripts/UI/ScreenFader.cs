using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Fade in / fade out only when the scene changes: GameSceneManager fades out to black before it loads, and the new scene
// fades in from black. Buttons that only switch panels (main menu, pause menu, lobby) never fade.
// Everything runs on unscaled time, so it also works in the paused state.
public class ScreenFader : MonoBehaviour
{
    private const float SceneFadeIn = 1f;
    private const string BootScene = "BootScene";

    private static ScreenFader instance;

    // Not used any more (panel switches do not fade at all); kept because MpMenuSwitch_MP still sets it.
    public static System.Func<bool, bool> QuietPanelSwitch;

    private Image black;
    private Coroutine fadeRoutine;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Init()
    {
        if (instance != null) return;

        var go = new GameObject("ScreenFader");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<ScreenFader>();
    }

    // Fades the screen to black. Yield it before starting a scene load; the next scene fades back in on its own.
    public static IEnumerator FadeOut(float duration = 1f)
    {
        if (instance == null) yield break;
        yield return instance.FadeBlack(0f, 1f, duration);
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;

        var canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32000;

        black = NewImage("Black");
        black.color = new Color(0f, 0f, 0f, 0f);
    }

    private Image NewImage(string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(transform, false);
        Stretch((RectTransform)go.transform);
        var image = go.AddComponent<Image>();
        image.raycastTarget = false;
        return image;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;
    private void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single || scene.name == BootScene) return;

        BlackThenFadeIn(SceneFadeIn);
    }

    // Black right now, then fades away. Restarting it replaces a fade that is still running.
    private void BlackThenFadeIn(float duration)
    {
        if (fadeRoutine != null) StopCoroutine(fadeRoutine);
        black.color = Color.black;
        fadeRoutine = StartCoroutine(FadeBlack(1f, 0f, duration));
    }

    private IEnumerator FadeBlack(float from, float to, float duration)
    {
        for (float t = 0f; t < duration; t += Mathf.Min(Time.unscaledDeltaTime, 0.05f))
        {
            black.color = new Color(0f, 0f, 0f, Mathf.SmoothStep(from, to, t / duration));
            yield return null;
        }

        black.color = new Color(0f, 0f, 0f, to);
    }
}
