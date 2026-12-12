using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TargetLedger;

internal static class DiscordPayload
{
    // JSON only, never rendered as HTML. Send CJK text as UTF-8 rather than \u escapes.
    private static readonly JsonSerializerOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly object NoMentions = new { parse = Array.Empty<string>() };
    private static readonly string[] End = ["終了日時", "Ended", "Ende", "Fin", "종료 시각", "结束时间", "結束時間"];
    private static readonly string[] Tests =
    [
        "通知のテストです。Discord に接続できました。",
        "Test notification. Discord is connected.",
        "Testnachricht. Die Verbindung mit Discord steht.",
        "Notification de test. La connexion à Discord fonctionne.",
        "테스트 알림입니다. Discord에 연결되었습니다.",
        "这是一条测试通知。已连接到 Discord。",
        "這是一則測試通知。已連線至 Discord。"
    ];

    private static int Language(string language)
    {
        int code = Array.IndexOf(Loc.Codes, language);
        return code < 0 ? 1 : code;
    }

    public static byte[] Test(string language) => JsonSerializer.SerializeToUtf8Bytes(
        new { content = "Target Ledger · " + Tests[Language(language)], allowed_mentions = NoMentions }, Options);

    private sealed record Image(string url);
    private sealed record Embed(string title, string description, int color,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Image? image);

    public static byte[] Build(IReadOnlyList<TargetSession> sessions, string language) =>
        Render(sessions, language, false, null);

    public static byte[] Start(IReadOnlyList<TargetSession> sessions, string language, DiscordFiles? files = null) =>
        Render(sessions, language, true, files);

    private static byte[] Render(IReadOnlyList<TargetSession> sessions, string language, bool starting, DiscordFiles? files)
    {
        if (sessions.Count is < 1 or > 5) throw new ArgumentOutOfRangeException(nameof(sessions));
        int code = Language(language);
        string other = Loc.Get(code, "Other"), self = Loc.Get(code, "Self");
        string start = Loc.Get(code, "Start"), elapsed = Loc.Get(code, "Elapsed");
        string heading = Loc.Get(code, starting ? "NotifyStart" : "NotifyEnd");
        var embeds = new Embed[sessions.Count];
        for (int i = 0; i < embeds.Length; i++)
        {
            var row = sessions[i];
            var title = $"{heading}  ·  {other}  {Safe(row.Player, 72)}  →  {self}  {Safe(row.Owner, 72)}";
            if (starting)
            {
                Image? image = files?.ForRow(i) is { } name ? new("attachment://" + name) : null;
                embeds[i] = new(title, Spot(start, row.Start, row.From), 0x62B2EE, image);
                continue;
            }
            var reason = Enum.IsDefined(row.Reason) ? Loc.Get(code, row.Reason.ToString()) : "—";
            var ms = Math.Max(0, row.DurationMs);
            var duration = string.Create(CultureInfo.InvariantCulture,
                $"{ms / 3600000:00}:{ms / 60000 % 60:00}:{ms / 1000 % 60:00}.{ms % 1000:000}");
            var description = $"**{elapsed}**  {duration}  ·  {reason}\n" +
                Spot(start, row.Start, row.From) + "\n" + Spot(End[code], row.End, row.To);
            embeds[i] = new(title, description, row.Reason == EndReason.Released ? 0x57CEBC : 0xF5B654, null);
        }
        if (files != null)
        {
            var attachments = Enumerable.Range(0, files.Count).Select(id => new { id, filename = DiscordFiles.Name(id) });
            return JsonSerializer.SerializeToUtf8Bytes(new { embeds, attachments, allowed_mentions = NoMentions }, Options);
        }
        return JsonSerializer.SerializeToUtf8Bytes(new { embeds, allowed_mentions = NoMentions }, Options);

        string Spot(string label, DateTimeOffset at, Location place)
        {
            string time = at.ToString("yyyy-MM-dd HH:mm:ss.fff 'UTC'zzz", CultureInfo.InvariantCulture);
            return $"**{label}**  {time}\n{Safe(place.Map, 120)}\n" +
                $"{other}  {Coord(place.Other)}  ·  {self}  {Coord(place.Self)}";
        }
    }

    private static string Coord(Point? point) => point is { } p && float.IsFinite(p.X) && float.IsFinite(p.Y)
        ? string.Create(CultureInfo.InvariantCulture, $"X {p.X:F1}  Y {p.Y:F1}") : "—";

    // Keep values on one line. Neutralize links, mentions and Markdown without
    // backslash escapes in the embed title. Never forward numeric fallback IDs.
    private static string Safe(string value, int limit)
    {
        if (string.IsNullOrWhiteSpace(value) || value.AsSpan().TrimStart().StartsWith("#")) return "—";
        int unknown = value.IndexOf("@#", StringComparison.Ordinal);
        var input = unknown < 0 ? value.AsSpan() : value.AsSpan(0, unknown);
        var text = new StringBuilder(Math.Min(limit, input.Length));
        bool space = false;
        foreach (var rune in input.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune) || Rune.IsControl(rune)) { space = text.Length > 0; continue; }
            if (Rune.GetUnicodeCategory(rune) == UnicodeCategory.Format) continue;
            if (text.Length + (space ? 1 : 0) + rune.Utf16SequenceLength > limit - 1)
            {
                text.Append('…');
                break;
            }
            if (space) { text.Append(' '); space = false; }
            if (rune.IsAscii && ("@#<>*_~[]`\\|:.".Contains((char)rune.Value)
                    || (text.Length == 0 && rune.Value is '-' or '+')))
                text.Append((char)(rune.Value + 0xFEE0));
            else if (rune.IsBmp) text.Append((char)rune.Value);
            else text.Append(rune.ToString());
        }
        return text.Length == 0 ? "—" : text.ToString();
    }
}
