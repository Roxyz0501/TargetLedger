using System.Diagnostics;
using System.Text.Json;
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
    int baselineChecks = checks;
    var settingsPath = Path.Combine(workspace.FullName, "settings.json");
    ConfigurationStore OpenSettings() => new(settingsPath, () => "ja", ex => throw ex);
    using (var fresh = OpenSettings())
        Assert(!fresh.Value.ScreenshotsEnabled, "Screenshots enabled by default");
    File.WriteAllText(settingsPath, """{"Enabled":true,"Language":"de","ChatEnabled":false}""");
    using (var legacy = OpenSettings())
    {
        var cfg = legacy.Value;
        long deadline = Environment.TickCount64 + 60_001;
        legacy.Tick(deadline);
        Assert(cfg.Language == "de" && !cfg.ChatEnabled && !cfg.ScreenshotsEnabled && legacy.Writes == 0,
            "Legacy configuration opt-in or migration churn");
        cfg.ScreenshotsEnabled = true;
        cfg.ScreenshotsEnabled = false;
        legacy.Tick(deadline += 60_000);
        Assert(legacy.Writes == 0, "Reverted screenshot setting should not save");
        cfg.ScreenshotsEnabled = true;
        legacy.Tick(deadline + 59_999);
        Assert(legacy.Writes == 0, "Early save");
        legacy.Tick(deadline += 60_000);
        legacy.Tick(deadline + 60_000);
        Assert(legacy.Writes == 1 && !cfg.DiscordEnabled && !cfg.ChatEnabled, "Screenshot setting not independent");
        cfg.Language = "fr"; // Retain a backup with capture explicitly enabled.
    }
    using (var reopened = OpenSettings())
        Assert(reopened.Value.ScreenshotsEnabled && reopened.Value.Language == "fr", "Screenshot opt-in not persisted");
    File.WriteAllText(settingsPath, "!");
    using (var recovered = OpenSettings())
        Assert(recovered.Recovered && !recovered.Reset && recovered.Value.Language == "de" &&
            !recovered.Value.ScreenshotsEnabled && recovered.Writes == 1, "Backup must not re-enable capture");
    using (var reopened = OpenSettings())
        Assert(!reopened.Value.ScreenshotsEnabled && !reopened.Recovered, "Recovery opt-out was not persisted");

    var reference = Session(0);
    var oldJson = JsonSerializer.SerializeToUtf8Bytes(new
    {
        reference.Id, reference.Owner, reference.Player, reference.Start, reference.End,
        reference.DurationMs, reference.From, reference.To, reference.Reason
    });
    var old = JsonSerializer.Deserialize<TargetSession>(oldJson)!;
    Assert(old == reference && old.ScreenshotId == null, "Pre-link session unreadable");
    Assert(JsonSerializer.SerializeToUtf8Bytes(old).SequenceEqual(oldJson), "Unlinked session grew");
    var group = Guid.NewGuid();
    var individual = Guid.NewGuid();
    var rows = new List<TargetSession>();
    var book = new SessionBook(rows.Add);
    var actor = new Actor(1, 1);
    var other = new Actor(2, 2);
    var replacement = new Actor(1, 3);
    var at = new Stamp(now, 0);
    var after = new Stamp(now.AddSeconds(2), 2000);
    Assert(book.Begin(actor, "Self", "First", at, start, group) &&
        book.Begin(other, "Self", "Second", at, start, group), "Simultaneous linked starts");
    Assert(!book.Begin(actor, "Self", "Duplicate", at, start, individual) &&
        book.Active.All(row => row.ScreenshotId == group), "Duplicate rewrote screenshot link");
    book.Finish(other, after, EndReason.Released, end);
    book.Begin(replacement, "Self", "Third", after, start, individual);
    Assert(rows.Count == 2 && rows.All(row => row.ScreenshotId == group) &&
        rows[1].Reason == EndReason.Lost && book.Active.Single().ScreenshotId == individual, "Slot replacement link");
    book.Begin(other, "Self", "Unlinked", after, start);
    var unlinked = book.Active.Single(row => row.Player == "Unlinked");
    Assert(unlinked.ScreenshotId == null && !JsonSerializer.Serialize(unlinked).Contains("ScreenshotId"),
        "Unlinked active target grew");
    book.Close(EndReason.Zone, after);
    Assert(rows.Single(row => row.Player == "Third").ScreenshotId == individual &&
        rows.Single(row => row.Player == "Unlinked").ScreenshotId == null, "Shutdown links crossed actors");
    var mixedHistory = Path.Combine(workspace.FullName, "mixed");
    using (var save = new HistoryStore(mixedHistory))
    {
        Assert(save.TryAdd(old) && rows.All(row => save.TryAdd(row)), "Mixed history enqueue");
        save.Flush();
        Assert(!save.Failed && save.Revision == 1, "Mixed sessions split a batch");
    }
    using (var reopened = new HistoryStore(mixedHistory))
        Assert(Load(reopened).Rows.SequenceEqual(rows.AsEnumerable().Reverse().Append(old)), "Stored links changed after restart");
    int growth = JsonSerializer.SerializeToUtf8Bytes(reference with { ScreenshotId = group }).Length - oldJson.Length;
    Console.WriteLine($"{checks - baselineChecks} screenshot storage checks, unlinked +0 B, linked +{growth} B per JSON session.");
    int beforeDutyChecks = checks;
    string dutyPath = Path.Combine(workspace.FullName, "duties.json");
    ConfigurationStore OpenDuty() => new(dutyPath, () => "ja", ex => throw ex);
    using (var fresh = OpenDuty())
        Assert(!fresh.Value.PauseInCombatDuties && fresh.Value.Enabled, "Opt-in default for new profiles");
    File.WriteAllText(dutyPath, """{"Enabled":false,"Language":"de","ChatEnabled":false}""");
    using (var legacy = OpenDuty())
    {
        var cfg = legacy.Value;
        long first = Environment.TickCount64 + 60_001;
        legacy.Tick(first);
        Assert(!cfg.PauseInCombatDuties && !cfg.Enabled && legacy.Writes == 0, "Legacy opt-in and unchanged read");
        cfg.PauseInCombatDuties = true;
        cfg.PauseInCombatDuties = false;
        legacy.Tick(first += 60_000);
        Assert(legacy.Writes == 0, "Reverted pause option caused a write");
        cfg.PauseInCombatDuties = true;
        legacy.Tick(first + 59_999);
        Assert(!cfg.Enabled && !cfg.ChatEnabled && !cfg.ScreenshotsEnabled && legacy.Writes == 0, "Independent delayed setting");
        legacy.Tick(first += 60_000);
        legacy.Tick(first + 60_000);
        Assert(legacy.Writes == 1, "Pause option saved only once");
        Console.WriteLine($"Duty opt-in: {legacy.Writes} write, {legacy.Bytes} logical bytes.");
    }
    using (var restored = OpenDuty())
    {
        Assert(restored.Value.PauseInCombatDuties && !restored.Value.Enabled, "Opt-in lost on restart");
        restored.Value.Enabled = true;
        Assert(restored.Value.PauseInCombatDuties, "Enabling monitoring changed the duty preference");
    }
    using (var active = OpenDuty())
        Assert(active.Value.PauseInCombatDuties && active.Value.Enabled, "Exit flush lost independent settings");
    File.WriteAllText(dutyPath, "!");
    using (var backup = OpenDuty())
        Assert(backup.Recovered && !backup.Reset && backup.Value.PauseInCombatDuties &&
            !backup.Value.Enabled && backup.Value.Language == "de" && backup.Writes == 1, "Restored duty preference from backup");
    using (var verified = OpenDuty())
        Assert(!verified.Recovered && !verified.Value.Enabled && verified.Value.PauseInCombatDuties,
            "Recovered preference not saved");
    Console.WriteLine($"{checks - beforeDutyChecks} duty configuration checks passed.");
    Console.WriteLine($"{checks} storage checks passed.");
}
finally { workspace.Delete(recursive: true); }
