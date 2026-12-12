using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using Dalamud.Plugin.Services;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using Lumina;
using Lumina.Excel.Sheets;
using TargetLedger;
using Map = Lumina.Excel.Sheets.Map;

int checks = 0;
void Check(bool ok, string message)
{
    checks++;
    if (!ok) throw new InvalidOperationException(message);
}

const uint local = 0x10000001, other = 0x10000002, none = 0xE0000000;
foreach (uint src in new[] { 0u, none, local, other })
foreach (ulong before in new ulong[] { 0, none, local, other, local + (1UL << 32) })
foreach (ulong after in new ulong[] { 0, none, local, other, local + (1UL << 32) })
    Check(TargetChange.Relevant(local, src, before, after) ==
          (src == other && (before == local || after == local) && before != after), "edge filter");
Check(!TargetChange.Relevant(0, other, 0, local), "not logged in");

foreach (var type in new uint[] { 2, 3, 4, 5, 6, 7, 9, 20, 21, 26, 27, 28, 29, 30, 37, 38, 39, 40 })
    Check(CombatDuty.Classify(type, 0, 1), $"combat content {type}");
foreach (var use in new uint[] { 9, 28, 31, 37, 43, 62 })
    Check(CombatDuty.Classify(0, use, 0), $"combat area without finder row {use}");
foreach (var use in new uint[] { 0, 1, 2, 3, 7, 12, 13, 14, 15, 23, 34, 46, 47, 49, 60 })
    Check(!CombatDuty.Classify(0, use, 0), $"non-combat area {use}");
Check(!CombatDuty.Classify(16, 47, 0) && !CombatDuty.Classify(19, 3, 0), "gathering and Mahjong");
Check(CombatDuty.Classify(22, 43, 583) && !CombatDuty.Classify(22, 34, 0), "mixed seasonal activities");
Check(CombatDuty.Classify(23, 26, 131) && !CombatDuty.Classify(23, 38, 234), "hunt and gathering");
Check(!CombatDuty.Contains(null, null) && !CombatDuty.Classify(999, 1, 0), "unclassified outdoor activity");

var owner = new Observer(local, "Owner@A", new Area(129, 73));
var when = new DateTimeOffset(2026, 12, 11, 23, 59, 59, 800, TimeSpan.FromHours(9));
var start = new Stamp(when, 10000);
var finish = new Stamp(when.AddMilliseconds(517), 10517);
var fromHere = new Location(129, 73, "Port", new(14, 25), new(10.1f, 24.1f));
var toThere = new Location(129, 74, "Port 2", new(17, 26), new(11.9f, 20));
var rawOther = new Vector2(-65.432f, 123.456f);
var rawSelf = new Vector2(12.389f, -30.77f);
MapLinkPayload[] Links(SeString message) => SeString.Parse(message.Encode()).Payloads.OfType<MapLinkPayload>().ToArray();
foreach (var language in Loc.Codes)
{
    var line = ChatNotice.Build(language, "Viewer One@Sample", fromHere, rawOther, rawSelf);
    var decoded = SeString.Parse(line.Encode());
    var links = Links(line);
    Check(decoded.TextValue.Contains("Viewer One@Sample") && decoded.TextValue.Contains("Port"), "player and map");
    Check(decoded.TextValue.Contains(Loc.Get(language, "Other")) && decoded.TextValue.Contains(Loc.Get(language, "Self")), "localized labels");
    Check(links.Length == 2 && links[0].DataString == "m:129,73,-65432,123456" &&
        links[1].DataString == "m:129,73,12389,-30770", "distinct raw world coordinates");
    Check(decoded.TextValue.Contains("X 10.1 Y 24.1") && decoded.TextValue.Contains("X 14.0 Y 25.0"), "labels show projected coordinates");
    var terminator = RawPayload.LinkTerminator.Encode();
    Check(decoded.Payloads.Count(p => p.Encode().SequenceEqual(terminator)) == 2, "two separate terminated links");
    if (language == "ja") Console.WriteLine(decoded.TextValue);
}
Check(Links(ChatNotice.Build("ja", "A", fromHere, rawOther, null)).Single().RawX == -65432, "no local position");
Check(Links(ChatNotice.Build("ja", "A", fromHere with { Other = null }, rawOther, rawSelf)).Single().RawY == -30770,
    "no remote position");
Check(Links(ChatNotice.Build("ja", "A", fromHere with { MapId = 0 }, rawOther, rawSelf)).Length == 0, "unknown map");
Check(Links(ChatNotice.Build("ja", "A", fromHere with { TerritoryId = 65536 }, rawOther, rawSelf)).Length == 0, "out of range id");
Check(Links(ChatNotice.Build("ja", "A", fromHere, new(float.NaN, 0), new Vector2(float.MaxValue, 0))).Length == 0,
    "invalid raw positions");
Check(Links(ChatNotice.Build("ja", "A", fromHere, Vector2.Zero, null)).Single().DataString == "m:129,73,0,0", "valid origin");
Actor one = new(2, other), two = new(4, other + 1), replacement = new(2, other + 2);
unsafe
{
    Character source = default;
    source.EntityId = one.Entity;
    source.ObjectIndex = one.Slot;
    source.ObjectKind = ObjectKind.Pc;
    source.HomeWorld = 55;
    source.NameString = "Player One";
    source.TargetId.Id = local;
    source.Position.X = 12;
    source.Position.Y = 38;
    source.Position.Z = -14;
    var signal = TargetFeed.Copy(owner, &source, new(1, 2), start);
    source.NameString = "New Occupant";
    source.Position.Z = -1;
    source.TargetId.Id = none;
    var change = TargetFeed.Copy(owner, &source, null, finish);
    Check(signal.Actor == one && signal.Observer == owner && signal.StartName == "Player One" && signal.World == 55, "identity copy");
    Check(signal.Other == new Vector2(12, -14) && signal.Self == new Vector2(1, 2) && signal.At == start, "XZ at capture");
    Check(change.StartName == null && change.At == finish && change.Other.Y == -1 && change.Self == null, "release capture");
    Check(owner.Lifetime == (owner with { Area = new(129, 74) }).Lifetime, "floor preserves lifetime");
    var config = new Configuration();
    using var feed = new TargetFeed(null!, DispatchProxy.Create<IFramework, BackgroundCallback>(), null!, config);
    feed.Bind(owner);
    source.Name.Clear();
    source.NameString = "Player One";
    source.TargetId.Id = local;
    feed.Observe(owner, &source, none);
    feed.Observe(owner, &source, local);
    var nextFloor = owner with { Area = new(129, 74) };
    feed.Bind(nextFloor);
    source.TargetId.Id = other;
    feed.Observe(nextFloor, &source, local);
    if (feed.Error != null) throw new Exception("Simulated callback", feed.Error);
    bool received = feed.TryRead(out var first);
    Check(received && first.StartName == "Player One" && first.Observer.Area.Map == 73, $"queued start {received} {first}");
    Check(feed.TryRead(out var end) && end.StartName == null && end.Observer.Area.Map == 74 && !feed.HasPending, "same-frame release");
    Check(!first.Screenshot && !end.Screenshot, "no image requested by default");
    config.ScreenshotsEnabled = true;
    source.TargetId.Id = local;
    feed.Observe(nextFloor, &source, other);
    source.TargetId.Id = other;
    feed.Observe(nextFloor, &source, local);
    config.ScreenshotsEnabled = false;
    Check(feed.TryRead(out var shot) && shot.Screenshot && shot.StartName != null, "start opt-in copied at signal");
    Check(feed.TryRead(out var release) && !release.Screenshot && release.StartName == null, "never capture a release");
    feed.Bind(new Observer(local, "Replacement", owner.Area));
    feed.Observe(owner, &source, local);
    Check(!feed.HasPending, "drop stale zone notification");
    feed.Bind(owner);
    config.Enabled = false;
    feed.Observe(owner, &source, local);
    Check(!feed.HasPending, "disabled");
    config.Enabled = true;
    for (int i = 0; i < 513; ++i) feed.Observe(owner, &source, local);
    int queued = 0;
    while (feed.TryRead(out _)) queued++;
    Check(feed.Failed && queued == 512, "bounded queue");
    feed.Retry();
    Check(!feed.Failed, "explicit recovery");
}
var completed = new List<TargetSession>();
var starts = new List<string>();
var book = new SessionBook(completed.Add);
void Begin(Actor a)
{
    var name = $"Viewer@{a.Entity}";
    if (book.Begin(a, owner.Name, name, start, fromHere)) starts.Add(name);
}
void Release(Actor a) => book.Finish(a, finish, EndReason.Released, toThere);
Release(one);
Check(starts.Count == 0, "orphan release is silent");
Begin(one);
Check(starts.SequenceEqual(new[] { $"Viewer@{one.Entity}" }), "name and world immediately at start");
Begin(two);
Check(!book.Begin(one, "wrong", "duplicate", finish, toThere), "repeated start suppressed");
Check(starts.Count == 2 && starts[1] == $"Viewer@{two.Entity}", "one notice per actor");
Check(book.Active.Count == 2 && completed.Count == 0 && book.Active[0].Start == when, "duplicate/parallel");
Release(two);
Release(two);
Release(one);
Check(completed.Count == 2 && book.Active.Count == 0 && completed[0].Player != completed[1].Player, "out of order");
Check(starts.Count == 2, "end does not create a second start");
Check(completed.All(row => row.DurationMs == 517 && row.Start == when && row.End == finish.Wall &&
    row.From == fromHere && row.To == toThere && row.Owner == owner.Name), "duration / day rollover");
Begin(one);
Begin(replacement);
Check(starts.Count == 4 && starts[2] == starts[0] && starts[3] != starts[2], "retarget and slot reuse");
Release(one);
Check(book.Contains(replacement) && completed[^1].Reason == EndReason.Lost && completed[^1].To.Other == null, "slot reuse");
book.Finish(replacement, new(when.AddHours(-1), 13000), EndReason.Released, toThere);
Check(completed[^1].DurationMs == 3000, "wall clock rollback");
Begin(one);
Begin(two);
book.CheckMissing(a => a == two, () => toThere with { Other = null }, finish);
Check(book.Active.Count == 1 && completed[^1].Reason == EndReason.Lost && completed[^1].To.Other == null, "despawn");
book.Close(EndReason.Zone, finish, _ => toThere with { Self = null, Other = null });
Check(completed[^1].To.MapId == 74 && completed[^1].To.Self == null && completed[^1].Reason == EndReason.Zone, "zone after floor change");
foreach (var reason in new[] { EndReason.Logout, EndReason.Unloaded, EndReason.Disabled, EndReason.CombatDuty })
{
    Begin(one);
    Begin(two);
    var n = completed.Count;
    book.Close(reason, finish);
    book.Close(reason, finish);
    Check(book.Active.Count == 0 && completed.Count == n + 2 && completed[^1].Reason == reason, "close once");
}
Check(completed.Select(x => x.Id).Distinct().Count() == completed.Count, "unique sessions");
Check(starts.Count == completed.Count, "one end per start including despawn and close");
foreach (string code in Loc.Codes)
{
    Location where = toThere with { SelfWorld = rawSelf, OtherWorld = rawOther };
    foreach (var reason in Enum.GetValues<EndReason>())
    {
        var row = completed[0] with { Reason = reason, To = where };
        var message = ChatNotice.End(code, row);
        Check(message.TextValue.Contains(row.Player) && message.TextValue.Contains("00:00:00.517") &&
            message.TextValue.Contains(Loc.Get(code, reason.ToString())), "end contains observer, elapsed and reason");
        var markers = Links(message);
        Check(markers.Length == 2 && markers[0].DataString == "m:129,74,-65432,123456" &&
            markers[1].DataString == "m:129,74,12389,-30770", "end links use final location");
    }
    var unknown = completed[0] with { Reason = EndReason.Lost, To = where with { Other = null, Self = null } };
    Check(Links(ChatNotice.End(code, unknown)).Length == 0, "never reuse start or stale end links");
    Check(ChatNotice.End(code, unknown with { DurationMs = 0 }).TextValue.Contains("00:00:00.000"), "same tick end");
    Check(ChatNotice.End(code, unknown with { DurationMs = 90_062_003 }).TextValue.Contains("25:01:02.003"), "more than one day");
}

var sandbox = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "test-" + Guid.NewGuid().ToString("N")));
try
{
    var directory = Path.Combine(sandbox.FullName, "history");
    using (var history = new HistoryStore(directory))
    {
        var recorder = new SessionBook(row => Check(history.TryAdd(row), "enqueue"));
        recorder.Begin(one, owner.Name, "Player@Home", start, fromHere);
        Check(!Directory.Exists(directory) && history.Revision == 0, "no idle/open write");
        recorder.Finish(one, finish, EndReason.Released, toThere);
        history.Flush();
        Check(history.Revision == 1 && !history.Failed, "logout flush");
    }
    using (var history = new HistoryStore(directory))
    {
        history.Request(new(2026, 12, 11), "Player@Home", 0);
        Check(SpinWait.SpinUntil(() => !history.Loading, 5000) && history.Page?.Rows is [{ DurationMs: 517, Reason: EndReason.Released }] &&
              history.Page.Rows[0].To.Other == toThere.Other, "end-to-end roundtrip");
    }
    var file = Path.Combine(sandbox.FullName, "settings.json");
    var settings = new ConfigurationStore(file, () => "ja", ex => throw ex);
    long tick = Environment.TickCount64 + 60001;
    settings.Tick(tick);
    Check(settings.Writes == 1 && settings.Value.Language == "ja", "initialize");
    for (int i = 0; i < 10; i++) settings.Tick(tick += 60000);
    Check(settings.Writes == 1, "unchanged cycles");
    for (int i = 0; i < 100; i++) settings.Value.Enabled = i % 2 != 0;
    settings.Tick(tick += 60000);
    Check(settings.Writes == 1, "reverted");
    for (int i = 0; i < 100; i++) settings.Value.Enabled = i % 2 == 0;
    settings.Tick(tick + 59999);
    Check(settings.Writes == 1, "early save");
    settings.Tick(tick += 60000);
    Check(settings.Writes == 2, "batched");
    foreach (var lang in new[] { "de", "ko", "fr", "zh-Hans" })
    {
        settings.Value.Language = lang;
        Parallel.For(0, 20, i => settings.Flush());
    }
    Check(settings.Writes == 6 && sandbox.GetFiles("*.bak.*").Length == 3, "3 backups and single writer");
    settings.Value.Language = "zh-Hant";
    settings.Dispose();
    var bytes = settings.Bytes;
    settings.Value.Language = "ja";
    settings.Flush();
    Check(settings.Writes == 7 && settings.Bytes == bytes, "dispose flush and stop");
    Console.WriteLine($"Configuration: {settings.Writes} writes, {bytes} logical bytes.");
    using (var reloaded = new ConfigurationStore(file, () => throw new Exception(), ex => throw ex))
        Check(reloaded.Value.Language == "zh-Hant" && !reloaded.Value.Enabled && reloaded.Writes == 0, "saved choice");
    File.WriteAllText(file, "!");
    File.WriteAllText(sandbox.GetFiles("*.bak.*").OrderByDescending(x => x.Name).First().FullName, "!");
    using (var recovered = new ConfigurationStore(file, () => "ja", ex => throw ex))
        Check(recovered.Recovered && !recovered.Reset && recovered.Value.Language == "fr" &&
            recovered.Writes == 1 && sandbox.GetFiles("*.corrupt.*").Length == 1, "skip corrupt backup");
    int notices = 0;
    using (var broken = new ConfigurationStore(Path.Combine(file, "not-a-dir.json"), () => "ja", _ => notices++))
    {
        for (int i = 0; i < 10; i++) broken.Flush();
        Check(broken.Failed && notices == 2 && broken.Writes == 0, "stop after three failures");
    }

    string chatFile = Path.Combine(sandbox.FullName, "chat.json");
    File.WriteAllText(chatFile, """{"Enabled":true,"Language":"ja"}""");
    using (var chat = new ConfigurationStore(chatFile, () => "en", ex => throw ex))
    {
        Check(chat.Value.ChatEnabled && !chat.Value.DiscordEnabled, "existing config starts with local chat only");
        chat.Flush();
        Check(chat.Writes == 0, "no idle migration writes");
        chat.Value.ChatEnabled = false;
        Check(chat.Value.Enabled && !chat.Value.DiscordEnabled && chat.Writes == 0, "independent switch");
    }
    using (var chat = new ConfigurationStore(chatFile, () => "en", ex => throw ex))
        Check(!chat.Value.ChatEnabled && chat.Value.Enabled && chat.Value.Language == "ja", "muted after restart");

    // Exercise only the configuration boundary and Windows DPAPI with opaque fake
    // strings. There is no endpoint, sender or network operation in these tests.
    var initialChecks = checks;
    var cfg = Path.Combine(sandbox.FullName, "discord.json");
    File.WriteAllText(cfg, """{"Enabled":false,"Language":"de"}""");
    const string fakeA = "synthetic-config-fixture-A", fakeB = "synthetic-config-fixture-B";
    ConfigurationStore OpenSettings() => new(cfg, () => "ja", ex => throw ex);
    string Cipher()
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(cfg));
        return json.RootElement.GetProperty("ProtectedWebhook").GetString()!;
    }
    void CheckNoPlaintext()
    {
        foreach (var path in Directory.EnumerateFiles(sandbox.FullName, "discord.json*"))
        {
            var text = File.ReadAllText(path);
            Check(!text.Contains(fakeA) && !text.Contains(fakeB), "Cleartext in settings or backup");
        }
    }
    using (var legacy = OpenSettings())
    {
        var c = legacy.Value;
        Check(!c.Enabled && c.Language == "de" && !c.DiscordEnabled && c.ReadWebhook() == null && !c.DiscordLocked, "Legacy defaults");
        c.DiscordEnabled = true;
        legacy.Flush();
        Check(!c.DiscordEnabled && legacy.Writes == 0, "No enable without endpoint, no migration churn");
        long deadline = Environment.TickCount64 + 60000;
        Check(c.SetWebhook(fakeA) && c.HasWebhook && !c.DiscordEnabled, "Protect without auto-enable");
        c.DiscordEnabled = true;
        Check(c.DiscordEnabled && legacy.Writes == 0 && !c.Snapshot().ToString().Contains(fakeA), "No immediate write or secret in diagnostics");
        legacy.Tick(deadline);
        Check(legacy.Writes == 1 && c.ReadWebhook() == fakeA && !c.Snapshot().ToString().Contains(Cipher()), "DPAPI round trip");
        string encrypted = Cipher();
        Check(c.SetWebhook(fakeA) && c.DiscordEnabled, "Same endpoint preserves consent");
        legacy.Tick(deadline + 60000);
        Check(legacy.Writes == 1 && Cipher() == encrypted, "Same endpoint keeps ciphertext");
    }
    using (var loaded = OpenSettings())
    {
        var c = loaded.Value;
        Check(!c.DiscordEnabled && c.ReadWebhook() == fakeA && c.DiscordEnabled, "Enabled only after opening saved secret");
        Check(c.SetWebhook(fakeA) && c.DiscordEnabled, "Same endpoint after restart");
        loaded.Flush();
        Check(loaded.Writes == 0, "No rewrite after restart");
        Check(c.SetWebhook(fakeB) && !c.DiscordEnabled && c.ReadWebhook() == fakeB, "Destination change revokes consent");
        c.DiscordEnabled = true;
        foreach (var lang in new[] { "ko", "fr", "en", "ja" }) { c.Language = lang; loaded.Flush(); }
        Check(sandbox.GetFiles("discord.json.bak.*").Length == 3, "Encrypted backups bounded");
    }
    CheckNoPlaintext();
    File.WriteAllText(cfg, "!");
    using (var fallback = OpenSettings())
    {
        var c = fallback.Value;
        Check(fallback.Recovered && !fallback.Reset && c.ReadWebhook() == fakeB && !c.DiscordEnabled, "Recovery requires new opt-in");
        Check(fallback.Writes == 1 && c.Language == "en", "Recovery persisted");
    }
    using (var reopened = OpenSettings())
    {
        Check(reopened.Value.ReadWebhook() == fakeB && !reopened.Value.DiscordEnabled, "Consent remains off after restart");
        reopened.Value.DiscordEnabled = true;
    }
    var damaged = Convert.FromBase64String(Cipher());
    damaged[^1] ^= 0x40;
    File.WriteAllText(cfg, JsonSerializer.Serialize(new Settings(false, "en", true, Convert.ToBase64String(damaged))));
    using (var invalid = OpenSettings())
    {
        var c = invalid.Value;
        Check(c.ReadWebhook() == null && c.DiscordLocked && !c.HasWebhook && !c.DiscordEnabled, "Tampered ciphertext blocked");
        c.DiscordEnabled = true;
        Check(!c.DiscordEnabled && c.SetWebhook(fakeA) && !c.DiscordLocked && !c.DiscordEnabled, "Replace damaged secret explicitly");
        c.DiscordEnabled = true;
        Check(!c.SetWebhook(new string('x', 2049)) && c.DiscordLocked && !c.DiscordEnabled, "Protection failure closes gate");
        Check(c.SetWebhook(null) && !c.DiscordLocked && !c.HasWebhook && c.ReadWebhook() == null, "Explicit clear");
    }
    using (var cleared = OpenSettings())
        Check(!cleared.Value.DiscordEnabled && cleared.Value.ReadWebhook() == null &&
            !File.ReadAllText(cfg).Contains("ProtectedWebhook"), "Clear flushed on exit");
    File.WriteAllText(cfg, """{"Enabled":true,"Language":"ja","ProtectedWebhook":"?","DiscordEnabled":true}""");
    using (var malformed = OpenSettings())
        Check(malformed.Value.ReadWebhook() == null && malformed.Value.DiscordLocked && !malformed.Value.DiscordEnabled,
            "Invalid envelope");
    CheckNoPlaintext();
    Console.WriteLine($"{checks - initialChecks} Discord configuration checks passed.");
}
finally { sandbox.Delete(true); }

static int Simulate(uint iterations)
{
    int selected = 0;
    for (uint i = 0; i < iterations; i++)
        if (TargetChange.Relevant(local, other, other + i, i % 1000 == 0 ? local : none)) selected++;
    return selected;
}
Simulate(100000);
var timer = Stopwatch.StartNew();
long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
int count = Simulate(1000000);
long cost = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
timer.Stop();
Check(cost == 0 && count == 1000, "filtered without allocations");
Console.WriteLine($"1M synthetic filter calls, {count} accepted: {cost} managed B, {timer.Elapsed.TotalMilliseconds:F3} ms.");

if (args.Length > 0)
{
    using var game = new GameData(args[0]);
    var maps = game.GetExcelSheet<Map>()!;
    var territories = game.GetExcelSheet<TerritoryType>()!;
    var worlds = game.GetExcelSheet<World>()!;
    var duties = game.GetExcelSheet<ContentFinderCondition>()!;
    var inUse = territories.Where(t => t.IsInUse).ToArray();
    var paused = inUse.Where(t => CombatDuty.Contains(t, null)).Select(t => t.RowId).ToHashSet();
    foreach (uint id in new uint[] { 159, 885, 1178, 733, 376, 225, 149, 1032, 770, 782, 790, 1339, 1058, 558, 732, 920, 1069, 1076, 1241, 1252 })
        Check(paused.Contains(id), $"special combat territory {id}");
    foreach (uint id in new uint[] { 128, 129, 134, 250, 425, 144, 831, 571, 579, 792, 900, 901, 1055, 1165, 1278 })
        Check(!paused.Contains(id) && territories.HasRow(id), $"city, field, lobby or Mahjong {id}");
    foreach (uint type in new uint[] { 2, 3, 4, 5, 6, 7, 9, 20, 21, 26, 27, 28, 29, 30, 37, 38, 39, 40, 16, 19 })
    {
        var rows = duties.Where(d => d.ContentType.RowId == type).ToArray();
        Check(rows.Length != 0 && rows.All(d => CombatDuty.Contains(d.TerritoryType.ValueNullable, d) == (type is not (16 or 19))),
            $"live content type {type}");
    }
    var dungeon = duties.First(d => d.ContentType.RowId == 2);
    var gathering = duties.First(d => d.ContentType.RowId == 16);
    Check(!CombatDuty.Contains(dungeon.TerritoryType.ValueNullable, gathering) &&
        CombatDuty.Contains(gathering.TerritoryType.ValueNullable, dungeon), "live duty takes priority over static area");
    Console.WriteLine($"Duty filtering: {paused.Count} paused / {inUse.Length} territories, {inUse.Length - paused.Count} unaffected.");
    var location = new GameLocation(id => territories.GetRowOrDefault(id), id => maps.GetRowOrDefault(id),
        id => worlds.GetRowOrDefault(id), ex => throw ex);
    int tested = 0, offsets = 0;
    foreach (var t in territories)
    {
        if (t.Map.RowId == 0 || maps.GetRowOrDefault(t.Map.RowId) is not { SizeFactor: > 0 } m) continue;
        var raw = new Vector2(11.2f, -60.5f);
        var at = location.Read(new(t.RowId, m.RowId), raw, Vector2.Zero);
        var expected = MapUtil.WorldToMap(raw, m.OffsetX, m.OffsetY, m.SizeFactor);
        Check(at.MapId == m.RowId && at.Self == new Point(expected.X, expected.Y) && at.Other != null, "in-game map");
        var mapLinks = Links(ChatNotice.Build("ja", "Sample@World", at, Vector2.Zero, raw));
        Check(mapLinks.Length == 2 && mapLinks[0].DataString == $"m:{t.RowId},{m.RowId},0,0" &&
            mapLinks[1].DataString == $"m:{t.RowId},{m.RowId},11200,-60500", "encoded flags for installed map");
        Check(location.Read(new(t.RowId, uint.MaxValue), null, null).MapId == m.RowId, "invalid map fallback");
        if (m.OffsetX != 0 || m.OffsetY != 0) offsets++;
        tested++;
    }
    Check(tested > 500 && offsets > 0, "installed game map coverage");
    Check(location.Identity("Test", 74).StartsWith("Test@") && !location.Identity("Test", 74).Contains('#'), "world name");
    Console.WriteLine($"Installed data: {tested} territories, {offsets} non-zero offsets.");
}
Console.WriteLine($"{checks} event, location and lifecycle checks passed.");

public class BackgroundCallback : DispatchProxy
{
    protected override object? Invoke(MethodInfo? method, object?[]? args)
        => method?.Name == "get_IsInFrameworkUpdateThread" ? false : throw new NotSupportedException();
}
