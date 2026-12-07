using Mirror;
using PlayerScripts;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// The Compete end screen: one picture (Resources/UI/VersusResult) with the winner's board on the left and the loser's on
// the right, plus the texts and buttons drawn on top. Built in code like the rest of the versus HUD. On a draw the local
// player stands on the left.
public class VersusResultScreen : MonoBehaviour
{
    private const string ArtPath = "UI/VersusResult";
    private const float ArtWidth = 1920f;
    private const float ArtHeight = 1012.5f;

    private static readonly Color Brown = new Color(0.23f, 0.13f, 0.07f, 1f);
    private static readonly Color Orange = new Color(0.93f, 0.55f, 0.17f, 1f);
    private static readonly Color Grey = new Color(0.55f, 0.46f, 0.38f, 1f);

    private static VersusResultScreen current;

    public static bool IsOpen => current != null;

    private RectTransform art;
    private TMP_FontAsset font;

    // False when the picture is missing: the caller keeps its plain text banner then.
    public static bool Show(VersusMatch match, TMP_FontAsset font)
    {
        Sprite sprite = Resources.Load<Sprite>(ArtPath);
        if (sprite == null)
        {
            Debug.LogWarning($"[VERSUS] Resources/{ArtPath} missing, no result screen.");
            return false;
        }

        GameObject root = new GameObject("VersusResultScreen", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        root.transform.SetParent(match.transform, false);

        Canvas canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 400; // above the game HUD, below the info card

        CanvasScaler scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

        current = root.AddComponent<VersusResultScreen>();
        current.font = font;
        current.Build(match, sprite);
        return true;
    }

    private void Build(VersusMatch match, Sprite sprite)
    {
        // Also swallows clicks meant for whatever lies under the screen.
        Image dim = NewImage("Dim", transform, new Color(0f, 0f, 0f, 0.7f));
        dim.rectTransform.anchorMin = Vector2.zero;
        dim.rectTransform.anchorMax = Vector2.one;
        dim.rectTransform.offsetMin = dim.rectTransform.offsetMax = Vector2.zero;

        Image picture = NewImage("Art", transform, Color.white);
        picture.sprite = sprite;
        picture.raycastTarget = false;
        art = picture.rectTransform;
        art.sizeDelta = new Vector2(ArtWidth, ArtHeight);

        int winner = match.Winner;
        int local = match.LocalSideIndex();
        bool draw = winner == VersusMatch.Draw;
        int left = draw ? Mathf.Max(0, local) : winner;
        int right = 1 - left;

        string title = draw ? "DRAW"
            : local < 0 ? match.GetSide(winner).label + " WINS"
            : winner == local ? "NAIL IT" : "FAIL IT";

        // Positions are fractions of the picture, measured on the art (bottom-left origin).
        Text("Title", title, 0.516f, 0.742f, new Vector2(600f, 130f), 110f, Color.white, 0f);
        Side(match, left, local, new Vector2(0.247f, 0.570f), new Vector2(0.256f, 0.305f), 5f);
        Side(match, right, local, new Vector2(0.783f, 0.590f), new Vector2(0.780f, 0.315f), -1f);

        Buttons();
    }

    private void Side(VersusMatch match, int index, int local, Vector2 ribbon, Vector2 board, float tilt)
    {
        VersusMatch.Side side = match.GetSide(index);
        string who = index == local ? "YOU" : local >= 0 ? "RIVAL" : side.label;
        int percent = Mathf.FloorToInt(Mathf.Clamp01(side.percent) * 100f);

        Text("Name", who, ribbon.x, ribbon.y, new Vector2(320f, 70f), 58f, Color.white, tilt);
        Text("Percent", percent + "%", board.x, board.y + 0.03f, new Vector2(440f, 190f), 150f, side.color, tilt);
        Text("Caption", "House built", board.x, board.y - 0.1f, new Vector2(440f, 70f), 46f, Color.white, tilt);
    }

    private void Buttons()
    {
        var manager = NetworkManager.singleton as LobbyNetworkManager;

        if (!NetworkModeHelper.IsNetworked)
        {
            // The scene opened on its own (quick check without a session).
            Button("Play again", 0.36f, true, () => SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex));
            Button("Main menu", 0.24f, true, () => SceneManager.LoadScene("MenuScene"));
            return;
        }

        // The first two move everybody, so only the host can press them.
        bool host = NetworkServer.active && manager != null;
        Button(host ? "Play again" : "Play again (host)", 0.41f, host, () => manager.HostReplayLevel());
        Button(host ? "Back to lobby" : "Back to lobby (host)", 0.31f, host, () => manager.HostReturnToLobby());
        Button("Main menu", 0.21f, manager != null, () => manager.LeaveMatch());
    }

    private void Update()
    {
        // Every frame: closing the chat or the emote wheel under this screen would lock the mouse and free the player again.
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        PlayerInteractionHandler handler = NetworkModeHelper.LocalHandler();
        if (handler != null && handler.TryGetComponent(out PlayerMovement movement)) movement.SetActivity(false);
    }

    private void OnDestroy()
    {
        if (current == this) current = null;
    }

    #region UI

    private static Image NewImage(string name, Transform parent, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);

        Image image = go.GetComponent<Image>();
        image.color = color;
        return image;
    }

    private TextMeshProUGUI Text(string name, string value, float x, float y, Vector2 size, float fontSize, Color color, float tilt)
    {
        TextMeshProUGUI text = Label(name, art, value, fontSize, color);

        RectTransform rect = text.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(x, y);
        rect.sizeDelta = size;
        rect.localRotation = Quaternion.Euler(0f, 0f, tilt);

        TextOutline.Attach(text, 3f, Brown);
        return text;
    }

    // One line that shrinks to fit: the Turkish texts are longer than the English ones.
    private TextMeshProUGUI Label(string name, Transform parent, string value, float fontSize, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);

        TextMeshProUGUI text = go.AddComponent<TextMeshProUGUI>();
        if (font != null) text.font = font;
        text.fontStyle = FontStyles.Bold;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.enableAutoSizing = true;
        text.fontSizeMin = fontSize * 0.4f;
        text.fontSizeMax = fontSize;
        text.color = color;
        text.raycastTarget = false;
        text.text = value;
        return text;
    }

    private void Button(string label, float y, bool usable, System.Action action)
    {
        Image rim = NewImage(label, art, Brown);
        RectTransform rect = rim.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.518f, y);
        rect.sizeDelta = new Vector2(380f, 84f);

        Image face = NewImage("Face", rect, usable ? Orange : Grey);
        face.raycastTarget = false;
        face.rectTransform.anchorMin = Vector2.zero;
        face.rectTransform.anchorMax = Vector2.one;
        face.rectTransform.offsetMin = new Vector2(7f, 7f);
        face.rectTransform.offsetMax = new Vector2(-7f, -7f);

        TextMeshProUGUI text = Label("Label", face.rectTransform, label, 40f, Color.white);
        text.rectTransform.anchorMin = Vector2.zero;
        text.rectTransform.anchorMax = Vector2.one;
        text.rectTransform.offsetMin = new Vector2(12f, 0f);
        text.rectTransform.offsetMax = new Vector2(-12f, 0f);

        Button button = rim.gameObject.AddComponent<Button>();
        button.targetGraphic = face;
        button.interactable = usable;
        button.onClick.AddListener(() =>
        {
            Debug.Log($"[VERSUS] '{label}' pressed.");
            // A selected button would be pressed again by Space / Enter.
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            action();
        });
    }

    #endregion
}
