using System;
using UnityEngine;

// Whether the player allows error reports and performance numbers to be sent. Unanswered counts as "no".
public static class TelemetryConsent
{
    private const string ConsentKey = "NIOFI.Telemetry.Consent";
    private const string InstallKey = "NIOFI.Telemetry.InstallId";

    // Cached: the reporting callbacks can run off the main thread, where PlayerPrefs is not available.
    private static volatile bool granted;
    private static volatile string installId;

    public static bool Granted => granted;
    public static string InstallId => installId; // random id, not tied to the player's name, Steam account or hardware
    public static bool Asked => PlayerPrefs.HasKey(ConsentKey);

    public static void Load()
    {
        granted = PlayerPrefs.GetInt(ConsentKey, 0) == 1;
        installId = PlayerPrefs.GetString(InstallKey, string.Empty);

        if (!string.IsNullOrEmpty(installId)) return;

        installId = Guid.NewGuid().ToString("N");
        PlayerPrefs.SetString(InstallKey, installId);
    }

    public static void Set(bool allow)
    {
        granted = allow;
        PlayerPrefs.SetInt(ConsentKey, allow ? 1 : 0);
        PlayerPrefs.Save();
    }
}
