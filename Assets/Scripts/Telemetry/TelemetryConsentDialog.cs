using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Asked once, in the main menu: may the game send error reports? Changeable later in Settings.
public class TelemetryConsentDialog : MonoBehaviour
{
    private const string MenuScene = "MenuScene";

    private static readonly Color Brown = new Color(0.25f, 0.15f, 0.08f, 1f);
    private static readonly Color Cream = new Color(0.97f, 0.89f, 0.74f, 1f);
    private static readonly Color Orange = new Color(0.93f, 0.60f, 0.20f, 1f);
    private static readonly Color Grey = new Color(0.55f, 0.46f, 0.38f, 1f);

    private GameObject root;

    private void Update()
    {
        if (root != null || TelemetryConsent.Asked || SceneManager.GetActiveScene().name != MenuScene) return;
        Build();
        CursorManager.Show(this);
    }

    private void Answer(bool allow)
    {
        TelemetryConsent.Set(allow);
        CursorManager.Release(this);
        Destroy(root);
    }

    private void Build()
    {
        root = new GameObject("TelemetryConsent", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        root.transform.SetParent(transform, false);

        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 600;

        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        Box("Dim", root.transform, new Color(0f, 0f, 0f, 0.7f), Vector2.zero, Vector2.one);
        Image frame = Box("Frame", root.transform, Brown, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
        frame.rectTransform.sizeDelta = new Vector2(960f, 520f);
        Image panel = Box("Panel", frame.transform, Cream, Vector2.zero, Vector2.one);
        panel.rectTransform.offsetMin = new Vector2(10f, 10f);
        panel.rectTransform.offsetMax = new Vector2(-10f, -10f);

        Text("Title", panel.transform, "Help us fix bugs?", 52f, FontStyles.Bold, Brown, new Vector2(0.05f, 0.76f), new Vector2(0.95f, 0.95f));
        Text("Body", panel.transform,
            "If you agree, the game sends error reports, warnings and performance numbers (frame rate, ping, graphics card) to the developers. Your name and Steam ID are removed.\n\nYou can change this any time in Settings.",
            30f, FontStyles.Normal, Brown, new Vector2(0.08f, 0.28f), new Vector2(0.92f, 0.74f));

        Button(panel.transform, "No thanks", Grey, new Vector2(0.08f, 0.07f), new Vector2(0.46f, 0.23f), () => Answer(false));
        Button(panel.transform, "Send reports", Orange, new Vector2(0.54f, 0.07f), new Vector2(0.92f, 0.23f), () => Answer(true));
    }

    private static Image Box(string name, Transform parent, Color color, Vector2 min, Vector2 max)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var image = go.GetComponent<Image>();
        image.color = color;
        var rect = image.rectTransform;
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return image;
    }

    private static TextMeshProUGUI Text(string name, Transform parent, string value, float size, FontStyles style, Color color, Vector2 min, Vector2 max)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var text = go.GetComponent<TextMeshProUGUI>();
        text.text = value;
        text.fontSize = size;
        text.enableAutoSizing = true;
        text.fontSizeMin = size * 0.6f;
        text.fontSizeMax = size;
        text.fontStyle = style;
        text.color = color;
        text.alignment = TextAlignmentOptions.Center;
        text.raycastTarget = false;
        var rect = text.rectTransform;
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return text;
    }

    private static void Button(Transform parent, string label, Color color, Vector2 min, Vector2 max, UnityEngine.Events.UnityAction onClick)
    {
        Image image = Box(label, parent, color, min, max);
        image.gameObject.AddComponent<UnityEngine.UI.Button>().onClick.AddListener(onClick);
        Text("Label", image.transform, label, 34f, FontStyles.Bold, Color.white, Vector2.zero, Vector2.one);
    }
}
