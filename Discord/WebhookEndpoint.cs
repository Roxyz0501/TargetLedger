using System.Text.RegularExpressions;

namespace TargetLedger;

internal static class WebhookEndpoint
{
    // Parse only Discord's incoming-webhook shape. Always construct the outbound
    // authority ourselves, including for URLs copied from older Discord clients.
    private static readonly Regex Pattern = new(
        @"\Ahttps://(?:(?:ptb|canary)\.)?discord(?:app)?\.com/api/(?:v[0-9]{1,2}/)?webhooks/" +
        @"([1-9][0-9]{14,19})/([a-zA-Z0-9_-][a-zA-Z0-9._-]{31,255})/?(?:\?thread_id=([1-9][0-9]{14,19}))?\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static string? Normalize(string? input)
    {
        if (input is null || input.Length > 512) return null;
        var value = input.Trim();
        if (!System.Text.Ascii.IsValid(value)) return null;
        var match = Pattern.Match(value);
        if (!match.Success || !ulong.TryParse(match.Groups[1].Value, out _)) return null;
        var thread = match.Groups[3];
        if (thread.Success && !ulong.TryParse(thread.Value, out _)) return null;
        return $"https://discord.com/api/v10/webhooks/{match.Groups[1].Value}/{match.Groups[2].Value}" +
            (thread.Success ? "?thread_id=" + thread.Value : "");
    }

    public static Uri Confirmed(string canonical) =>
        new(canonical + (canonical.Contains('?') ? "&wait=true" : "?wait=true"));
}
