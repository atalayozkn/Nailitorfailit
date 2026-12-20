using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Makes the singleplayer menus and the multiplayer menu / lobby usable with a gamepad. Spawns itself, so no scene, prefab or menu script has to be edited.
//   Stick / D-pad : move between buttons        A     : press the selected button (Unity's own UI input does this)
//   B             : back / resume               Start : resume from the pause menu
//   Right stick   : point at an emote while the emote wheel is open (it changes no inventory slot then)
//   A             : skip the score list at the end of a level
// Nothing changes while the mouse is used: buttons are only selected after the gamepad was touched.
// Inside a multiplayer match only the emote wheel and the score list are handled: the match has its own pause, chat and cursor scripts.
//
// Runs after the EventSystem (-1000), which presses the selected button, and before the player scripts (0).
[DefaultExecutionOrder(-900)]
public class MenuGamepadNavigation : MonoBehaviour
{
    // Screens drawn above the normal menus block everything under them: settings 400, info pop-up 500, consent dialog 600.
    private const int ModalSortingOrder = 300;
    private const string NoticeCanvas = "MpNoticeCanvas";
    // Above those screens, below the boot sequence (1000) and the screen fader (32000).
    private const int FrameSortingOrder = 700;
    private const float RelinkInterval = 0.25f;
    private const float MouseGraceTime = 0.3f;
    // A is also the hammer. A screen that opens by itself (end of the level, info pop-up) takes no press for this long,
    // or the last hammer blow would already press its first button.
    private const float PressGuardTime = 0.5f;
    private const int HistorySize = 16;

    private static readonly Func<Button, bool> ResumeMatch = IsResume;
    private static readonly Func<Button, bool> BackMatch = IsBack;

    private static readonly Color FrameColor = new Color(1f, 0.87f, 0.2f, 1f);
    private static readonly Color FrameEdgeColor = new Color(0.16f, 0.08f, 0.03f, 1f);

    private static MenuGamepadNavigation instance;

    // A singleplayer screen with buttons, or the score list before its buttons appear. PlayerMovement ignores its input
    // then. The emote wheel does not count. Always false inside a multiplayer match.
    public static bool MenuOpen => instance != null && (instance.scope.Count > 0 || instance.IsScoreListOpen);
    private bool IsScoreListOpen => !InMatch() && tally != null && tally.isActiveAndEnabled;

    private Selectable[] buffer = new Selectable[128];
    private readonly List<Selectable> scope = new List<Selectable>();   // controls of the screen on top
    private readonly List<Selectable> history = new List<Selectable>(); // so closing Settings returns to the Settings button
    private readonly Vector3[] corners = new Vector3[4];

    private Selectable lastSelected;
    private bool usingGamepad;
    private bool wasOpen;
    private bool pauseWasOpen;
    private bool backArmed;
    private float lastGamepadTime = -10f;
    private float nextRelinkTime;
    private int linkedSignature;

    private GameObject frameRoot;
    private readonly RectTransform[] frameEdges = new RectTransform[8]; // 0-3 dark border, 4-7 bright line

    private EmoteTab[] wheelTabs = Array.Empty<EmoteTab>();

    private PlayerMovement player;
    private InputAction emoteAction, nextSlotAction, previousSlotAction;
    private bool slotsBlocked;
    private float nextPlayerSearch;

    private ScoreTallyUI tally;
    private TMP_Text tallyHint;
    private bool hintShowsGamepad;
    private float pressAllowedTime;
    private float skipAllowedTime;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AutoSpawn()
    {
        if (FindAnyObjectByType<MenuGamepadNavigation>(FindObjectsInactive.Include) != null) return;
        new GameObject("MenuGamepadNavigation").AddComponent<MenuGamepadNavigation>();
    }

    private void Awake()
    {
        instance = this;
        DontDestroyOnLoad(gameObject);
        BuildFrame();
    }

    private void Update()
    {
        Gamepad pad = Gamepad.current;
        GuardSlots(pad);

        if (InMatch())
        {
            scope.Clear();
            Forget();
            DetectDevice(pad);
            UpdateEmoteWheel(pad);
            UpdateScoreList(pad);
            return;
        }

        bool submitted = pad != null && pad.buttonSouth.wasPressedThisFrame && wasOpen && usingGamepad && lastSelected != null;
        if (submitted) SfxBootstrap.PlayClick();

        DetectDevice(pad);
        CollectScope();

        if (scope.Count > 0 && pad != null && HandleButtons(pad)) CollectScope();

        if (scope.Count == 0)
        {
            if (wasOpen) Forget();
            UpdateEmoteWheel(pad);
            UpdateScoreList(pad);
            return;
        }

        if (!wasOpen)
        {
            bool openedByPlayer = pad != null && pad.startButton.isPressed;
            pressAllowedTime = openedByPlayer ? 0f : Time.unscaledTime + PressGuardTime;
        }

        // Without a selection A does nothing.
        if (usingGamepad && Time.unscaledTime >= pressAllowedTime) KeepSelection();
        wasOpen = true;
        pauseWasOpen = FindButton(ResumeMatch) != null;
    }

    // The lobby is a network session too, but it lives in the menu scene and its buttons are wanted.
    private static bool InMatch()
    {
        return NetworkModeHelper.IsNetworked && SceneManager.GetActiveScene().name != LobbyNetworkManager.MenuSceneName;
    }

    private void LateUpdate()
    {
        bool show = usingGamepad && lastSelected != null && scope.Contains(lastSelected) && lastSelected.IsActive() && IsSelected(lastSelected);
        if (frameRoot.activeSelf != show) frameRoot.SetActive(show);
        if (show) PlaceFrame(lastSelected);
    }

    #region DEVICE

    private void DetectDevice(Gamepad pad)
    {
        if (pad != null && IsTouched(pad))
        {
            usingGamepad = true;
            lastGamepadTime = Time.unscaledTime;
            return;
        }

        // Freeing the cursor can report a small mouse movement of its own, hence the grace time.
        if (!usingGamepad || Mouse.current == null || Time.unscaledTime - lastGamepadTime < MouseGraceTime) return;
        bool mouseUsed = Mouse.current.delta.ReadValue().sqrMagnitude > 16f || Mouse.current.leftButton.wasPressedThisFrame;
        if (!mouseUsed) return;

        usingGamepad = false;
        Deselect();
    }

    private static bool IsSelected(Selectable item)
    {
        EventSystem system = EventSystem.current;
        return system != null && item != null && system.currentSelectedGameObject == item.gameObject;
    }

    // Unity's UI input keeps moving from (and pressing) whatever is selected, so nothing may stay selected without a menu.
    private void Deselect()
    {
        if (IsSelected(lastSelected)) EventSystem.current.SetSelectedGameObject(null);
        lastSelected = null;
    }

    private static bool IsTouched(Gamepad pad)
    {
        return pad.leftStick.ReadValue().sqrMagnitude > 0.25f
            || pad.rightStick.ReadValue().sqrMagnitude > 0.25f
            || pad.dpad.ReadValue().sqrMagnitude > 0.25f
            || pad.buttonSouth.isPressed || pad.buttonEast.isPressed || pad.buttonWest.isPressed || pad.buttonNorth.isPressed
            || pad.startButton.isPressed;
    }

    #endregion

    #region MENU BUTTONS

    // Returns true when it pressed a button, the open screen may have changed then.
    private bool HandleButtons(Gamepad pad)
    {
        if (!wasOpen) return false;

        // Only when it was open before this frame: the press that opened the pause menu must not close it again.
        if (pauseWasOpen && pad.startButton.wasPressedThisFrame) return Press(FindButton(ResumeMatch));

        // On release: B is also Jump, a held B must not reach the game once the menu is gone.
        if (pad.buttonEast.wasPressedThisFrame) backArmed = true;
        if (!backArmed || !pad.buttonEast.wasReleasedThisFrame) return false;

        backArmed = false;
        Button back = FindButton(BackMatch);
        return Press(back != null ? back : FindButton(ResumeMatch));
    }

    private static bool Press(Button button)
    {
        if (button == null || EventSystem.current == null) return false;
        SfxBootstrap.PlayClick();
        ExecuteEvents.Execute(button.gameObject, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
        return true;
    }

    private Button FindButton(Func<Button, bool> match)
    {
        foreach (Selectable item in scope)
        {
            if (item is Button button && match(button)) return button;
        }
        return null;
    }

    private static bool IsResume(Button button) => Calls(button, nameof(PauseMenu.Resume));

    private static bool IsBack(Button button)
    {
        return button.name.IndexOf("Back", StringComparison.OrdinalIgnoreCase) >= 0
            || Calls(button, nameof(MainMenu.SwitchToMainTab));
    }

    private static bool Calls(Button button, string method)
    {
        for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
        {
            if (button.onClick.GetPersistentMethodName(i) == method) return true;
        }
        return false;
    }

    private void Forget()
    {
        wasOpen = false;
        pauseWasOpen = false;
        backArmed = false;
        Deselect();
        if (history.Count > 0) history.Clear();
    }

    #endregion

    #region SELECTION

    private void CollectScope()
    {
        scope.Clear();
        // A locked cursor means no screen with buttons is open. A free one proves nothing, the visible buttons decide.
        if (!CursorManager.IsVisible && Cursor.lockState == CursorLockMode.Locked) return;

        if (buffer.Length < Selectable.allSelectableCount) buffer = new Selectable[Selectable.allSelectableCount * 2];
        int count = Selectable.AllSelectablesNoAlloc(buffer);
        int topLayer = 0;

        for (int i = 0; i < count; i++)
        {
            Selectable item = buffer[i];
            // Text fields are skipped: they need a keyboard and would swallow the stick once selected.
            if (item == null || !(item is Button || item is Toggle || item is Slider)) continue;
            if (!item.IsActive() || !item.IsInteractable() || IsHidden(item)) continue;

            Canvas canvas = item.GetComponentInParent<Canvas>();
            if (canvas == null) continue;
            int order = canvas.rootCanvas.sortingOrder;
            int layer = order >= ModalSortingOrder ? order : 0;

            // The brown notices (MpNotice_MP) are buttons only so that they can be clicked away. Counted as a screen, they
            // would hold the player still for as long as they show.
            if (layer > 0 && canvas.rootCanvas.name == NoticeCanvas) continue;

            // Sliders outside the settings are HUD bars (stamina, dog).
            if (item is Slider && layer == 0) continue;
            if (layer < topLayer) continue;
            if (layer > topLayer)
            {
                scope.Clear();
                topLayer = layer;
            }
            scope.Add(item);
        }
    }

    // What the mouse cannot click, the gamepad must not select. The lobby's colour panel, for one, is never switched off:
    // outside the lobby it is only made transparent through its CanvasGroup, in the main menu and in the levels.
    private static bool IsHidden(Selectable item)
    {
        for (Transform node = item.transform; node != null; node = node.parent)
        {
            if (!node.TryGetComponent(out CanvasGroup group) || !group.enabled) continue;
            if (!group.blocksRaycasts || group.alpha < 0.05f) return true;
            if (group.ignoreParentGroups) return false;
        }
        return false;
    }

    private void KeepSelection()
    {
        EventSystem system = EventSystem.current;
        if (system == null || system.alreadySelecting) return;

        LinkScope();

        GameObject current = system.currentSelectedGameObject;
        // Someone is typing (lobby chat, lobby password): only take the selection away when the gamepad is really used.
        if (current != null && Time.unscaledTime > lastGamepadTime && current.TryGetComponent(out TMP_InputField field) && field.isFocused) return;

        Selectable selected = current != null ? current.GetComponent<Selectable>() : null;

        if (selected == null || !scope.Contains(selected))
        {
            selected = PickSelection();
            system.SetSelectedGameObject(selected.gameObject);
        }
        else if (selected != lastSelected && lastSelected != null)
        {
            SfxBootstrap.PlayHover();
        }

        if (selected == lastSelected) return;
        lastSelected = selected;
        Remember(selected);
    }

    private void Remember(Selectable item)
    {
        // Coming back to a screen should not start on its Back button.
        if (item is Button button && IsBack(button)) return;
        history.Remove(item);
        history.Add(item);
        if (history.Count > HistorySize) history.RemoveAt(0);
    }

    private Selectable PickSelection()
    {
        for (int i = history.Count - 1; i >= 0; i--)
        {
            if (history[i] != null && scope.Contains(history[i])) return history[i];
        }

        // Top-left control first; Back and the social media links only when there is nothing else.
        Selectable best = null;
        Vector2 bestCenter = Vector2.zero;
        bool bestIsSecondary = true;
        float sameRow = Screen.height * 0.015f;

        foreach (Selectable item in scope)
        {
            bool secondary = IsSecondary(item);
            Vector2 center = ScreenRect(item).center;

            bool better;
            if (best == null) better = true;
            else if (secondary != bestIsSecondary) better = bestIsSecondary;
            else if (Mathf.Abs(center.y - bestCenter.y) > sameRow) better = center.y > bestCenter.y;
            else better = center.x < bestCenter.x;

            if (!better) continue;
            best = item;
            bestCenter = center;
            bestIsSecondary = secondary;
        }
        return best;
    }

    private static bool IsSecondary(Selectable item)
    {
        if (item is Button button && IsBack(button)) return true;
        Transform parent = item.transform.parent;
        return parent != null && parent.name.StartsWith("SocialMedia", StringComparison.Ordinal);
    }

    #endregion

    #region NAVIGATION LINKS

    // Unity's automatic navigation also finds the buttons behind an open settings card, so the neighbours are set here,
    // only between controls of the top screen. Repeated now and then because some menus slide in.
    private void LinkScope()
    {
        int signature = scope.Count;
        foreach (Selectable item in scope) signature += item.GetHashCode();
        if (signature == linkedSignature && Time.unscaledTime < nextRelinkTime) return;

        linkedSignature = signature;
        nextRelinkTime = Time.unscaledTime + RelinkInterval;

        foreach (Selectable item in scope)
        {
            // A horizontal slider needs left / right for its value.
            bool usesHorizontal = item is Slider slider && (slider.direction == Slider.Direction.LeftToRight || slider.direction == Slider.Direction.RightToLeft);

            Navigation navigation = item.navigation;
            navigation.mode = Navigation.Mode.Explicit;
            navigation.selectOnUp = FindNeighbour(item, Vector2.up);
            navigation.selectOnDown = FindNeighbour(item, Vector2.down);
            navigation.selectOnLeft = usesHorizontal ? null : FindNeighbour(item, Vector2.left);
            navigation.selectOnRight = usesHorizontal ? null : FindNeighbour(item, Vector2.right);
            item.navigation = navigation;
        }
    }

    // Same scoring as Unity's automatic navigation: near and straight ahead wins.
    private Selectable FindNeighbour(Selectable from, Vector2 direction)
    {
        Rect rect = ScreenRect(from);
        Vector2 start = rect.center + Vector2.Scale(direction, rect.size * 0.5f);
        Selectable best = null;
        float bestScore = 0f;

        foreach (Selectable item in scope)
        {
            if (item == from) continue;
            Vector2 offset = ScreenRect(item).center - start;
            float ahead = Vector2.Dot(direction, offset);
            if (ahead <= 0f) continue;

            float score = ahead / offset.sqrMagnitude;
            if (score <= bestScore) continue;
            bestScore = score;
            best = item;
        }
        return best;
    }

    private Rect ScreenRect(Selectable item)
    {
        ReadScreenCorners(item);
        Vector2 min = Vector2.Min(Vector2.Min(corners[0], corners[1]), Vector2.Min(corners[2], corners[3]));
        Vector2 max = Vector2.Max(Vector2.Max(corners[0], corners[1]), Vector2.Max(corners[2], corners[3]));
        return new Rect(min, max - min);
    }

    private void ReadScreenCorners(Selectable item)
    {
        ((RectTransform)item.transform).GetWorldCorners(corners);

        Canvas canvas = item.GetComponentInParent<Canvas>();
        if (canvas == null || canvas.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay) return;
        Camera view = canvas.rootCanvas.worldCamera;
        for (int i = 0; i < corners.Length; i++) corners[i] = RectTransformUtility.WorldToScreenPoint(view, corners[i]);
    }

    #endregion

    #region SELECTION FRAME

    // Many buttons have almost the same normal and selected colour, so the selected one gets a frame around it.
    private void BuildFrame()
    {
        frameRoot = new GameObject("SelectionFrame", typeof(Canvas));
        frameRoot.transform.SetParent(transform, false);
        Canvas canvas = frameRoot.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = FrameSortingOrder;

        for (int i = 0; i < frameEdges.Length; i++)
        {
            GameObject edge = new GameObject("Edge" + i, typeof(RectTransform), typeof(Image));
            edge.transform.SetParent(frameRoot.transform, false);
            Image image = edge.GetComponent<Image>();
            image.color = i < 4 ? FrameEdgeColor : FrameColor;
            image.raycastTarget = false;
            frameEdges[i] = (RectTransform)edge.transform;
        }
        frameRoot.SetActive(false);
    }

    private void PlaceFrame(Selectable item)
    {
        ReadScreenCorners(item); // bottom left, top left, top right, bottom right
        float unit = Mathf.Max(1f, Screen.height / 1080f);
        float margin = 5f * unit;

        Vector3 right = (corners[3] - corners[0]).normalized * margin;
        Vector3 up = (corners[1] - corners[0]).normalized * margin;
        corners[0] -= right + up;
        corners[1] += up - right;
        corners[2] += right + up;
        corners[3] += right - up;

        for (int i = 0; i < frameEdges.Length; i++)
        {
            float thickness = (i < 4 ? 9f : 4f) * unit;
            Vector3 a = corners[i % 4];
            Vector3 b = corners[(i + 1) % 4];
            Vector3 line = b - a;
            a.z = b.z = 0f;
            frameEdges[i].sizeDelta = new Vector2(line.magnitude + thickness, thickness);
            frameEdges[i].SetPositionAndRotation((a + b) * 0.5f, Quaternion.Euler(0f, 0f, Mathf.Atan2(line.y, line.x) * Mathf.Rad2Deg));
        }
    }

    #endregion

    #region EMOTE WHEEL

    // The wheel picks the tab in the mouse's direction. The right stick stands in for the mouse by moving the position the
    // Input System reports; the real cursor stays put. Letting the stick go keeps the last tab, so releasing both works.
    private void UpdateEmoteWheel(Gamepad pad)
    {
        if (pad == null || Mouse.current == null || !CursorManager.IsVisible) return;

        Vector2 stick = pad.rightStick.ReadValue();
        if (stick.sqrMagnitude < 0.25f) return;

        if (!IsWheelOpen(wheelTabs)) wheelTabs = FindOpenWheel();
        if (wheelTabs.Length == 0) return;

        // Centre and distance measured the way EmoteWheel does it.
        Vector2 center = Vector2.zero;
        foreach (EmoteTab tab in wheelTabs) center += TabPoint(tab);
        center /= wheelTabs.Length;
        float distance = Vector2.Distance(TabPoint(wheelTabs[0]), center);

        InputState.Change(Mouse.current.position, center + stick.normalized * distance);
    }

    // The right stick also changes the inventory slot. While the emote button is held the slot actions are cancelled here,
    // before PlayerInteractionHandler reads them, and they stay cancelled until the stick is back in the middle:
    // otherwise letting the emote button go first would still change the slot.
    private void GuardSlots(Gamepad pad)
    {
        if (!FindPlayerActions()) return;

        bool choosingEmote = emoteAction.IsPressed();
        if (choosingEmote) slotsBlocked = true;
        if (!slotsBlocked) return;

        nextSlotAction?.Reset();
        previousSlotAction?.Reset();

        // Lifted after the cancel: a stick snapping back can still pass the press point in this very frame.
        bool stickCentered = pad == null || pad.rightStick.ReadValue().sqrMagnitude < 0.09f;
        if (!choosingEmote && stickCentered) slotsBlocked = false;
    }

    private bool FindPlayerActions()
    {
        if (player != null) return emoteAction != null;
        if (Time.unscaledTime < nextPlayerSearch) return false;
        nextPlayerSearch = Time.unscaledTime + 0.5f;

        slotsBlocked = false;
        emoteAction = null;
        player = FindFirstObjectByType<PlayerMovement>();
        if (player == null || player.jump == null || player.jump.action == null) return false;

        InputActionMap map = player.jump.action.actionMap;
        emoteAction = map.FindAction("Emote");
        nextSlotAction = map.FindAction("NextSlot");
        previousSlotAction = map.FindAction("PreviousSlot");
        return emoteAction != null;
    }

    private static bool IsWheelOpen(EmoteTab[] tabs) => tabs.Length > 0 && tabs[0] != null && tabs[0].gameObject.activeInHierarchy;

    // Every player in a match carries a wheel, the open one is ours.
    private static EmoteTab[] FindOpenWheel()
    {
        foreach (EmoteWheel wheel in FindObjectsByType<EmoteWheel>(FindObjectsSortMode.None))
        {
            EmoteTab[] tabs = wheel.GetComponentsInChildren<EmoteTab>(true);
            if (IsWheelOpen(tabs)) return tabs;
        }
        return Array.Empty<EmoteTab>();
    }

    private static Vector2 TabPoint(EmoteTab tab)
    {
        Canvas canvas = tab.GetComponentInParent<Canvas>();
        Camera view = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        return RectTransformUtility.WorldToScreenPoint(view, tab.Anchor.position);
    }

    #endregion

    #region SCORE LIST

    // End of a level: the score list plays before the buttons appear and says "Click to skip". A does the same as the click.
    private void UpdateScoreList(Gamepad pad)
    {
        if (!CursorManager.IsVisible || IsWheelOpen(wheelTabs)) return;

        if (tally == null)
        {
            tally = FindFirstObjectByType<ScoreTallyUI>();
            tallyHint = null;
            if (tally == null) return;
            skipAllowedTime = Time.unscaledTime + PressGuardTime;
        }
        if (tallyHint == null)
        {
            tallyHint = FindHint(tally);
            hintShowsGamepad = false;
        }
        // The list empties its hint once there is nothing left to skip.
        if (tallyHint == null || string.IsNullOrEmpty(tallyHint.text)) return;

        if (hintShowsGamepad != usingGamepad)
        {
            hintShowsGamepad = usingGamepad;
            if (!usingGamepad) tallyHint.text = "Click to skip"; // LocalizationApplier translates this one
            else tallyHint.text = Localization.IsTurkish ? "Atlamak i\u00e7in A'ya bas" : "Press A to skip";
        }

        if (pad == null || !pad.buttonSouth.wasPressedThisFrame || Time.unscaledTime < skipAllowedTime) return;
        SfxBootstrap.PlayClick();
        tally.OnPointerClick(new PointerEventData(EventSystem.current));
    }

    private static TMP_Text FindHint(ScoreTallyUI list)
    {
        foreach (TMP_Text text in list.GetComponentsInChildren<TMP_Text>(false))
        {
            if (text.name == "Hint") return text;
        }
        return null;
    }

    #endregion
}
