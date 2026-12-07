using System.Collections.Generic;
using System.Linq;
using Mirror;
using Steamworks;
using UnityEngine;
using UnityEngine.SceneManagement;
using SentrySdk = Sentry.Unity.SentrySdk; // the Unity package's public entry point

// Sends what the SDK does not collect by itself: warnings and selected game logs, and a performance summary (frame rate,
// stutters, ping) once a minute and whenever the scene changes.
public class TelemetryReporter : MonoBehaviour
{
    private const float SummaryInterval = 60f;
    private const float MinimumSample = 10f;     // shorter pieces (loading screens) say nothing
    private const float HitchSeconds = 0.1f;
    private const int LogsPerMinute = 30;        // keeps a spamming line from filling the server
    private const float RepeatSeconds = 60f;

    private static readonly string[] ForwardedTags = { "[MP-HEAL]", "[VERSUS]", "[STEAM-LOBBY]", "[LOBBY]", "[RESCUE]", "[MP-THROW]" };

    private readonly List<float> frames = new List<float>(8192);
    private readonly List<float> pings = new List<float>(256);
    private readonly Dictionary<string, float> sentAt = new Dictionary<string, float>();

    private string sceneName;
    private string mode = "singleplayer";
    private float sampledSeconds;
    private int hitches;
    private float nextSecondAt;
    private float logWindowStart;
    private int logsInWindow;
    private bool sending;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        // No server address configured (or switched off): nothing to do.
        if (!SentrySdk.IsEnabled || FindAnyObjectByType<TelemetryReporter>() != null) return;

        var go = new GameObject("TelemetryReporter");
        DontDestroyOnLoad(go);
        go.AddComponent<TelemetryReporter>();
        go.AddComponent<TelemetryConsentDialog>();
    }

    private void OnEnable()
    {
        sceneName = SceneManager.GetActiveScene().name;
        Application.logMessageReceived += OnLog;
        SceneManager.activeSceneChanged += OnSceneChanged;
    }

    private void OnDisable()
    {
        Application.logMessageReceived -= OnLog;
        SceneManager.activeSceneChanged -= OnSceneChanged;
    }

    private void OnApplicationQuit() => SendSummary();

    private void OnSceneChanged(Scene from, Scene to)
    {
        SendSummary();
        sceneName = to.name;
    }

    private void Update()
    {
        if (Time.unscaledTime >= nextSecondAt)
        {
            nextSecondAt = Time.unscaledTime + 1f;
            CollectNames();

            mode = !(NetworkClient.active || NetworkServer.active) ? "singleplayer"
                : sceneName.StartsWith("Versus") ? "compete" : "together";

            if (NetworkClient.isConnected && !NetworkServer.active) pings.Add((float)NetworkTime.rtt * 1000f);

            SentrySdk.ConfigureScope(scope =>
            {
                scope.SetTag("scene", sceneName);
                scope.SetTag("mode", mode);
            });
        }

        // A window in the background is throttled by the system: not the game's frame rate.
        if (!Application.isFocused && !Application.isBatchMode) return;

        float delta = Time.unscaledDeltaTime;
        frames.Add(delta);
        sampledSeconds += delta;
        if (delta >= HitchSeconds) hitches++;

        if (sampledSeconds >= SummaryInterval) SendSummary();
    }

    private void CollectNames()
    {
        var seen = FindObjectsByType<LobbyPlayer>(FindObjectsSortMode.None).Select(p => p.playerName).ToList();
        seen.Add(System.Environment.UserName);
        seen.Add(System.Environment.MachineName);
        if (SteamManager.Initialized) seen.Add(SteamFriends.GetPersonaName());
        TelemetryScrubber.AddNames(seen);
    }

    private void SendSummary()
    {
        if (TelemetryConsent.Granted && sampledSeconds >= MinimumSample && frames.Count > 0)
        {
            float average = frames.Count / sampledSeconds;

            // "1% low": the frame rate of the slowest hundredth of the frames.
            frames.Sort();
            int slowest = Mathf.Max(1, frames.Count / 100);
            float slowSum = 0f;
            for (int i = frames.Count - slowest; i < frames.Count; i++) slowSum += frames[i];
            float low = slowest / slowSum;

            float ping = pings.Count > 0 ? pings.Average() : 0f;
            float pingMax = pings.Count > 0 ? pings.Max() : 0f;
            int players = NetworkClient.active ? NetworkClient.spawned.Values.Count(i => i != null && i.GetComponentInChildren<PlayerScripts.PlayerNetwork_MP>(true) != null) : 1;

            SentrySdk.Logger.LogInfo(log =>
            {
                log.SetAttribute("perf.scene", sceneName);
                log.SetAttribute("perf.mode", mode);
                log.SetAttribute("perf.fps_avg", (double)Mathf.Round(average));
                log.SetAttribute("perf.fps_low1", (double)Mathf.Round(low));
                log.SetAttribute("perf.hitches", hitches);
                log.SetAttribute("perf.seconds", (double)Mathf.Round(sampledSeconds));
                log.SetAttribute("perf.ping_avg_ms", (double)Mathf.Round(ping));
                log.SetAttribute("perf.ping_max_ms", (double)Mathf.Round(pingMax));
                log.SetAttribute("perf.players", players);
                log.SetAttribute("perf.gpu", SystemInfo.graphicsDeviceName);
                log.SetAttribute("perf.ram_mb", SystemInfo.systemMemorySize);
                log.SetAttribute("perf.resolution", Screen.width + "x" + Screen.height);
                log.SetAttribute("perf.quality", QualitySettings.names[QualitySettings.GetQualityLevel()]);
            }, "perf {0} {1}: fps {2}, low {3}, hitches {4}, ping {5} ms", sceneName, mode, Mathf.RoundToInt(average), Mathf.RoundToInt(low), hitches, Mathf.RoundToInt(ping));
        }

        frames.Clear();
        pings.Clear();
        sampledSeconds = 0f;
        hitches = 0;
    }

    // Errors and exceptions are captured by the SDK itself; this adds warnings and the game's own diagnostic lines.
    private void OnLog(string message, string stackTrace, LogType type)
    {
        if (sending || !TelemetryConsent.Granted || (type != LogType.Log && type != LogType.Warning)) return;
        if (type == LogType.Log && !ForwardedTags.Any(message.Contains)) return;

        float now = Time.realtimeSinceStartup;
        if (now - logWindowStart >= 60f) { logWindowStart = now; logsInWindow = 0; sentAt.Clear(); }
        if (logsInWindow >= LogsPerMinute) return;

        string clean = TelemetryLimiter.Trim(TelemetryScrubber.Scrub(message));
        // Lines that differ only further down (object names in an engine warning) count as the same line.
        string key = clean.Length > 80 ? clean.Substring(0, 80) : clean;
        if (sentAt.TryGetValue(key, out float last) && now - last < RepeatSeconds) return;
        sentAt[key] = now;
        logsInWindow++;

        sending = true; // anything the SDK logs while sending must not come back in here
        if (type == LogType.Warning) SentrySdk.Logger.LogWarning("{0}", clean);
        else SentrySdk.Logger.LogInfo("{0}", clean);
        sending = false;
    }
}
