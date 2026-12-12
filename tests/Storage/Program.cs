using System.Diagnostics;
using TargetLedger;

var workspace = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N")));
var root = Path.Combine(workspace.FullName, "履歴");
int checks = 0;
var today = new DateOnly(2026, 12, 12);
var now = new DateTimeOffset(2026, 12, 12, 0, 0, 1, TimeSpan.FromHours(9));
var start = new Location(10, 12, "森 100%_☆", new(2, 3), new(34, 15));
var end = new Location(10, 14, "川", new(7.8f, 3.2f), null);
TargetSession Session(int i) => new(Guid.NewGuid(), "Me@World", $"Name {i:D4}@Other", now.AddSeconds(i),
    now.AddSeconds(i + 3), 3_000, start, end, EndReason.Released);

void Assert(bool ok, string message)
{
    checks++;
    if (!ok) throw new Exception(message);
}

HistoryPage Load(HistoryStore store, int number = 0, string term = "", DateOnly? day = null)
{
    store.Request(day, term, number);
    Assert(SpinWait.SpinUntil(() => !store.Loading, 5000), "Read timeout");
    Assert(!store.ReadFailed, store.ReadError ?? "Read failed");
    var page = store.Page!;
    Assert(page.Number == number && page.Search == term && page.Date == day, "Unexpected query");
    return page;
}

long Size() => new DirectoryInfo(root).EnumerateFiles("*.sqlite*").Sum(file => file.Length);

try
{
    var events = Enumerable.Range(0, 155).Select(Session).ToArray();
    var previous = Session(-2);
    var older = Session(-3 * 86400);
    var store = new HistoryStore(root);
    using (store)
    {
        Assert(Load(store).Rows.Length == 0 && !Directory.Exists(root), "Empty browse created history");
        store.Flush();
        Assert(store.Revision == 0 && !Directory.Exists(root), "Idle flush");
        Assert(store.TryAdd(previous), "Enqueue cross-midnight session");
        var timer = Stopwatch.StartNew();
        Assert(SpinWait.SpinUntil(() => store.Revision == 1 || store.Failed, 3000), "Batch delay");
        Assert(!store.Failed, store.WriteError ?? "Write failed");
        Console.WriteLine($"First automatic write {timer.ElapsedMilliseconds} ms, {Size()} logical file bytes.");
        Assert(Load(store, day: today.AddDays(-1)).Rows.Single() == previous, "Start date or round-trip");
        Assert(Load(store, day: today).Rows.Length == 0, "End date leaked");
        foreach (var row in events) Assert(store.TryAdd(row), "Enqueue batch");
        Assert(store.TryAdd(previous) && store.TryAdd(older), "Late/duplicate enqueue");
        store.Flush();
        Assert(!store.Failed && store.Revision == 4, store.WriteError ?? "Batch count");
        var bytes = Size();
        Console.WriteLine($"157 unique sessions, 3 days: {store.Revision} batches, {bytes} logical file bytes.");
        var first = Load(store);
        Assert(first.Dates.SequenceEqual(new[] { today, today.AddDays(-1), today.AddDays(-3) }), "Dates");
        Assert(first.Rows.Length == 50 && first.Rows[0] == events[^1] && first.HasNext, "First page");
        var before = GC.GetAllocatedBytesForCurrentThread();
        timer.Restart();
        for (var i = 0; i < 100_000; i++) store.Request(null, "", 0);
        timer.Stop();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Console.WriteLine($"100000 unchanged requests: {allocated} B, {timer.Elapsed.TotalMilliseconds:F3} ms.");
        Assert(!store.Loading && ReferenceEquals(store.Page, first) && allocated == 0, "Idle cache");
        var all = first.Rows.ToList();
        for (int i = 1; i < 4; i++) all.AddRange(Load(store, i).Rows);
        Assert(!store.Page!.HasNext && all.SequenceEqual(events.Reverse().Append(previous).Append(older)), "Paging");
        Assert(ReferenceEquals(first, Load(store)), "Cached first page");
        Assert(Load(store, 3, "100%_").Rows.Length == 7, "Direct jump and literal wildcard");
        Assert(Load(store, 0, "nAME 0003").Rows.Single() == events[3], "Player search");
        Assert(Load(store, 0, "ME@world").HasNext && Load(store, 0, "川").HasNext, "Owner, end map");
        Assert(Load(store, 0, "' OR 1=1; --").Rows.Length == 0, "Literal query");
        Assert(Load(store, 0, "森", today.AddDays(-3)).Rows.Single() == older, "Date and map search");
        Assert(Size() == bytes && store.Revision == 4, "Reads mutated history");
        Assert(store.TryAdd(Session(200)), "Dispose enqueue");
    }
    long saved = Size();
    Assert(!store.TryAdd(Session(201)), "Writes accepted after Dispose");
    store.Flush();
    store.Retry();
    store.Refresh();
    store.Request(null, "", 0);
    Assert(!store.Loading && Size() == saved, "Activity after Dispose");

    using (var a = new HistoryStore(root))
    using (var b = new HistoryStore(root))
    {
        Assert(Load(a, term: "0200").Rows.Length == 1, "Shutdown flush");
        Assert(Load(a, 3).Rows.Length == 8, "Direct page after restart");
        var shared = Session(300);
        Assert(a.TryAdd(shared) && b.TryAdd(shared), "Concurrent duplicate");
        for (int i = 0; i < 60; i++)
        {
            a.TryAdd(Session(400 + i));
            b.TryAdd(Session(500 + i));
        }
        Parallel.Invoke(a.Flush, b.Flush, b.Flush, a.Flush);
        Assert(!a.Failed && !b.Failed, a.WriteError ?? b.WriteError ?? "Concurrent write");
        a.Refresh();
        Assert(Load(a, 5).Rows.Length == 29, "Concurrent count and duplicate suppression");
        Assert(Load(a, term: "0300").Rows.Single() == shared, "Shared session id");
        for (int i = 0; i < 100; i++) a.Request(null, $"Name {i:D4}", 0);
        Assert(Load(a, term: "Name 0099").Rows.Single() == events[99], "Stale read replaced a new search");
        b.TryAdd(Session(1999));
        b.Flush();
        a.Refresh();
        Assert(Load(a, term: "1999").Rows.Length == 1, "External refresh");
    }

    string blocked = Path.Combine(workspace.FullName, "blocked");
    File.WriteAllText(blocked, "temporary obstruction");
    using (var failed = new HistoryStore(blocked))
    {
        failed.TryAdd(events[0]);
        var timer = Stopwatch.StartNew();
        failed.Flush();
        Assert(failed.Failed && failed.WriteError != null && timer.ElapsedMilliseconds >= 355 && timer.ElapsedMilliseconds < 3000, "Retry limit");
        for (int i = 1; i < 2048; i++)
            if (!failed.TryAdd(Session(i))) throw new Exception("Early overflow");
        Assert(!failed.TryAdd(Session(2049)), "Queue cap");
        File.Delete(blocked);
        failed.Flush();
        Assert(failed.Failed && failed.Revision == 0 && !Directory.Exists(blocked), "Automatic replay after pause");
        failed.Retry();
        failed.Flush();
        Assert(!failed.Failed && failed.Revision == 32 && Load(failed, 40).Rows.Length == 48, "Manual replay");
    }

    var bad = Path.Combine(root, "2026-12-14.sqlite");
    File.WriteAllText(bad, new string('x', 4096));
    using (var broken = new HistoryStore(root))
    {
        broken.Request(null, "", 0);
        Assert(SpinWait.SpinUntil(() => !broken.Loading, 3000) && broken.ReadFailed, "Read retry limit");
        File.Delete(bad);
        broken.Request(null, "", 0);
        Assert(!broken.Loading && broken.ReadFailed, "Repeated automatic read");
        broken.Refresh();
        Assert(Load(broken).Rows.Length == 50, "Manual read retry");
    }
    string interrupted = Path.Combine(workspace.FullName, "interrupted");
    var misplaced = Directory.CreateDirectory(Path.Combine(interrupted, "2026-12-11.sqlite"));
    using (var restart = new HistoryStore(interrupted))
    {
        restart.TryAdd(events[0]);
        restart.TryAdd(previous);
        restart.Flush();
        Assert(restart.Failed && File.Exists(Path.Combine(interrupted, "2026-12-12.sqlite")), "Partial multi-day write");
        misplaced.Delete();
        restart.Retry();
        restart.Flush();
        Assert(Load(restart).Rows.SequenceEqual(new[] { events[0], previous }), "Idempotent partial replay");
        var historical = Load(restart, day: today.AddDays(-1));
        restart.TryAdd(events[1]);
        restart.Flush();
        Assert(ReferenceEquals(historical, Load(restart, day: today.AddDays(-1))), "Unchanged day invalidated");
        var filtered = Load(restart, term: "0099");
        restart.TryAdd(events[2]);
        restart.Flush();
        Assert(ReferenceEquals(filtered, Load(restart, term: "0099")), "Unrelated search invalidated");
        restart.TryAdd(events[99]);
        restart.Flush();
        Assert(Load(restart, term: "0099").Rows.Single() == events[99], "Matching save did not invalidate");
        File.WriteAllBytes(Path.Combine(interrupted, "2026-12-15.sqlite"), []);
        restart.Refresh();
        Assert(Load(restart).Rows.Length == 5, "Interrupted first write obscured other days");
    }
    Console.WriteLine($"{checks} storage checks passed.");
}
finally { workspace.Delete(recursive: true); }
