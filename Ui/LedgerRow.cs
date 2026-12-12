using System.Globalization;

namespace TargetLedger;

// These strings are built only as rows scroll into view. Elapsed time changes once per second.
internal sealed class LedgerRow
{
    public readonly record struct Spot(string Map, string Self, string Other, string Id);

    public readonly object Source;
    public readonly Guid? ScreenshotId;
    public readonly DateTimeOffset Started;
    public readonly string Player, Owner, Start, End, StartZone, EndZone, Reason;
    public readonly Spot From;
    public readonly Spot? To;
    public readonly bool Confirmed;
    private readonly long startTick;
    private long displayedSecond = -1;
    private string duration;

    public LedgerRow(TargetSession row, int language)
    {
        Source = row;
        ScreenshotId = row.ScreenshotId;
        Started = row.Start;
        Player = row.Player;
        Owner = row.Owner;
        Start = Stamp(row.Start);
        End = Stamp(row.End);
        StartZone = Offset(row.Start);
        EndZone = Offset(row.End);
        From = Format(row.From, language);
        To = Format(row.To, language);
        duration = Duration(row.DurationMs, true);
        Reason = Loc.Get(language, row.Reason.ToString());
        Confirmed = row.Reason == EndReason.Released;
    }

    public LedgerRow(ActiveTarget row, int language)
    {
        Source = row;
        ScreenshotId = row.ScreenshotId;
        Started = row.Start;
        Player = row.Player;
        Owner = row.Owner;
        Start = Stamp(row.Start);
        StartZone = Offset(row.Start);
        From = Format(row.From, language);
        startTick = row.StartTick;
        duration = Reason = End = EndZone = string.Empty;
    }

    public string Elapsed(long now)
    {
        if (To.HasValue) return duration;
        long elapsed = Math.Max(0, now - startTick);
        if (elapsed / 1000 != displayedSecond)
        {
            displayedSecond = elapsed / 1000;
            duration = Duration(elapsed, false);
        }
        return duration;
    }

    private static string Duration(long ms, bool millis)
    {
        var time = string.Create(CultureInfo.InvariantCulture, $"{ms / 3600000:00}:{ms / 60000 % 60:00}:{ms / 1000 % 60:00}");
        return millis ? string.Create(CultureInfo.InvariantCulture, $"{time}.{ms % 1000:000}") : time;
    }

    private static string Stamp(DateTimeOffset date) => date.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
    private static string Offset(DateTimeOffset date) => date.ToString("'UTC'zzz", CultureInfo.InvariantCulture);

    private static Spot Format(Location location, int language)
    {
        string Coord(string key, Point? point)
        {
            var label = Loc.Get(language, key);
            return point is { } p
                ? string.Create(CultureInfo.InvariantCulture, $"{label}   X {p.X:F1}   Y {p.Y:F1}")
                : $"{label}   —";
        }
        string id = $"#{location.TerritoryId} / #{location.MapId}";
        return new(string.IsNullOrWhiteSpace(location.Map) ? id : location.Map,
            Coord("Self", location.Self), Coord("Other", location.Other), id);
    }
}
