namespace TargetLedger;

// Slot and entity are ephemeral. Neither leaves memory.
internal readonly record struct Actor(ushort Slot, uint Entity)
{
    public static bool Valid(uint id) => id is not (0 or 0xE0000000);
}

internal readonly record struct Stamp(DateTimeOffset Wall, long Tick)
{
    public static Stamp Now => new(DateTimeOffset.Now, Environment.TickCount64);
}

internal static class TargetChange
{
    // Ignore assignments that leave the local player's membership unchanged.
    public static bool Relevant(ulong local, uint source, ulong before, ulong after)
        => local != 0 && Actor.Valid(source) && source != (uint)local && (before == local) != (after == local);
}

internal sealed class SessionBook(Action<TargetSession, long> publish)
{
    public SessionBook(Action<TargetSession> publish) : this((row, _) => publish(row)) { }
    private readonly Dictionary<ushort, (Actor Actor, ActiveTarget Row)> open = [];
    private readonly List<ActiveTarget> rows = [];
    private readonly List<Actor> lost = [];
    public IReadOnlyList<ActiveTarget> Active => rows;
    public bool Contains(Actor actor) => open.TryGetValue(actor.Slot, out var current) && current.Actor == actor;

    public bool Begin(Actor actor, string owner, string player, Stamp at, Location start, Guid? screenshotId = null)
    {
        if (open.TryGetValue(actor.Slot, out var old))
        {
            if (old.Actor == actor) return false;
            Finish(old.Actor, at, EndReason.Lost, start with { Other = null });
        }
        ActiveTarget row = new(owner, player, at.Wall, start, at.Tick, screenshotId);
        open.Add(actor.Slot, (actor, row));
        rows.Add(row);
        return true;
    }

    public void Finish(Actor actor, Stamp at, EndReason reason, Location? location)
    {
        if (!Contains(actor)) return;
        open.Remove(actor.Slot, out var old);
        var row = old.Row;
        rows.Remove(row);
        // A zone transition or unload can invalidate both coordinates. Never reuse a start
        // coordinate as an end coordinate, or label a lost observation as a release.
        var to = location ?? row.From with { Self = null, Other = null };
        publish(new(Guid.NewGuid(), row.Owner, row.Player, row.Start, at.Wall,
            Math.Max(0, at.Tick - row.StartTick), row.From, to, reason, row.ScreenshotId), row.StartTick);
    }

    public void CheckMissing(Func<Actor, bool> present, Func<Location?> lastLocation, Stamp at)
    {
        lost.Clear();
        foreach (var item in open.Values)
            if (!present(item.Actor)) lost.Add(item.Actor);
        if (lost.Count == 0) return;
        var here = lastLocation();
        foreach (var actor in lost) Finish(actor, at, EndReason.Lost, here);
    }

    public void Close(EndReason reason, Stamp at, Func<Actor, Location?>? locate = null)
    {
        // .NET permits Remove during dictionary enumeration.
        foreach (var item in open.Values) Finish(item.Actor, at, reason, locate?.Invoke(item.Actor));
    }
}
