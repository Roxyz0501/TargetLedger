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
    Console.WriteLine($"{checks} offline delivery checks passed.");
}
finally { root.Delete(true); }

internal sealed class FakeHttp(Func<int,CancellationToken,Task<HttpResponseMessage>>? respond = null) : HttpMessageHandler
{
    public readonly ConcurrentQueue<(long Tick, string Url, string Json)> Calls = new();
    public int Active, Peak;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        if (request.Method != HttpMethod.Post || request.Content?.Headers.ContentType?.MediaType != "application/json" ||
            request.RequestUri?.Host != "discord.com") throw new InvalidOperationException("unexpected request");
        Peak = Math.Max(Peak, Interlocked.Increment(ref Active));
        try
        {
            var bytes = await request.Content.ReadAsByteArrayAsync(token);
            Calls.Enqueue((Environment.TickCount64, request.RequestUri.AbsoluteUri, Encoding.UTF8.GetString(bytes)));
            return respond == null ? new HttpResponseMessage(HttpStatusCode.OK) : await respond(Calls.Count, token);
        }
        finally { Interlocked.Decrement(ref Active); }
    }
}
