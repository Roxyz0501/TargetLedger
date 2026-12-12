using System.Globalization;
using System.Text;
using System.Text.Json;
using TargetLedger;

// Deliberately use comma decimals and a date format different from that of the payload.
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
var start = new DateTimeOffset(2026, 12, 12, 23, 59, 58, 123, TimeSpan.FromHours(9));
var sample = new TargetSession(Guid.NewGuid(), "Test Observer@WorldA", "Test Player@WorldB", start,
    start.AddMilliseconds(5099), 5099,
    new(7654321, 7654322, "開始マップ", new(20.1f, 22.2f), new(1.3f, 4.4f)),
    new(7654323, 7654324, "終了マップ", new(10.5f, 11.6f), new(0.7f, 8.8f)), EndReason.Released);
int checks = 0, maxEmbed = 0;
void Check(bool success, string message)
{
    if (!success) throw new InvalidDataException(message);
    checks++;
}
JsonElement Parse(byte[] bytes)
{
    using var doc = JsonDocument.Parse(bytes);
    var json = doc.RootElement;
    Check(json.GetProperty("allowed_mentions").GetProperty("parse").GetArrayLength() == 0, "mentions");
    return json.Clone();
}
string[] Read(TargetSession[] batch, string language)
{
    byte[] data = DiscordPayload.Build(batch, language);
    var linked = batch.Select(row => row with { ScreenshotId = Guid.NewGuid() }).ToArray();
    Check(data.SequenceEqual(DiscordPayload.Build(linked, language)), "End payload cannot include screenshot links");
    var starts = DiscordPayload.Start(batch, language);
    Check(starts.SequenceEqual(DiscordPayload.Start(linked, language)), "ID alone cannot attach an image");
    var opening = Parse(starts);
    Check(!opening.TryGetProperty("attachments", out _) && !opening.TryGetProperty("content", out _), "Plain start privacy");
    var first = opening.GetProperty("embeds");
    Check(first.GetArrayLength() == batch.Length, "Start batch size");
    foreach (var embed in first.EnumerateArray())
    {
        string title = embed.GetProperty("title").GetString()!;
        string details = embed.GetProperty("description").GetString()!;
        Check(title.StartsWith(Loc.Get(language, "NotifyStart")) && title.Length <= 256 && !title.Contains('\n'), "Start title");
        Check(details.Count(c => c == '\n') == 2 && title.Length + details.Length <= 1150 &&
            !details.Contains("終了マップ") && !details.Contains("00:00:05.099") && !details.Contains("2026-12-13") &&
            !details.Contains("765432") && !embed.TryGetProperty("image", out _), "Only start data");
    }
    var json = Parse(data);
    Check(!json.TryGetProperty("content", out _), "unnecessary message");
    var embeds = json.GetProperty("embeds");
    Check(embeds.GetArrayLength() == batch.Length, "batch size");
    var entries = new List<string>();
    int total = 0;
    foreach (var embed in embeds.EnumerateArray())
    {
        var title = embed.GetProperty("title").GetString()!;
        var body = embed.GetProperty("description").GetString()!;
        Check(title.Length is > 0 and <= 256 && !title.Contains('\n') && title.StartsWith(Loc.Get(language, "NotifyEnd")), "title");
        Check(body.Length is > 0 and <= 4096 && body.Count(c => c == '\n') == 6, "description");
        int length = title.Length + body.Length;
        Check(length <= 1150, $"single embed {length}");
        maxEmbed = Math.Max(maxEmbed, length);
        total += length;
        var result = title + "\n" + body;
        Check(!result.Contains(sample.Id.ToString()) && !result.Contains("765432"), "leaked ID");
        entries.Add(result);
    }
    Check(total <= 6000, "combined limits");
    return entries.ToArray();
}

var localized = new HashSet<string>();
var hostile = "@everyone\n@here\r<@1234> <#999> [spam](https://test.invalid)\t*`_~~||\u202E\u2028";
var longText = string.Concat(Enumerable.Repeat("🎯長文", 500));
var huge = new Point(float.MinValue, float.MinValue);
var largeSpot = new Location(0, 0, longText, huge, huge);
foreach (var code in Loc.Codes)
{
    var probe = Parse(DiscordPayload.Test(code));
    Check(!probe.TryGetProperty("embeds", out _), "test notification");
    var test = probe.GetProperty("content").GetString()!;
    Check(test.Length is > 0 and <= 2000 && test.Contains("Target Ledger") &&
        !test.Contains("WorldA") && !test.Contains("WorldB") && !test.Contains("2026"), "test privacy");
    Check(localized.Add(test), "unique language");
    var first = Parse(DiscordPayload.Start([sample], code)).GetProperty("embeds")[0];
    string begin = first.GetProperty("title").GetString() + "\n" + first.GetProperty("description").GetString();
    foreach (var value in new[] { "Test Observer", "Test Player", "WorldA", "WorldB", "開始マップ",
        "2026-12-12 23:59:58.123 UTC+09:00", "X 20.1  Y 22.2", "X 1.3  Y 4.4",
        Loc.Get(code, "NotifyStart"), Loc.Get(code, "Other"), Loc.Get(code, "Self") })
        Check(begin.Contains(value), $"missing start {code} {value}");
    Check(!begin.Contains(Loc.Get(code, "NotifyEnd")) && !begin.Contains(Loc.Get(code, "Elapsed")), "No fictitious end");
    var text = Read([sample], code).Single();
    foreach (var value in new[] { "Test Observer", "Test Player", "WorldA", "WorldB", "開始マップ", "終了マップ",
        "2026-12-12 23:59:58.123 UTC+09:00", "2026-12-13 00:00:03.222 UTC+09:00", "00:00:05.099",
        "X 20.1  Y 22.2", "X 1.3  Y 4.4", "X 10.5  Y 11.6", "X 0.7  Y 8.8",
        Loc.Get(code, "Self"), Loc.Get(code, "Other"), Loc.Get(code, "Elapsed"), Loc.Get(code, "Start") })
        Check(text.Contains(value), $"missing {code} {value}");

    foreach (var reason in Enum.GetValues<EndReason>())
    {
        var longest = sample with
        {
            Owner = longText, Player = longText, From = largeSpot, To = largeSpot, DurationMs = long.MaxValue,
            End = start.ToOffset(TimeSpan.FromHours(-3.5)), Reason = reason
        };
        var batch = Read(Enumerable.Repeat(longest, 5).ToArray(), code);
        Check(batch.All(item => item.Contains(Loc.Get(code, reason.ToString())) &&
            item.Contains("UTC-03:30") && item.Contains('…') && !item.Contains('�')), "Unicode and offsets");
    }

    var dirty = sample with
    {
        Owner = hostile, Player = "Unknown@#7654321",
        From = new(0, 0, hostile, null, new(float.NaN, float.PositiveInfinity)),
        To = new(0, 0, "#7654323 / #7654324", null, null)
    };
    var bad = Read([dirty], code).Single();
    foreach (var forbidden in new[] { "@", "<", ">", "#", "[", "]", "https:", ".invalid", "~", "_", "`", "|",
        "\u202E", "\u2028", "\t", "\r", "NaN", "Infinity" })
        Check(!bad.Contains(forbidden), $"unsafe {forbidden}");
    Check(bad.Count(c => c == '—') >= 5 && bad.Count(c => c == '*') == 12, "unknown data / markup");
}

Check(DiscordPayload.Build([sample], "xx").SequenceEqual(DiscordPayload.Build([sample], "en")), "fallback");
Check(DiscordPayload.Start([sample], "xx").SequenceEqual(DiscordPayload.Start([sample], "en")), "start fallback");
Check(DiscordPayload.Test("xx").SequenceEqual(DiscordPayload.Test("en")), "test fallback");
Check(Encoding.UTF8.GetString(DiscordPayload.Build([sample], "ja")).Contains("開始マップ"), "raw UTF-8");
for (int n = 0; n <= 6; n++)
{
    var batch = Enumerable.Range(0, n).Select(i => sample with { Player = $"Actor{i}" }).ToArray();
    if (n is 0 or 6)
    {
        try { DiscordPayload.Build(batch, "ja"); throw new Exception("invalid count accepted"); }
        catch (ArgumentOutOfRangeException) { checks++; }
    }
    else
    {
        var result = Read(batch, "ja");
        for (int i = 0; i < n; i++) Check(result[i].Contains($"Actor{i}"), "order");
    }
}
Console.WriteLine($"{checks} checks passed. Longest tested embed {maxEmbed} UTF-16 units.");
foreach (var code in new[] { "ja", "en" })
    Console.WriteLine($"{code} test / one / five (bytes): {DiscordPayload.Test(code).Length} / " +
        $"{DiscordPayload.Build([sample], code).Length} / {DiscordPayload.Build(Enumerable.Repeat(sample, 5).ToArray(), code).Length}");
