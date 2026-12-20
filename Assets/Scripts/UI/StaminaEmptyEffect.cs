using PlayerScripts;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// Out of energy: the bar turns red and shakes, a red warning shows, and the gamepad vibrates together with it.
// StaminaBarVisual adds this to the bar itself, so no scene or prefab has to be edited. In a multiplayer match
// MpAuthoredHud_MP points that bar at the local player, so only the player's own energy counts.
public class StaminaEmptyEffect : MonoBehaviour
{
    // Shake and vibration start together, strongest at first, and fade out over this time (seconds).
    private const float ShakeTime = 0.6f;
    private const float ShakePixels = 10f;
    private const float ShakeDegrees = 1.5f;

    // Gamepad motors, 0 (off) to 1 (full): low = the heavy one, high = the light one.
    private const float RumbleLow = 0.7f;
    private const float RumbleHigh = 0.4f;

    // Empty below EmptyAt, red until RecoveredAt (fractions of the full bar). Not "exactly 0": in singleplayer a step that
    // costs more than what is left is simply not taken, so a few units always stay in the bar.
    private const float EmptyAt = 0.002f;
    private const float RecoveredAt = 0.1f;

    // The red warning comes back this often (seconds) while the player keeps holding sprint without any energy. The bar
    // gains a little between two tries, hence the limit above EmptyAt.
    private const float WarnEvery = 2f;
    private const float StillEmptyBelow = 0.015f;
    private const string OutOfEnergy = "You're out of energy!";

    private static readonly Color TrackRed = new Color(0.80f, 0.10f, 0.10f);
    private static readonly Color FrameRed = new Color(1f, 0.45f, 0.42f);

    private RectTransform rect;
    private Image frame, track;
    private Color frameHome;
    private Vector2 home;
    private Quaternion homeRotation;

    private PlayerStaminaHandler watched;
    private PlayerMovement movement;
    private bool armed, isEmpty, wasRunning;
    private float nextWarning;
    private float glow, shakeLeft;
    private Gamepad rumblePad;

    // fill: the bar's coloured art. Its mask grows with the energy, so an empty bar shows no colour at all; a red copy is
    // placed behind it, over the whole length.
    public void Setup(Image fill)
    {
        rect = (RectTransform)transform;
        frame = GetComponent<Image>();
        if (frame != null) frameHome = frame.color;

        Transform mask = fill.transform.parent;
        if (mask == null || mask == transform || mask.parent == null) return;

        var go = new GameObject("EmptyRed", typeof(RectTransform), typeof(CanvasRenderer));
        go.layer = fill.gameObject.layer;
        var trackRect = (RectTransform)go.transform;
        trackRect.SetParent(mask.parent, false);
        trackRect.SetAsFirstSibling();
        trackRect.anchorMin = Vector2.zero;
        trackRect.anchorMax = Vector2.one;
        trackRect.offsetMin = trackRect.offsetMax = Vector2.zero;

        track = go.AddComponent<Image>();
        track.sprite = fill.sprite;
        track.raycastTarget = false;
        track.color = Color.clear;
    }

    // Called every frame by StaminaBarVisual. True while the bar should look empty.
    public bool Tick(PlayerStaminaHandler stamina)
    {
        if (stamina != watched)
        {
            watched = stamina;
            movement = stamina != null ? stamina.GetComponent<PlayerMovement>() : null;
            armed = isEmpty = false;
        }

        // A disabled player has no energy value yet; an energised one moves for free.
        if (stamina == null || !stamina.isActiveAndEnabled || stamina.IsEnergised)
        {
            isEmpty = false;
            return false;
        }

        float energy = stamina.Energy01;

        if (isEmpty)
        {
            isEmpty = stamina.IsExhausted || energy < RecoveredAt;
        }
        else if (armed && (stamina.IsExhausted || energy <= EmptyAt))
        {
            isEmpty = true;
            armed = false;
            StartShake();
            // In multiplayer PlayerStaminaHandler has said it already when the energy hit exactly zero.
            if (!stamina.IsExhausted) WarningManager.ShowLocal(OutOfEnergy, true);
            nextWarning = Time.time + WarnEvery;
        }

        RepeatWarning(energy);

        if (!isEmpty && energy >= RecoveredAt) armed = true;
        return isEmpty;
    }

    // Running on an empty bar does nothing, so say why for as long as the player keeps trying. A new press answers sooner.
    private void RepeatWarning(float energy)
    {
        bool running = movement != null && movement.IsRunning() && Time.timeScale > 0f;
        bool pressedAgain = running && !wasRunning;
        wasRunning = running;

        if (!isEmpty || !running || energy > StillEmptyBelow) return;
        if (Time.time < (pressedAgain ? nextWarning - WarnEvery * 0.75f : nextWarning)) return;

        WarningManager.ShowLocal(OutOfEnergy, true);
        nextWarning = Time.time + WarnEvery;
    }

    private void LateUpdate()
    {
        glow = Mathf.MoveTowards(glow, isEmpty ? 1f : 0f, Time.deltaTime * 6f);
        float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 6f);

        if (track != null) track.color = new Color(TrackRed.r, TrackRed.g, TrackRed.b, glow * Mathf.Lerp(0.6f, 1f, pulse));
        if (frame != null) frame.color = Color.Lerp(frameHome, frameHome * FrameRed, glow * Mathf.Lerp(0.5f, 1f, pulse));

        Shake();
    }

    private void StartShake()
    {
        if (shakeLeft <= 0f)
        {
            home = rect.anchoredPosition;
            homeRotation = rect.localRotation;
        }

        shakeLeft = ShakeTime;
        rumblePad = PlayingWithGamepad() ? Gamepad.current : null;
    }

    private void Shake()
    {
        if (shakeLeft <= 0f) return;

        shakeLeft -= Time.deltaTime;
        if (shakeLeft <= 0f)
        {
            StopShake();
            return;
        }

        float strength = shakeLeft / ShakeTime;
        float t = shakeLeft * 70f;
        rect.anchoredPosition = home + new Vector2(Mathf.Sin(t), Mathf.Cos(t * 0.8f) * 0.5f) * (ShakePixels * strength);
        rect.localRotation = homeRotation * Quaternion.Euler(0f, 0f, Mathf.Sin(t * 0.6f) * ShakeDegrees * strength);

        // Paused: the shake stands still, the motors must not keep running.
        if (rumblePad != null)
        {
            float motor = Time.timeScale > 0f ? strength : 0f;
            rumblePad.SetMotorSpeeds(RumbleLow * motor, RumbleHigh * motor);
        }
    }

    private void StopShake()
    {
        rect.anchoredPosition = home;
        rect.localRotation = homeRotation;
        shakeLeft = 0f;
        StopRumble();
    }

    private void StopRumble()
    {
        if (rumblePad == null) return;
        rumblePad.ResetHaptics();
        rumblePad = null;
    }

    // The bar was hidden or the scene is closing: the motors would go on forever otherwise.
    private void OnDisable()
    {
        if (shakeLeft > 0f) StopShake();
    }

    private void OnApplicationFocus(bool focused)
    {
        if (!focused) StopRumble();
    }

    // A plugged-in gamepad lying on the desk must not buzz while the player uses the keyboard.
    private static bool PlayingWithGamepad()
    {
        Gamepad pad = Gamepad.current;
        if (pad == null) return false;
        return Keyboard.current == null || pad.lastUpdateTime > Keyboard.current.lastUpdateTime;
    }
}
