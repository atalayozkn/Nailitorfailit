using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Bubble over a traffic light: shows the colour and the seconds left and jiggles like a cartoon every time the
// light changes. Add it next to TrafficLights on the light prefab; it makes its own UI at runtime.
// It is drawn on the screen (not in the world) and follows the light: the gameplay camera looks almost straight
// down, so anything floating above the light in the world would sit above the top of the picture.
[RequireComponent(typeof(TrafficLights))]
public class TrafficLightPopup : MonoBehaviour
{
    [Header("Place")]
    [Tooltip("World point the bubble follows. Empty = the top lamp (Red Lamp), or the top of the light.")]
    [SerializeField] private Transform anchor;
    [Tooltip("Pixels above the anchor (at 1080p).")]
    [SerializeField] private float pixelOffset = 70f;
    [SerializeField] private float size = 1f;
    [Tooltip("Keeps the bubble inside the screen while the light itself is still in view.")]
    [SerializeField] private bool keepOnScreen = true;

    [Header("Text (English; Turkish comes from Strings_tr.txt)")]
    [SerializeField] private string redText = "RED";
    [SerializeField] private string yellowText = "YELLOW";
    [SerializeField] private string greenText = "GREEN";
    [SerializeField] private bool showSeconds = true;
    [Tooltip("Empty = TextMeshPro default font.")]
    [SerializeField] private TMP_FontAsset font;

    [Header("Colours")]
    [SerializeField] private Color redColor = new(0.9f, 0.15f, 0.12f);
    [SerializeField] private Color yellowColor = new(1f, 0.78f, 0.1f);
    [SerializeField] private Color greenColor = new(0.2f, 0.8f, 0.3f);

    [Header("Jiggle")]
    [SerializeField] private float popScale = 0.55f;
    [SerializeField] private float wobbleAngle = 16f;
    [SerializeField] private float settleSpeed = 5f;

    private static Canvas sharedCanvas;

    private TrafficLights lights;
    private RectTransform bubble;
    private Image background;
    private TextMeshProUGUI text;
    private Transform followed;
    private float sinceChange = 10f, sinceTick = 10f;
    private int lastSecond = -1;

    private void Awake()
    {
        lights = GetComponent<TrafficLights>();
        followed = anchor != null ? anchor : FindTopLamp();
        Build();
    }

    private void OnEnable()
    {
        lights.StateChanged += OnChanged;
        Localization.Changed += OnLanguageChanged;
        sinceChange = 0f;
        if (bubble != null) bubble.gameObject.SetActive(true);
    }

    private void OnDisable()
    {
        lights.StateChanged -= OnChanged;
        Localization.Changed -= OnLanguageChanged;
        if (bubble != null) bubble.gameObject.SetActive(false);
    }

    private void OnDestroy()
    {
        if (bubble != null) Destroy(bubble.gameObject);
    }

    private void OnChanged(TrafficLights.LightState s)
    {
        sinceChange = 0f;
        lastSecond = -1;
    }

    private void OnLanguageChanged() => lastSecond = -1; // redraw the text in the new language

    private Transform FindTopLamp()
    {
        Transform best = null;
        foreach (var r in GetComponentsInChildren<Renderer>())
            if (best == null || r.bounds.max.y > best.GetComponent<Renderer>().bounds.max.y) best = r.transform;
        foreach (Transform t in GetComponentsInChildren<Transform>())
            if (t.name == "K") return t; // the red lamp is the top one
        return best != null ? best : transform;
    }

    private static Canvas SharedCanvas()
    {
        if (sharedCanvas != null) return sharedCanvas;
        var go = new GameObject("TrafikIsigi_Popuplar");
        sharedCanvas = go.AddComponent<Canvas>();
        sharedCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        sharedCanvas.sortingOrder = 5; // above the world, below menus that use higher orders
        var scaler = go.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        return sharedCanvas;
    }

    private void Build()
    {
        var canvas = SharedCanvas();
        var root = new GameObject("Popup_" + name, typeof(RectTransform));
        bubble = root.GetComponent<RectTransform>();
        bubble.SetParent(canvas.transform, false);
        bubble.sizeDelta = new Vector2(170f, 100f);
        bubble.anchorMin = bubble.anchorMax = Vector2.zero; // positioned in canvas pixels from bottom left
        bubble.pivot = new Vector2(0.5f, 0f);

        var bg = new GameObject("Arkaplan", typeof(RectTransform));
        bg.transform.SetParent(bubble, false);
        Stretch(bg.GetComponent<RectTransform>());
        background = bg.AddComponent<Image>();
        background.raycastTarget = false;
        var outline = bg.AddComponent<Outline>();
        outline.effectColor = new Color(0f, 0f, 0f, 0.65f);
        outline.effectDistance = new Vector2(4f, -4f);

        var label = new GameObject("Yazi", typeof(RectTransform));
        label.transform.SetParent(bubble, false);
        Stretch(label.GetComponent<RectTransform>());
        text = label.AddComponent<TextMeshProUGUI>();
        if (font != null) text.font = font;
        text.alignment = TextAlignmentOptions.Center;
        text.fontStyle = FontStyles.Bold;
        text.fontSize = 40f;
        text.color = Color.white;
        text.outlineWidth = 0.25f;
        text.outlineColor = new Color32(0, 0, 0, 200);
        text.raycastTarget = false;

        Refresh();
    }

    private static void Stretch(RectTransform r)
    {
        r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
        r.offsetMin = Vector2.zero; r.offsetMax = Vector2.zero;
    }

    private void LateUpdate()
    {
        if (bubble == null) return;
        var cam = Camera.main;
        if (cam == null) return;

        // Follow the light on screen; hide while the light is behind the camera or out of view.
        Vector3 sp = cam.WorldToScreenPoint(followed.position);
        Vector3 basePoint = cam.WorldToScreenPoint(transform.position);
        bool inView = sp.z > 0f && OnScreen(sp) || basePoint.z > 0f && OnScreen(basePoint);
        if (bubble.gameObject.activeSelf != inView) bubble.gameObject.SetActive(inView);
        if (!inView) return;

        float k = sharedCanvas.transform.lossyScale.x; // screen pixels per canvas unit
        Vector2 pos = new Vector2(sp.x, sp.y) / Mathf.Max(0.0001f, k) + Vector2.up * pixelOffset;
        if (keepOnScreen)
        {
            Vector2 canvasSize = ((RectTransform)sharedCanvas.transform).sizeDelta;
            Vector2 half = bubble.sizeDelta * size * 0.5f;
            pos.x = Mathf.Clamp(pos.x, half.x + 10f, canvasSize.x - half.x - 10f);
            pos.y = Mathf.Clamp(pos.y, 10f, canvasSize.y - bubble.sizeDelta.y * size - 10f);
        }
        bubble.anchoredPosition = pos;

        float dt = Time.deltaTime;
        sinceChange += dt;
        sinceTick += dt;
        Refresh();

        // Cartoon jiggle: a big squash-and-stretch pop on every colour change, a small bump every second.
        float decay = Mathf.Exp(-sinceChange * settleSpeed);
        float pop = popScale * decay * Mathf.Cos(sinceChange * 18f);
        float tick = 0.12f * Mathf.Exp(-sinceTick * 10f);
        float angle = wobbleAngle * decay * Mathf.Sin(sinceChange * 22f);
        // Last seconds of red/green: a gentle shiver so the change does not come as a surprise.
        if (lights.State != TrafficLights.LightState.Yellow && lights.TimeLeft < 3f)
            angle += Mathf.Sin(Time.time * 40f) * 3f;
        bubble.localScale = new Vector3((1f + pop + tick) * size, (1f - pop * 0.6f + tick) * size, 1f);
        bubble.localRotation = Quaternion.Euler(0f, 0f, angle);
    }

    private static bool OnScreen(Vector3 sp) => sp.x >= 0f && sp.x <= Screen.width && sp.y >= 0f && sp.y <= Screen.height;

    private void Refresh()
    {
        var state = lights.State;
        string english = state == TrafficLights.LightState.Red ? redText : state == TrafficLights.LightState.Yellow ? yellowText : greenText;
        string label = Localization.T(english);
        background.color = state == TrafficLights.LightState.Red ? redColor : state == TrafficLights.LightState.Yellow ? yellowColor : greenColor;

        int seconds = Mathf.CeilToInt(lights.TimeLeft);
        if (seconds == lastSecond) return;
        if (lastSecond >= 0) sinceTick = 0f;
        lastSecond = seconds;
        text.text = showSeconds ? $"<size=60%>{label}</size>\n{seconds}" : label;
    }
}
