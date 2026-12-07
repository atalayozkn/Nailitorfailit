using System.Collections.Generic;
using System.Linq;
using Sentry;
using Sentry.Protocol;
using Sentry.Unity;
using UnityEngine;

// Runs once, before the first scene, when the Sentry SDK starts (Assets/Resources/Sentry/SentryOptions.asset points here).
// The reports go to our own GlitchTip server. Nothing is sent without the player's consent (TelemetryConsent).
[CreateAssetMenu(fileName = "GameSentryConfig", menuName = "Telemetry/Sentry Config")]
public class GameSentryConfig : SentryOptionsConfiguration
{
    public override void Configure(SentryUnityOptions options)
    {
        TelemetryConsent.Load();

#if UNITY_EDITOR
        // Test runs point the SDK at a local fake server.
        string testDsn = System.Environment.GetEnvironmentVariable("NIF_TELEMETRY_TEST_DSN");
        if (!string.IsNullOrEmpty(testDsn))
        {
            options.Dsn = testDsn;
            options.CaptureInEditor = true;
        }
#endif

        options.Environment = Debug.isDebugBuild ? "development" : "production";
        options.SendDefaultPii = false;
        options.ServerName = string.Empty;

        // Only errors, our selected logs and our performance summaries: no sessions, traces, screenshots or SDK metrics.
        options.AutoSessionTracking = false;
        options.TracesSampleRate = 0;
        options.AutoStartupTraces = false;
        options.AutoSceneLoadTraces = false;
        options.AttachScreenshot = false;
        options.AttachViewHierarchy = false;
        options.AutoFrameMetrics = false;
        options.AutoMemoryMetrics = false;
        options.AutoGcMetrics = false;
        options.AutoNetworkMetrics = false;

        // Debug.Log lines are not forwarded raw; TelemetryReporter picks and cleans the ones that matter.
        options.EnableLogs = true;
        // Keeps the last log lines attached to every error (the SDK stops doing that once logs are enabled).
        options.AddBreadcrumbsWithStructuredLogs = true;
        foreach (LogType type in options.CaptureStructuredLogsForLogType.Keys.ToList()) options.CaptureStructuredLogsForLogType[type] = false;

        // The native crash handler sends crashes by itself, past the filters below: it only runs with consent.
        options.WindowsNativeSupportEnabled &= TelemetryConsent.Granted;
        options.LinuxNativeSupportEnabled &= TelemetryConsent.Granted;
        options.MacosNativeSupportEnabled &= TelemetryConsent.Granted;

        // The limiter keeps us under the server's request limit (TelemetryLimiter).
        options.SetBeforeSend(evt => TelemetryConsent.Granted && TelemetryLimiter.AllowEvent(KeyOf(evt)) ? Clean(evt) : null);
        options.SetBeforeSendLog(log => TelemetryConsent.Granted ? log : null);
        options.SetBeforeBreadcrumb(crumb => TelemetryConsent.Granted ? Clean(crumb) : null);
    }

    // What makes two errors "the same": type, start of the message and the line that threw.
    private static string KeyOf(SentryEvent evt)
    {
        SentryException exception = evt.SentryExceptions?.LastOrDefault();
        SentryStackTrace trace = exception?.Stacktrace ?? evt.SentryThreads?.FirstOrDefault()?.Stacktrace;
        SentryStackFrame frame = trace?.Frames?.LastOrDefault();
        string text = exception?.Value ?? evt.Message?.Formatted ?? evt.Message?.Message ?? string.Empty;
        if (text.Length > 80) text = text.Substring(0, 80);
        return $"{exception?.Type}|{text}|{frame?.Function}:{frame?.LineNumber}";
    }

    private static SentryEvent Clean(SentryEvent evt)
    {
        if (evt.Message != null)
        {
            evt.Message.Message = Safe(evt.Message.Message);
            evt.Message.Formatted = Safe(evt.Message.Formatted);
            evt.Message.Params = null;
        }

        if (evt.SentryExceptions != null)
        {
            var exceptions = evt.SentryExceptions.ToList();
            foreach (var exception in exceptions)
            {
                exception.Value = Safe(exception.Value);
                Clean(exception.Stacktrace);
            }
            evt.SentryExceptions = exceptions;
        }

        if (evt.SentryThreads != null)
        {
            var threads = evt.SentryThreads.ToList();
            foreach (var thread in threads) Clean(thread.Stacktrace);
            evt.SentryThreads = threads;
        }

        // The list of loaded assemblies carries full paths too.
        if (evt.DebugImages != null)
        {
            foreach (var image in evt.DebugImages)
            {
                image.CodeFile = TelemetryScrubber.Scrub(image.CodeFile);
                image.DebugFile = TelemetryScrubber.Scrub(image.DebugFile);
            }
        }

        evt.ServerName = null;
        evt.User = new SentryUser { Id = TelemetryConsent.InstallId };
        return evt;
    }

    // Source file paths in a stack trace can contain a user folder (the machine the game was built or run on).
    private static void Clean(SentryStackTrace trace)
    {
        if (trace?.Frames == null) return;

        foreach (SentryStackFrame frame in trace.Frames)
        {
            frame.FileName = TelemetryScrubber.Scrub(frame.FileName);
            frame.AbsolutePath = TelemetryScrubber.Scrub(frame.AbsolutePath);
        }
    }

    private static Breadcrumb Clean(Breadcrumb crumb)
    {
        Dictionary<string, string> data = crumb.Data?.ToDictionary(pair => pair.Key, pair => Safe(pair.Value));
        return new Breadcrumb(Safe(crumb.Message), crumb.Type, data, crumb.Category, crumb.Level);
    }

    // Personal data out, and never longer than we need.
    private static string Safe(string text) => TelemetryLimiter.Trim(TelemetryScrubber.Scrub(text));
}
