using System.Text.Json;

namespace TargetLedger;

internal static class Loc
{
    internal static readonly string[] Codes = ["ja", "en", "de", "fr", "ko", "zh-Hans", "zh-Hant"];
    internal static readonly Dictionary<string, string[]> Messages = Load();

    private static Dictionary<string, string[]> Load()
    {
        using var stream = typeof(Loc).Assembly.GetManifestResourceStream("TargetLedger.Ui.Locales.json")
            ?? throw new InvalidDataException("Missing embedded translations");
        return JsonSerializer.Deserialize<Dictionary<string, string[]>>(stream)
            ?? throw new InvalidDataException("Invalid translations");
    }

    public static string Get(string? language, string key) => Get(Array.IndexOf(Codes, language), key);

    public static string Get(int language, string key)
    {
        if (!Messages.TryGetValue(key, out var row)) return key;
        if ((uint)language < row.Length && !string.IsNullOrWhiteSpace(row[language])) return row[language];
        return row.Length > 1 && !string.IsNullOrWhiteSpace(row[1]) ? row[1] : key;
    }

    public static string Resolve(string? game, string? dalamud) => Normalize(game) ?? Normalize(dalamud) ?? "en";

    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var parts = value.Trim().Replace('_', '-').ToLowerInvariant().Split('-');
        return parts[0] switch
        {
            "japanese" or "ja" => "ja",
            "english" or "en" => "en",
            "german" or "de" => "de",
            "french" or "fr" => "fr",
            "korean" or "ko" => "ko",
            "zh" when parts.Contains("hans") => "zh-Hans",
            "zh" when parts.Contains("hant") => "zh-Hant",
            "zh" when parts.Length > 1 && parts[1] is "cn" or "sg" => "zh-Hans",
            "zh" when parts.Length > 1 && parts[1] is "tw" or "hk" or "mo" => "zh-Hant",
            _ => null,
        };
    }
}
