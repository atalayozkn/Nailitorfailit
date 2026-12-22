using System.Collections.Generic;
using UnityEngine;

// A traffic light: cycles green -> yellow -> red -> yellow -> green and stops Car_Active cars in its stop zone.
// Put it on the light prefab, drag the K / S / Y lamps and the lit materials in, then add a child with a
// BoxCollider (Is Trigger) over the lane in front of the light and drag it into Stop Zone. The face of the
// zone the cars drive towards is the stop line. Cars behind a stopped car queue up by themselves (Car_Active).
public class TrafficLights : MonoBehaviour
{
    public enum LightState { Green, Yellow, Red }

    [Header("Lamps")]
    [SerializeField] private Renderer redLamp;     // K
    [SerializeField] private Renderer yellowLamp;  // S
    [SerializeField] private Renderer greenLamp;   // Y

    [Header("Lit Materials")]
    [SerializeField] private Material redOn;
    [SerializeField] private Material yellowOn;
    [SerializeField] private Material greenOn;
    [Tooltip("Material of an unlit lamp. Empty = the lamp keeps the material it has in the prefab.")]
    [SerializeField] private Material offMaterial;

    [Header("Durations (seconds)")]
    [SerializeField, Min(0.1f)] private float greenTime = 8f;
    [SerializeField, Min(0.1f)] private float yellowTime = 2f;
    [SerializeField, Min(0.1f)] private float redTime = 6f;
    [Tooltip("Yellow between red and green. Cars keep waiting during it.")]
    [SerializeField, Min(0.1f)] private float yellowAfterRedTime = 1.5f;
    [SerializeField] private LightState startState = LightState.Green;
    [Tooltip("Seconds added to the first phase, so several lights on one road do not switch together.")]
    [SerializeField, Min(0f)] private float startDelay;

    [Header("Cars")]
    [Tooltip("BoxCollider (Is Trigger) over the lane before the light. 8-10 m long works for normal car speeds.")]
    [SerializeField] private BoxCollider stopZone;
    [Tooltip("Only stop cars driving the way the zone's blue (Z) arrow points. Needed when the zone covers both directions.")]
    [SerializeField] private bool onlyAlongZoneForward;

    public static readonly List<TrafficLights> All = new();

    private readonly HashSet<Car_Active> passing = new();
    private Material redOff, yellowOff, greenOff;
    private LightState state;
    private bool yellowToGreen; // the yellow that follows red
    private float timer;

    public LightState State => state;
    public float TimeLeft => Mathf.Max(0f, timer);
    public event System.Action<LightState> StateChanged;

    private void Awake()
    {
        redOff = OffFor(redLamp);
        yellowOff = OffFor(yellowLamp);
        greenOff = OffFor(greenLamp);
        if (stopZone != null) stopZone.isTrigger = true; // the zone must never block anything
    }

    private Material OffFor(Renderer lamp) => offMaterial != null ? offMaterial : lamp != null ? lamp.sharedMaterial : null;

    private void OnEnable()
    {
        All.Add(this);
        yellowToGreen = false;
        SetState(startState);
        timer = Duration(startState) + startDelay;
    }

    private void OnDisable() => All.Remove(this);

    private void Update()
    {
        timer -= Time.deltaTime;
        if (timer > 0f) return;
        LightState next;
        bool afterRed = false;
        if (state == LightState.Green) next = LightState.Yellow;
        else if (state == LightState.Red) { next = LightState.Yellow; afterRed = true; }
        else next = yellowToGreen ? LightState.Green : LightState.Red;
        yellowToGreen = afterRed;
        SetState(next);
        timer += Duration(next);
    }

    private float Duration(LightState s) =>
        s == LightState.Green ? greenTime : s == LightState.Red ? redTime : yellowToGreen ? yellowAfterRedTime : yellowTime;

    private void SetState(LightState s)
    {
        state = s;
        if (s == LightState.Green) passing.Clear();
        // Cars already in the zone when the light turns yellow are too close to stop: they drive through.
        // The yellow after red keeps everyone waiting until green.
        if (s == LightState.Yellow && !yellowToGreen)
            foreach (var car in Car_Active.Active)
                if (car != null && InZone(car.FrontPoint)) passing.Add(car);

        SetLamp(redLamp, s == LightState.Red ? redOn : redOff);
        SetLamp(yellowLamp, s == LightState.Yellow ? yellowOn : yellowOff);
        SetLamp(greenLamp, s == LightState.Green ? greenOn : greenOff);
        StateChanged?.Invoke(s);
    }

    private static void SetLamp(Renderer lamp, Material m)
    {
        if (lamp != null && m != null) lamp.sharedMaterial = m;
    }

    // True when this car has to stop for the light; toLine is how far its front still is from the stop line.
    public bool MustStop(Car_Active car, out float toLine)
    {
        toLine = 0f;
        if (stopZone == null || state == LightState.Green || passing.Contains(car)) return false;
        Vector3 front = car.FrontPoint;
        if (!InZone(front)) return false;

        Transform z = stopZone.transform;
        if (onlyAlongZoneForward && Vector3.Dot(car.transform.forward, z.forward) < 0.3f) return false;

        // Measure along the zone axis the car drives on, up to the face it drives towards.
        Vector3 local = z.InverseTransformPoint(front) - stopZone.center;
        Vector3 dir = z.InverseTransformDirection(car.transform.forward);
        Vector3 half = stopZone.size * 0.5f;
        Vector3 scale = z.lossyScale;
        if (Mathf.Abs(dir.x) > Mathf.Abs(dir.z))
            toLine = (half.x - Mathf.Sign(dir.x) * local.x) * Mathf.Abs(scale.x);
        else
            toLine = (half.z - Mathf.Sign(dir.z) * local.z) * Mathf.Abs(scale.z);
        return true;
    }

    private bool InZone(Vector3 world)
    {
        if (stopZone == null) return false;
        Vector3 local = stopZone.transform.InverseTransformPoint(world) - stopZone.center;
        Vector3 half = stopZone.size * 0.5f;
        // Generous in height: the car's front point sits at its pivot height.
        return Mathf.Abs(local.x) <= half.x && Mathf.Abs(local.z) <= half.z && Mathf.Abs(local.y) <= half.y + 2f;
    }

    private void OnDrawGizmos()
    {
        if (stopZone == null) return;
        Gizmos.matrix = stopZone.transform.localToWorldMatrix;
        Color c = !Application.isPlaying ? new Color(1f, 0.9f, 0.2f) : state == LightState.Green ? Color.green : state == LightState.Yellow ? Color.yellow : Color.red;
        Gizmos.color = new Color(c.r, c.g, c.b, 0.25f);
        Gizmos.DrawCube(stopZone.center, stopZone.size);
        Gizmos.color = c;
        Gizmos.DrawWireCube(stopZone.center, stopZone.size);
    }
}
