using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

// Removes personal data from any text before it leaves the machine: Steam ids, player and computer names, e-mail and IP
// addresses, user folders, lobby codes and passwords.
public static class TelemetryScrubber
{
    private const RegexOptions Options = RegexOptions.Compiled | RegexOptions.IgnoreCase;
    private const int MaximumInput = 4000; // scanning a huge message would freeze the game; the rest is not sent anyway

    private static readonly (Regex pattern, string replacement)[] Rules =
    {
        (new Regex(@"7656119\d{10}", Options), "<steamid>"),
        (new Regex(@"10977524\d{10}", Options), "<lobbyid>"),
        (new Regex(@"\b(steam ?id|friend|lobby|owner|host ?id)(\s*[=:]\s*)\d{6,}", Options), "$1$2<id>"),
        (new Regex(@"\b(password|pass|pw|code|lobby ?id)(\s*[=:]\s*)['""]?[^\s'"",)]+", Options), "$1$2<hidden>"),
        (new Regex(@"(?<![A-Z0-9._%+-])[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}", Options), "<email>"),
        (new Regex(@"\b(?:\d{1,3}\.){3}\d{1,3}\b", Options), "<ip>"),
        (new Regex(@"([A-Z]:[\\/]+Users[\\/]+)[^\\/""']+", Options), "$1<user>"),
        (new Regex(@"(/(?:home|Users)/)[^/\s""']+", Options), "$1<user>"),
        (new Regex(@"\b(playerName|persona|name)(\s*[=:]\s*)'[^']*'", Options), "$1$2'<name>'"),
    };

    // Names seen during this session. Replaced as a whole array, so readers on other threads never see a half update.
    private static volatile string[] names = new string[0];

    public static void AddNames(IEnumerable<string> seen)
    {
        // Very short and generic names would blank out ordinary words.
        string[] added = seen.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim())
            .Where(n => n.Length >= 3 && !n.Equals("Player", StringComparison.OrdinalIgnoreCase) && !n.Equals("Host", StringComparison.OrdinalIgnoreCase))
            .Except(names).ToArray();

        if (added.Length > 0) names = names.Concat(added).OrderByDescending(n => n.Length).ToArray();
    }

    public static string Scrub(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        if (text.Length > MaximumInput) text = text.Substring(0, MaximumInput);

        foreach (string name in names)
        {
            if (text.IndexOf(name, StringComparison.OrdinalIgnoreCase) < 0) continue;
            text = Regex.Replace(text, Regex.Escape(name), "<name>", RegexOptions.IgnoreCase);
        }

        foreach ((Regex pattern, string replacement) in Rules) text = pattern.Replace(text, replacement);

        return text;
    }
}
