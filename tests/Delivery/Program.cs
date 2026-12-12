using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using TargetLedger;

int checks = 0;
void Check(bool ok, string label)
{
    if (!ok) throw new InvalidOperationException(label);
    checks++;
}
void Wait(Func<bool> condition, string label) => Check(SpinWait.SpinUntil(condition, 5000), label);
var id = new string('7', 18);
var fake = new string('x', 65);
var url = $"https://discord.com/api/webhooks/{id}/{fake}";
var canonical = $"https://discord.com/api/v10/webhooks/{id}/{fake}";
var alternate = url.Replace(fake, new string('y', 65));
Check(WebhookEndpoint.Normalize(" " + url + " ") == canonical, "normalize");
Check(WebhookEndpoint.Normalize(url.Replace("discord.com", "canary.discordapp.com")) == canonical, "canonical host");
Check(WebhookEndpoint.Normalize(canonical) == canonical, "api version");
Check(WebhookEndpoint.Normalize(url + "?thread_id=" + id) == canonical + "?thread_id=" + id, "forum thread");
foreach (var bad in new[] { "", "http" + url[5..], url.Replace("discord.com", "example.org"),
    url.Replace("discord.com", "discord.com.example.org"), url.Replace("discord.com", "user@discord.com"),
    url.Replace("discord.com", "discord.com:8443"), url.Replace(id,"invalid"), url + "#xyz", url + "?next=x",
    url.Replace(fake, "short"), url + "/messages", url + "%2fextra", url + "/../" + fake, url + "?thread_id=-5",
    url.Replace("discord.com","127.0.0.1"),url.Replace("discord.com","ｄiscord.com"),url.Replace(id,new string('9',20)) })
    Check(WebhookEndpoint.Normalize(bad) == null, "reject unsafe destination");

var now = new DateTimeOffset(2026,12,12,10,20,30,TimeSpan.FromHours(9));
var spot = new Location(1, 2, "テスト", new(20, 21), new(22, 23));
TargetSession Row(int number) => new(Guid.NewGuid(), "Owner@Home", $"Visitor {number}@Away", now,
    now.AddSeconds(5), 5000, spot, spot, EndReason.Released);
long Permit(DiscordSender sender) => sender.RouteFor(Environment.TickCount64 + 100);
void Post(DiscordSender sender, int i = 0) => sender.OnCommitted(Row(i), Permit(sender));
DiscordSender Start(FakeHttp handler)
{
    var sender = new DiscordSender(new Configuration { Language = "ja" }, handler);
    Check(sender.SetUrl(url), "register synthetic endpoint");
    sender.Enabled = true;
    Check(sender.Enabled, "enable");
    return sender;
}

// Synthetic SOI/EOI-framed buffers exercise only transport. The real capture
// store verifies the exact in-memory digest before handing over any JPEG.
byte[] Frame(byte marker) => [0xff, 0xd8, 0xff, 0xe0, marker, 0xff, 0xd9];
TargetSession Shot(int number, Guid? id = null) => Row(number) with
{
    ScreenshotId = id ?? Guid.NewGuid(),
    ScreenshotDigest = Task.FromResult<byte[]?>([1])
};
void StartNotice(DiscordSender sender, TargetSession row, long? tick = null) =>
    sender.OnStarted(new(row.Owner, row.Player, row.Start, row.From, tick ?? Environment.TickCount64 + 100, row.ScreenshotId),
        row.ScreenshotDigest);
DiscordSender Pictures(Configuration options, FakeHttp server, Func<TargetSession, CancellationToken, Task<byte[]?>> read)
{
    options.ScreenshotsEnabled = true;
    var sender = new DiscordSender(options, server, read);
    Check(sender.SetUrl(url), "configure screenshot test");
    sender.Enabled = true;
    return sender;
}

var root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N")));
try
{
    var config = new Configuration { Language = "ja" };
    var server = new FakeHttp();
    using (var sender = new DiscordSender(config, server))
    {
        Check(!sender.Configured && !sender.Enabled && sender.Status == DiscordStatus.Off, "initial state");
        sender.Enabled = true;
        sender.Test();
        Post(sender);
        Check(!sender.Enabled && server.Calls.IsEmpty, "unconfigured");
        Check(!sender.SetUrl("invalid") && sender.Status == DiscordStatus.Invalid, "invalid");
        var disabledAt = Environment.TickCount64;
        Check(sender.SetUrl(url) && sender.Configured && !sender.Enabled, "registration does not send");
        Post(sender);
        Check(server.Calls.IsEmpty, "disabled");
        sender.Test();
        Wait(() => sender.Status == DiscordStatus.TestSent, "test message");
        var test = server.Calls.Single();
        Check(test.Url == canonical + "?wait=true" && test.Json.Contains("テスト") &&
            !test.Json.Contains("Owner") && !test.Json.Contains("Visitor") && !test.Json.Contains(fake), "synthetic only");
        Check(!sender.Enabled, "test preserves opt-out");
        sender.Enabled = true;
        Check(sender.RouteFor(disabledAt) == 0 && sender.RouteFor(0) == 0, "pre-opt-in start blocked");
        Check(!sender.SetUrl("bad") && sender.Enabled, "invalid does not switch destination");
        var stale = Permit(sender);
        Check(stale != 0, "route");
        sender.Enabled = false;
        sender.Enabled = true;
        sender.OnCommitted(Row(1), stale);
        Check(sender.SetUrl(alternate) && !sender.Enabled, "change resets opt-in");
        sender.Enabled = true;
        sender.OnCommitted(Row(1), stale);
        Check(sender.SetUrl(url), "restore test endpoint");
        sender.Enabled = true;
        Thread.Sleep(130);
        Check(server.Calls.Count == 1, "old route never delivered");
        var dir = Path.Combine(root.FullName, "normal");
        using var history = new HistoryStore(dir, sender.OnCommitted, sender.Pause);
        var book = new SessionBook((row, tick) => Check(history.TryAdd(row, sender.RouteFor(tick)), "enqueue"));
        for (ushort i = 1; i <= 12; i++)
            book.Begin(new Actor(i, i), "Owner@Home", $"Visitor {i}@Away", new(now, Environment.TickCount64 + 50), spot);
        Check(server.Calls.Count == 1 && !Directory.Exists(dir), "active only");
        book.Close(EndReason.Zone, new(now.AddSeconds(5), Environment.TickCount64 + 5050), _ => spot);
        history.Flush();
        Wait(() => server.Calls.Count >= 4 && sender.Status == DiscordStatus.Sent, "batched delivery");
        Check(history.Revision == 1 && !history.Failed, "one local transaction");
        var batches = server.Calls.Skip(1).ToArray();
        int[] counts = batches.Select(c => JsonDocument.Parse(c.Json).RootElement.GetProperty("embeds").GetArrayLength()).ToArray();
        Check(counts.SequenceEqual(new[]{5,5,2}) && server.Peak == 1, "one worker batches up to five");
        Check(batches.All(c => !c.Json.Contains(fake) && c.Json.Contains("エリア移動") && c.Json.Contains("Visitor")), "private fields");
        Console.WriteLine($"12 observations, {batches.Length} mock POSTs, {batches.Sum(c => Encoding.UTF8.GetByteCount(c.Json))} body bytes. Sample {Encoding.UTF8.GetByteCount(test.Json)} bytes.");
        for (int i = 0; i < 10000; i++) history.Request(null, "", 0);
        Wait(() => !history.Loading, "browse");
        Check(history.Page?.Rows.Length == 12 && server.Calls.Count == 4, "no delivery on browse");
        history.TryAdd(Row(13), Permit(sender));
        sender.Clear();
        history.Flush();
        Check(sender.Status == DiscordStatus.Off && !config.HasWebhook && !config.DiscordEnabled, "clear");
        Check(server.Calls.Count == 4, "consent checked again on commit");
    }

    var limited = new FakeHttp((n, _) => Task.FromResult(n switch
    {
        1 => new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Headers = { { "Retry-After", "1" } } },
        2 => new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("{\"retry_after\":0.25}") },
        _ => new HttpResponseMessage(HttpStatusCode.OK)
    }));
    using (var sender = Start(limited))
    {
        Post(sender);
        Wait(() => sender.Status == DiscordStatus.RateLimited, "visible rate limit");
        Wait(() => sender.Status == DiscordStatus.Sent, "rate limit recovers");
        var calls = limited.Calls.ToArray();
        Check(calls.Length == 3 && calls[1].Tick - calls[0].Tick >= 980 && calls[2].Tick - calls[1].Tick >= 230, "respect retry-after");
        Check(calls.Select(c => c.Json).Distinct().Count() == 1, "same rejected batch");
    }
    var exhausted = new FakeHttp((_,_) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        { Content = new StringContent("{\"retry_after\":0.25}") }));
    using (var sender = Start(exhausted))
    {
        Post(sender);
        Wait(() => sender.Status == DiscordStatus.Paused, "rate limit bounded");
        Check(exhausted.Calls.Count == 3, "three attempts maximum");
    }
    var failed = new FakeHttp((n, _) => n switch
    {
        1 => throw new HttpRequestException("simulated disconnect"),
        2 => throw new TaskCanceledException(),
        3 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway)),
        _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK))
    });
    using (var sender = Start(failed))
    {
        for (int i = 1; i <= 3; i++)
        {
            Post(sender, i);
            Wait(() => failed.Calls.Count >= i && sender.Status is DiscordStatus.Failed or DiscordStatus.Paused, "failed post");
            Check(failed.Calls.Count == i, "no ambiguous retries");
        }
        Check(sender.Status == DiscordStatus.Paused && sender.TakePauseNotice() && !sender.TakePauseNotice(), "one notice");
        Post(sender, 4);
        sender.Resume();
        Post(sender, 5);
        Wait(() => sender.Status == DiscordStatus.Sent, "resume");
        Check(failed.Calls.Count == 4 && !failed.Calls.Last().Json.Contains("Visitor 4"), "no backlog");
    }
    foreach (var status in new[] { HttpStatusCode.Redirect, HttpStatusCode.Unauthorized, HttpStatusCode.NotFound })
    {
        var denied = new FakeHttp((_,_) => Task.FromResult(new HttpResponseMessage(status)));
        using var sender = Start(denied);
        Post(sender);
        Wait(() => sender.Status == DiscordStatus.Paused, "pause on permanent response");
        Check(denied.Calls.Count == 1, "no replay or redirect");
    }

    var blocker = new FakeHttp(async (_,token) => { await Task.Delay(Timeout.Infinite, token); return new(HttpStatusCode.OK); });
    using (var sender = Start(blocker))
    {
        Post(sender);
        Wait(() => blocker.Calls.Count == 1, "in flight");
        Parallel.For(0, 160, i => Post(sender, i));
        Check(sender.Status == DiscordStatus.Full && sender.TakeOverflowNotice() && !sender.TakeOverflowNotice(), "overflow bounded");
        sender.SetUrl(alternate);
        Wait(() => blocker.Active == 0, "cancel on replacement");
        Check(!sender.Enabled && blocker.Calls.Count == 1, "no forwarded backlog");
    }
    var shutdown = new FakeHttp(async (_,token) => { await Task.Delay(Timeout.Infinite, token); return new(HttpStatusCode.OK); });
    var shuttingDown = Start(shutdown);
    Post(shuttingDown);
    Wait(() => shutdown.Calls.Count == 1, "shutdown in flight");
    var clock = Stopwatch.StartNew();
    shuttingDown.Dispose();
    Check(shutdown.Active == 0 && clock.ElapsedMilliseconds < 3500, "shutdown cancels late IO");
    Console.WriteLine($"Timed shutdown {clock.ElapsedMilliseconds} ms, {shutdown.Active} active HTTP operations.");

    var dir2 = Path.Combine(root.FullName, "broken");
    int delivered = 0, faults = 0;
    using (var history = new HistoryStore(dir2, (_,_) => { delivered++; throw new InvalidOperationException(); }, () => faults++))
    {
        var blocked = Directory.CreateDirectory(Path.Combine(dir2,"2026-12-12.sqlite"));
        history.TryAdd(Row(1), 1);
        history.Flush();
        Check(history.Failed && delivered == 0, "never notify failed writes");
        blocked.Delete();
        history.Retry();
        history.Flush();
        Check(!history.Failed && delivered == 1 && faults == 1, "after recovery");
        history.TryAdd(Row(2));
        history.Flush();
        history.Request(null, "", 0);
        Wait(() => !history.Loading, "read after callback failure");
        Check(history.Revision == 2 && history.Page?.Rows.Length == 2 && delivered == 1, "delivery cannot break local storage");
    }
    int prior = checks;
    var mixed = new FakeHttp();
    var shared = Guid.NewGuid();
    var unique = Guid.NewGuid();
    var visits = new ConcurrentQueue<Guid>();
    using (var sender = Pictures(new(), mixed, (row, _) =>
    {
        visits.Enqueue(row.ScreenshotId!.Value);
        return Task.FromResult<byte[]?>(row.ScreenshotId == shared ? Frame(1) : row.ScreenshotId == unique ? Frame(2) : null);
    }))
    {
        sender.Test();
        Wait(() => sender.Status == DiscordStatus.TestSent, "test with capture enabled");
        Check(mixed.Calls.Single().Files.Length == 0 && visits.IsEmpty, "test must not read or attach screenshots");
        using var history = new HistoryStore(Path.Combine(root.FullName, "photos"), sender.OnCommitted, sender.Pause);
        TargetSession[] rows = [Shot(1, shared), Shot(2), Shot(3, shared), Shot(4, unique), Row(5) with { ScreenshotId = shared }];
        foreach (var row in rows) StartNotice(sender, row);
        Wait(() => mixed.Calls.Count == 2 && sender.Status == DiscordStatus.Sent, "multipart before completion");
        Check(history.Revision == 0, "starting does not write history");
        var request = mixed.Calls.Last();
        Check(request.Json.Contains(Loc.Get("en", "NotifyStart")) && !request.Json.Contains("00:00:05.000") &&
            !request.Json.Contains(Loc.Get("en", "NotifyEnd")), "no fabricated end or duration at start");
        Check(visits.SequenceEqual(new[] { shared, rows[1].ScreenshotId!.Value, unique }), "single read per distinct current capture");
        Check(request.Files.Length == 2 && request.Files[0].SequenceEqual(Frame(1)) &&
            request.Files[1].SequenceEqual(Frame(2)), "deduplicated files");
        using var document = JsonDocument.Parse(request.Json);
        var attachments = document.RootElement.GetProperty("attachments");
        var embeds = document.RootElement.GetProperty("embeds");
        Check(attachments.GetArrayLength() == 2 && embeds.GetArrayLength() == 5, "mixed message");
        for (int i = 0; i < 2; i++)
            Check(attachments[i].GetProperty("id").GetInt32() == i &&
                attachments[i].GetProperty("filename").GetString() == $"start-{i + 1}.jpg", "attachment metadata");
        string? Image(int i) => embeds[i].TryGetProperty("image", out var img) ? img.GetProperty("url").GetString() : null;
        Check(Image(0) == "attachment://start-1.jpg" && Image(2) == Image(0) && Image(3) == "attachment://start-2.jpg" &&
            Image(1) == null && Image(4) == null, "mapping cannot attach to missing or old rows");
        Check(!request.Json.Contains(fake) && !request.Json.Contains(root.FullName) &&
            rows.All(row => !request.Json.Contains(row.Id.ToString()) && !request.Json.Contains(row.ScreenshotId!.Value.ToString()) &&
                !request.Json.Contains(row.ScreenshotId!.Value.ToString("N"))), "no credentials or local identifiers");
        Check(document.RootElement.GetProperty("allowed_mentions").GetProperty("parse").GetArrayLength() == 0, "no mentions");
        foreach (var row in rows) Check(history.TryAdd(row, Permit(sender)), "queue live sessions");
        history.Flush();
        Wait(() => mixed.Calls.Count == 3 && sender.Status == DiscordStatus.Sent, "end notice after commit");
        var ended = mixed.Calls.Last();
        Check(ended.Files.Length == 0 && !ended.Json.Contains("attachment") && ended.Json.Contains("00:00:05.000") &&
            ended.Json.Contains(Loc.Get("en", "NotifyEnd")) && ended.Json.Contains(Loc.Get("en", "Released")), "completed notice is text only");
        history.Request(null, "", 0);
        Wait(() => !history.Loading, "read linked history");
        Check(history.Page!.Rows.All(row => row.ScreenshotDigest == null) && visits.Count == 3 && mixed.Calls.Count == 3,
            "live permission never restored or re-sent");
        Console.WriteLine($"5 sessions, 2 synthetic images, {visits.Count} unique reads, mock start {request.Bytes} B and end {ended.Bytes} B.");
    }

    var chronological = new FakeHttp();
    using (var sender = Start(chronological))
    {
        using var history = new HistoryStore(Path.Combine(root.FullName, "instant"), sender.OnCommitted, sender.Pause);
        var book = new SessionBook((row, tick) => history.TryAdd(row, sender.RouteFor(tick)));
        var exact = new Stamp(now, Environment.TickCount64 + 20);
        var target = new Actor(1, 2);
        for (int i = 0; i < 2; ++i)
        {
            book.Begin(target, "Me@Home", $"Agent {i}@Away", exact, spot);
            sender.OnStarted(book.Active.Single(), null);
            book.Finish(target, exact, EndReason.Released, spot);
            history.Flush();
        }
        Wait(() => chronological.Calls.Count == 4 && sender.Status == DiscordStatus.Sent, "FIFO same-tick edges");
        int n = 0;
        foreach (var call in chronological.Calls)
        {
            bool beginning = n % 2 == 0;
            Check(call.Json.Contains(Loc.Get("ja", beginning ? "NotifyStart" : "NotifyEnd")) &&
                call.Json.Contains($"Agent {n / 2}") && call.Json.Contains("00:00:00.000") != beginning,
                "start precedes zero-duration end");
            n++;
        }
    }

    var opt = new Configuration();
    var gated = new FakeHttp();
    int reads = 0;
    Task<byte[]?> Fresh(TargetSession _, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Interlocked.Increment(ref reads);
        return Task.FromResult<byte[]?>(Frame(8));
    }
    using (var sender = Pictures(opt, gated, Fresh))
    {
        StartNotice(sender, Shot(0), 0);
        StartNotice(sender, Shot(1));
        opt.ScreenshotsEnabled = false;
        StartNotice(sender, Shot(2));
        opt.ScreenshotsEnabled = true;
        Wait(() => gated.Calls.Count == 1 && sender.Status == DiscordStatus.Sent, "opt-out before delivery");
        Check(reads == 0 && gated.Calls.Single().Files.Length == 0 && !gated.Calls.Single().Json.Contains("Visitor 0"),
            "stale capture cannot be revived");
        StartNotice(sender, Shot(3));
        opt.ScreenshotsEnabled = false;
        opt.ScreenshotsEnabled = true;
        Wait(() => gated.Calls.Count == 2 && sender.Status == DiscordStatus.Sent, "queued image consent revoked");
        Check(reads == 0 && gated.Calls.Last().Files.Length == 0, "queued old image skipped");
        StartNotice(sender, Shot(4));
        sender.Enabled = false;
        sender.Enabled = true;
        StartNotice(sender, Shot(5));
        sender.SetUrl(alternate);
        sender.Enabled = true;
        StartNotice(sender, Shot(6));
        Wait(() => gated.Calls.Count == 3 && sender.Status == DiscordStatus.Sent, "replacement sends only fresh image");
        Check(reads == 1 && gated.Calls.Last().Files.Length == 1 && gated.Calls.Last().Json.Contains("Visitor 6") &&
            !gated.Calls.Last().Json.Contains("Visitor 5"), "replacement cannot forward old captures");
    }

    var midRead = new FakeHttp();
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    using (var sender = Pictures(opt, midRead, async (_, token) =>
    {
        entered.SetResult();
        await Task.Delay(Timeout.Infinite, token);
        return Frame(3);
    }))
    {
        StartNotice(sender, Shot(1));
        Wait(() => entered.Task.IsCompleted, "image read entered");
        opt.ScreenshotsEnabled = false;
        opt.ScreenshotsEnabled = true;
        Wait(() => sender.Status == DiscordStatus.Sent, "cancel read, retain text");
        Check(midRead.Calls.Single().Files.Length == 0, "no revoked image");
    }
    var missing = new FakeHttp();
    int attempt = 0;
    using (var sender = Pictures(opt, missing, (_, _) => ++attempt switch
    {
        1 => throw new IOException("simulated read failure"),
        2 => Task.FromResult<byte[]?>(null),
        3 => Task.FromResult<byte[]?>([1, 2, 3]),
        4 => Task.FromResult<byte[]?>(new byte[8 * 1024 * 1024 + 1]),
        _ => throw new OperationCanceledException()
    }))
    {
        for (int i = 0; i < 5; i++) StartNotice(sender, Shot(i));
        Wait(() => sender.Status == DiscordStatus.Sent, "fallback for invalid and oversized captures");
        Check(attempt == 5 && missing.Calls.Single().Files.Length == 0 && !missing.Calls.Single().Json.Contains("attachment"),
            "generic text fallback");
    }
    foreach (var rejection in new[] { HttpStatusCode.RequestEntityTooLarge, HttpStatusCode.TooManyRequests, HttpStatusCode.BadGateway })
    {
        int baseline = reads;
        var response = new FakeHttp((n, _) => Task.FromResult(n == 1 ?
            new HttpResponseMessage(rejection) { Content = new StringContent("""{"retry_after":0.25}""") } : new HttpResponseMessage(HttpStatusCode.OK)));
        using var sender = Pictures(opt, response, Fresh);
        StartNotice(sender, Shot(1));
        Wait(() => sender.Status is DiscordStatus.Sent or DiscordStatus.Failed, "response after upload");
        var calls = response.Calls.ToArray();
        Check(reads == baseline + 1 && calls[0].Files.Length == 1, "read once per batch");
        if (rejection == HttpStatusCode.BadGateway) Check(calls.Length == 1, "ambiguous upload not replayed");
        else if (rejection == HttpStatusCode.RequestEntityTooLarge)
            Check(calls.Length == 2 && calls[1].Files.Length == 0 && !calls[1].Json.Contains("attachment"), "413 retry text only");
        else Check(calls.Length == 2 && calls[1].Json == calls[0].Json &&
            calls[1].Files.Single().SequenceEqual(calls[0].Files.Single()), "429 retry same image");
    }
    var delayed = new FakeHttp((n, _) => Task.FromResult(n == 1 ?
        new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("""{"retry_after":0.5}""") } :
        new HttpResponseMessage(HttpStatusCode.OK)));
    using (var sender = Pictures(opt, delayed, Fresh))
    {
        StartNotice(sender, Shot(1));
        Wait(() => sender.Status == DiscordStatus.RateLimited, "image rate limit wait");
        opt.ScreenshotsEnabled = false;
        opt.ScreenshotsEnabled = true;
        Wait(() => sender.Status == DiscordStatus.Sent, "retry after capture opt-out");
        Check(delayed.Calls.Count == 2 && delayed.Calls.First().Files.Length == 1 && delayed.Calls.Last().Files.Length == 0,
            "429 retry respects revoked consent");
    }
    var posting = new FakeHttp(async (_, token) => { await Task.Delay(Timeout.Infinite, token); return new(HttpStatusCode.OK); });
    using (var sender = Pictures(opt, posting, Fresh))
    {
        StartNotice(sender, Shot(1));
        Wait(() => posting.Calls.Count == 1, "upload started");
        opt.ScreenshotsEnabled = false;
        Wait(() => posting.Active == 0 && sender.Status == DiscordStatus.Failed, "in-flight upload cancelled");
        Check(posting.Calls.Count == 1, "no ambiguous retry after opt-out");
    }
    Console.WriteLine($"{checks - prior} screenshot delivery checks passed.");
    int beforeDuty = checks;
    var dutyOptions = new Configuration { PauseInCombatDuties = true };
    var duty = new FakeHttp();
    using (var sender = Pictures(dutyOptions, duty, Fresh))
    {
        var initial = dutyOptions.Snapshot();
        int initialReads = reads;
        var stale = Permit(sender);
        StartNotice(sender, Shot(1));
        sender.OnCommitted(Row(2), stale);
        sender.SetDutyPaused(true);
        sender.SetDutyPaused(true);
        Check(sender.Enabled && Permit(sender) == 0 && dutyOptions.Snapshot() == initial, "Duty entry changes no settings");
        StartNotice(sender, Shot(3));
        sender.OnCommitted(Row(4), stale);
        Post(sender, 5);
        Thread.Sleep(160);
        Check(duty.Calls.IsEmpty && reads == initialReads, "No pending or new automatic delivery during duty");
        sender.Test();
        Wait(() => sender.Status == DiscordStatus.TestSent, "Manual connection test still works");
        Check(duty.Calls.Single().Files.Length == 0 && !duty.Calls.Single().Json.Contains("Visitor"), "Manual test uses no player data");
        long during = Environment.TickCount64;
        sender.SetDutyPaused(false);
        sender.SetDutyPaused(false);
        Check(Permit(sender) != 0 && Permit(sender) != stale && sender.RouteFor(during) == 0, "Only new post-duty starts eligible");
        sender.OnCommitted(Row(6), stale);
        StartNotice(sender, Shot(7), during);
        StartNotice(sender, Shot(8));
        Post(sender, 8);
        Wait(() => sender.Status == DiscordStatus.Sent && duty.Calls.Count == 3, "Fresh pair after duty");
        var fresh = duty.Calls.Skip(1).ToArray();
        Check(fresh.All(call => call.Json.Contains("Visitor 8") &&
                JsonDocument.Parse(call.Json).RootElement.GetProperty("embeds").GetArrayLength() == 1) &&
            fresh[0].Files.Length == 1 && fresh[1].Files.Length == 0 && reads == initialReads + 1,
            "No replay of pre-duty or in-duty rows");
        Check(sender.Enabled && dutyOptions.Snapshot() == initial, "Duty exit changes no settings");
        sender.Pause();
        var failure = dutyOptions.Snapshot();
        sender.SetDutyPaused(true);
        sender.SetDutyPaused(false);
        Check(sender.Status == DiscordStatus.Paused && Permit(sender) == 0 && sender.TakePauseNotice() &&
            !sender.TakePauseNotice() && failure == dutyOptions.Snapshot(), "Independent failure pause preserved");
        sender.SetDutyPaused(true);
        sender.Resume();
        Check(sender.Enabled && Permit(sender) == 0, "Manual failure recovery cannot override duty pause");
        sender.Enabled = false;
        sender.SetDutyPaused(false);
        Check(!sender.Enabled && !dutyOptions.DiscordEnabled && Permit(sender) == 0, "Explicit opt-out preserved at duty exit");
    }
    var dutyRead = new FakeHttp();
    var reading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    using (var sender = Pictures(new(), dutyRead, async (_, token) =>
    {
        reading.TrySetResult();
        try { await Task.Delay(Timeout.Infinite, token); }
        finally { cancelled.TrySetResult(); }
        return Frame(4);
    }))
    {
        StartNotice(sender, Shot(1));
        Wait(() => reading.Task.IsCompleted, "Duty test image read started");
        sender.SetDutyPaused(true);
        Wait(() => cancelled.Task.IsCompleted, "Duty entry cancels image read");
        sender.SetDutyPaused(false);
        Post(sender, 2);
        Wait(() => sender.Status == DiscordStatus.Sent, "Fresh delivery after cancelled read");
        Check(dutyRead.Calls.Single().Json.Contains("Visitor 2"), "No fallback after cancelled read");
    }
    var dutyUpload = new FakeHttp(async (_, token) => { await Task.Delay(Timeout.Infinite, token); return new(HttpStatusCode.OK); });
    using (var sender = Pictures(new(), dutyUpload, Fresh))
    {
        StartNotice(sender, Shot(3));
        Wait(() => dutyUpload.Calls.Count == 1 && dutyUpload.Active == 1, "Duty test upload started");
        Post(sender, 3);
        sender.SetDutyPaused(true);
        Wait(() => dutyUpload.Active == 0, "Duty entry cancels active HTTP request");
        sender.SetDutyPaused(false);
        Thread.Sleep(160);
        Check(dutyUpload.Calls.Count == 1 && sender.Status == DiscordStatus.Ready && !sender.TakePauseNotice(),
            "Cancelled upload never replayed, queued end discarded");
    }
    var dutyLimit = new FakeHttp((n, _) => Task.FromResult(n == 1 ?
        new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("""{"retry_after":0.5}""") } :
        new HttpResponseMessage(HttpStatusCode.OK)));
    using (var sender = Start(dutyLimit))
    {
        Post(sender, 1);
        Wait(() => sender.Status == DiscordStatus.RateLimited, "Duty test rate-limit wait");
        sender.SetDutyPaused(true);
        sender.SetDutyPaused(false);
        Post(sender, 2);
        Wait(() => sender.Status == DiscordStatus.Sent, "Fresh delivery after interrupted backoff");
        var calls = dutyLimit.Calls.ToArray();
        Check(calls.Length == 2 && calls[1].Json.Contains("Visitor 2") && calls[1].Tick - calls[0].Tick >= 475,
            "Discard rate-limited row but retain server deadline");
    }
    Console.WriteLine($"{checks - beforeDuty} duty delivery checks passed.");
    Console.WriteLine($"{checks} offline delivery checks passed.");
}
finally { root.Delete(true); }

internal sealed class FakeHttp(Func<int,CancellationToken,Task<HttpResponseMessage>>? respond = null) : HttpMessageHandler
{
    public readonly ConcurrentQueue<(long Tick, string Url, string Json, byte[][] Files, long Bytes)> Calls = new();
    public int Active, Peak;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        if (request.Method != HttpMethod.Post || request.Content == null ||
            request.RequestUri?.Host != "discord.com") throw new InvalidOperationException("unexpected request");
        Peak = Math.Max(Peak, Interlocked.Increment(ref Active));
        try
        {
            var json = request.Content;
            var files = new List<byte[]>();
            if (request.Content is MultipartFormDataContent parts)
            {
                json = parts.First();
                if (parts.Headers.ContentType?.MediaType != "multipart/form-data" ||
                    json.Headers.ContentDisposition?.Name?.Trim('"') != "payload_json") throw new InvalidDataException();
                foreach (var file in parts.Skip(1))
                {
                    var disposition = file.Headers.ContentDisposition;
                    if (disposition?.Name?.Trim('"') != $"files[{files.Count}]" ||
                        disposition.FileName?.Trim('"') != $"start-{files.Count + 1}.jpg" ||
                        file.Headers.ContentType?.MediaType != "image/jpeg") throw new InvalidDataException();
                    files.Add(await file.ReadAsByteArrayAsync(token));
                }
                if (files.Count == 0) throw new InvalidDataException();
            }
            if (json.Headers.ContentType?.MediaType != "application/json") throw new InvalidDataException();
            var bytes = await json.ReadAsByteArrayAsync(token);
            Calls.Enqueue((Environment.TickCount64, request.RequestUri.AbsoluteUri, Encoding.UTF8.GetString(bytes),
                files.ToArray(), request.Content.Headers.ContentLength ?? 0));
            return respond == null ? new HttpResponseMessage(HttpStatusCode.OK) : await respond(Calls.Count, token);
        }
        finally { Interlocked.Decrement(ref Active); }
    }
}
