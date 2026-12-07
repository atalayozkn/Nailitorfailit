using System.Collections.Generic;
using System.Diagnostics;

// Keeps one game well under what our server accepts (5 requests per second per player, 50 for everyone together, 20 MB per
// request). Every error is a request of its own, so an error repeating each frame has to be stopped here. Logs travel in
// batches and are limited in TelemetryReporter.
public static class TelemetryLimiter
{
    private const double MinimumGap = 1.0;       // seconds between two errors: at most 1 request per second
    private const int PerMinute = 10;
    private const int PerSession = 100;
    private const double RepeatSeconds = 300.0;  // the same error again tells us nothing new
    private const int MaximumLength = 2000;      // one message; keeps a request tiny

    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static readonly Dictionary<string, double> SentAt = new Dictionary<string, double>();
    private static readonly Queue<double> LastMinute = new Queue<double>();
    private static readonly object Gate = new object(); // errors can come from background threads

    private static double lastSentAt = double.NegativeInfinity;
    private static int sentThisSession;

    // True when an error identified by this key may be sent now (and counts it as sent).
    public static bool AllowEvent(string key) => AllowEvent(key, Clock.Elapsed.TotalSeconds);

    public static bool AllowEvent(string key, double now)
    {
        lock (Gate)
        {
            if (sentThisSession >= PerSession) return false;
            if (SentAt.TryGetValue(key, out double last) && now - last < RepeatSeconds) return false;
            if (now - lastSentAt < MinimumGap) return false;

            while (LastMinute.Count > 0 && now - LastMinute.Peek() >= 60.0) LastMinute.Dequeue();
            if (LastMinute.Count >= PerMinute) return false;

            LastMinute.Enqueue(now);
            SentAt[key] = now;
            lastSentAt = now;
            sentThisSession++;
            return true;
        }
    }

    public static string Trim(string text) =>
        text == null || text.Length <= MaximumLength ? text : text.Substring(0, MaximumLength) + "...";
}
