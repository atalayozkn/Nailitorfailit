using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Top-of-screen versus HUD: one completion bar per player and the result banner. The two bars mirror each other on both
// sides of the match timer (same height as it) and fill towards it. Built in code so the shared player HUD prefabs stay
// untouched. The bar length is always the real percent.
public class VersusHud : MonoBehaviour
{
    private const float BarWidth = 450f;
    private const float BarHeight = 66f;
    private const float CentreGap = 172f;   // from the screen centre to each bar: the timer plate sits in between
    private const float TopOffset = 34f;    // bar centre = timer centre
    private const float Rim = 6f;
    private const float TrackInset = 12f;
    private const float ResultDelay = 2f;   // the banner alone first, so the last moment of the match is seen

    private static readonly Color RimColor = new Color(0.23f, 0.13f, 0.07f, 1f);
    private static readonly Color PlateColor = new Color(0.98f, 0.82f, 0.52f, 1f);
    private static readonly Color TrackColor = new Color(0.40f, 0.26f, 0.15f, 1f);

    private static Sprite rounded;

    private VersusMatch match;
    private RectTransform[] fills;
    private TextMeshProUGUI[] names;
    private TextMeshProUGUI[] percents;
    private int[] shownPercent;
    private string[] shownName;
    private TextMeshProUGUI banner;
    private TMP_FontAsset font;
    private float resultAt = -1f;

    public static void Create(VersusMatch match)
    {
        GameObject root = new GameObject("VersusHud", typeof(Canvas), typeof(CanvasScaler));
        root.transform.SetParent(match.transform, false);

        Canvas canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;

        CanvasScaler scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        root.AddComponent<VersusHud>().Build(match);
    }

    private void Build(VersusMatch owner)
    {
        match = owner;
        fills = new RectTransform[match.SideCount];
        names = new TextMeshProUGUI[match.SideCount];
        percents = new TextMeshProUGUI[match.SideCount];
        shownPercent = new int[match.SideCount];
        shownName = new string[match.SideCount];

        CurrencyText existing = FindFirstObjectByType<CurrencyText>(FindObjectsInactive.Include);
        font = existing != null ? existing.GetComponentInChildren<TextMeshProUGUI>(true)?.font : null;

        for (int i = 0; i < match.SideCount; i++)
        {
            bool left = i == 0;

            RectTransform rim = Panel("Bar_" + i, transform, RimColor, 1f);
            rim.anchorMin = rim.anchorMax = new Vector2(0.5f, 1f);
            rim.pivot = new Vector2(left ? 1f : 0f, 1f);
            rim.anchoredPosition = new Vector2(left ? -CentreGap : CentreGap, -TopOffset);
            rim.sizeDelta = new Vector2(BarWidth, BarHeight);

            RectTransform plate = Panel("Plate", rim, PlateColor, 1.2f);
            Inset(plate, Rim);

            RectTransform track = Panel("Track", plate, TrackColor, 1.8f);
            Inset(track, TrackInset - Rim);

            RectTransform fill = Panel("Fill", track, match.GetSide(i).color, 1.8f);
            fill.offsetMin = fill.offsetMax = Vector2.zero;
            fills[i] = fill;

            RectTransform gloss = Panel("Gloss", fill, new Color(1f, 1f, 1f, 0.28f), 3f);
            gloss.anchorMin = new Vector2(0f, 0.55f);
            gloss.anchorMax = new Vector2(1f, 0.92f);
            gloss.offsetMin = new Vector2(6f, 0f);
            gloss.offsetMax = new Vector2(-6f, 0f);

            // Name at the outer end, percent at the end next to the timer.
            names[i] = Label("Name", track, font, 28f, left ? TextAlignmentOptions.Left : TextAlignmentOptions.Right);
            percents[i] = Label("Percent", track, font, 30f, left ? TextAlignmentOptions.Right : TextAlignmentOptions.Left);
            shownPercent[i] = -1;
        }

        banner = Text("Result", transform, font, 96f);
        banner.rectTransform.anchorMin = banner.rectTransform.anchorMax = new Vector2(0.5f, 0.62f);
        banner.rectTransform.sizeDelta = new Vector2(1400f, 160f);
        banner.gameObject.SetActive(false);
    }

    private void LateUpdate()
    {
        if (match == null) return;

        int local = match.LocalSideIndex();

        for (int i = 0; i < fills.Length; i++)
        {
            VersusMatch.Side side = match.GetSide(i);
            float percent = Mathf.Clamp01(side.percent);

            // Both fill from the outer edge towards the timer.
            fills[i].gameObject.SetActive(percent > 0.001f);
            float shown = Mathf.Max(percent, 0.06f); // a sliver narrower than its rounded ends would look broken
            fills[i].anchorMin = new Vector2(i == 0 ? 0f : 1f - shown, 0f);
            fills[i].anchorMax = new Vector2(i == 0 ? shown : 1f, 1f);

            string who = i == local ? "YOU" : local >= 0 ? "RIVAL" : side.label;
            if (shownName[i] != who) { shownName[i] = who; names[i].text = who; }

            int whole = Mathf.FloorToInt(percent * 100f);
            if (shownPercent[i] != whole) { shownPercent[i] = whole; percents[i].text = whole + "%"; }
        }

        int winner = match.Winner;
        if (winner == VersusMatch.NoWinner)
        {
            if (banner.gameObject.activeSelf) banner.gameObject.SetActive(false);
            return;
        }

        banner.gameObject.SetActive(true);
        banner.text = winner == VersusMatch.Draw ? "DRAW"
            : local < 0 ? match.GetSide(winner).label + " WINS"
            : winner == local ? "NAIL IT" : "FAIL IT";

        if (resultAt < 0f) resultAt = Time.unscaledTime + ResultDelay;
        if (Time.unscaledTime < resultAt || VersusResultScreen.IsOpen) return;

        // The result screen replaces the bars and the banner. Without its picture they simply stay.
        if (VersusResultScreen.Show(match, font)) gameObject.SetActive(false);
        else resultAt = float.MaxValue;
    }

    private static RectTransform Panel(string name, Transform parent, Color color, float sharpness)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);

        Image image = go.GetComponent<Image>();
        image.sprite = Rounded();
        image.type = Image.Type.Sliced;
        image.pixelsPerUnitMultiplier = sharpness; // higher = smaller corner radius
        image.color = color;
        image.raycastTarget = false;

        return (RectTransform)go.transform;
    }

    // A white square with round corners, stretched as a 9-slice.
    private static Sprite Rounded()
    {
        if (rounded != null) return rounded;

        const int Size = 64;
        const float Radius = 28f;
        var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };

        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
        {
            float dx = Mathf.Max(Radius - (x + 0.5f), (x + 0.5f) - (Size - Radius), 0f);
            float dy = Mathf.Max(Radius - (y + 0.5f), (y + 0.5f) - (Size - Radius), 0f);
            float alpha = Mathf.Clamp01(Radius - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
            texture.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
        }

        texture.Apply();
        float border = Radius + 1f;
        rounded = Sprite.Create(texture, new Rect(0, 0, Size, Size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(border, border, border, border));
        rounded.hideFlags = HideFlags.DontSave;
        return rounded;
    }

    private static TextMeshProUGUI Label(string name, Transform parent, TMP_FontAsset font, float size, TextAlignmentOptions alignment)
    {
        TextMeshProUGUI text = Text(name, parent, font, size);
        RectTransform rect = text.rectTransform;
        Stretch(rect);
        rect.offsetMin = new Vector2(16f, 0f);
        rect.offsetMax = new Vector2(-16f, 0f);
        text.alignment = alignment;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        TextOutline.Attach(text, 2f, RimColor);
        return text;
    }

    private static TextMeshProUGUI Text(string name, Transform parent, TMP_FontAsset font, float size)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);

        TextMeshProUGUI text = go.AddComponent<TextMeshProUGUI>();
        if (font != null) text.font = font;
        text.fontSize = size;
        text.fontStyle = FontStyles.Bold;
        text.alignment = TextAlignmentOptions.Center;
        text.color = Color.white;
        text.raycastTarget = false;

        return text;
    }

    private static void Inset(RectTransform rect, float by)
    {
        Stretch(rect);
        rect.offsetMin = new Vector2(by, by);
        rect.offsetMax = new Vector2(-by, -by);
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }
}
