using System.Security.Cryptography;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures.TextureWraps;
using TargetLedger;

var root = Path.Combine(AppContext.BaseDirectory, "fixture-" + Guid.NewGuid().ToString("N"));
var folder = Path.Combine(root, "screenshots");
var start = new DateTimeOffset(2026, 12, 11, 23, 59, 59, 800, TimeSpan.FromHours(9));
string ImagePath(Guid id) => Path.Combine(folder, "2026-12-11", id.ToString("N") + ".jpg");
int checks = 0, writes = 0, decodes = 0, disposed = 0;
long bytes = 0;
void Check(bool ok, string label)
{
    if (!ok) throw new InvalidOperationException(label);
    checks++;
}
static async Task WaitFor(Func<bool> ready)
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
    while (!ready()) await Task.Delay(5, timeout.Token);
}
byte[] fixture = [0xFF, 0xD8, 0xFF, 2, 3, 4, 5, 0xFF, 0xD9];
if (args.Contains("--wic")) WicFixture.Run(bytes => fixture = bytes);
var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var previewGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var errors = new List<string>();
bool blockPreview = false;
async Task<ReadOnlyMemory<byte>> Write(string path, CancellationToken token)
{
    Interlocked.Increment(ref writes);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    await File.WriteAllBytesAsync(path, fixture, token);
    Interlocked.Add(ref bytes, fixture.Length);
    await release.Task.WaitAsync(token);
    return fixture;
}
async Task<IDalamudTextureWrap> Decode(Stream file, CancellationToken token)
{
    Interlocked.Increment(ref decodes);
    using var copy = new MemoryStream();
    await file.CopyToAsync(copy, token);
    if (!copy.ToArray().SequenceEqual(fixture)) throw new InvalidDataException();
    if (blockPreview) await previewGate.Task; // simulate an uncooperative decoder
    return new Texture(() => Interlocked.Increment(ref disposed));
}

try
{
    using var store = new ScreenshotStore(folder, Write, Decode, errors.Add);
    Check(!Directory.Exists(root) && store.Image == null && !store.Loading, "no startup storage or decode");
    var first = store.TryCapture(start, 100, true)!.Value;
    var second = store.TryCapture(start, 101, false)!.Value;
    Check(first.Id != second.Id && writes == 2 && !File.Exists(ImagePath(first.Id)), "private pending files");
    Check(store.TryCapture(start, 102, true) == null && store.TakeNotice() == "ShotsBusy", "bounded work");
    for (int n = 0; n < 1000; n++) Check(store.TryCapture(start, 103 + n, true) == null, "no queued late images");
    Check(writes == 2 && store.TakeNotice() == null, "coalesce busy notices");
    var place = new Location(1, 1, "Map", null, null);
    var sessions = new List<TargetSession>();
    var book = new SessionBook(sessions.Add);
    foreach (ushort pc in new ushort[] { 2, 3 })
        Check(book.Begin(new Actor(pc, pc), "Owner", "Player", new(start, 0), place, first.Id), "share frame");
    book.Close(EndReason.Released, new(start.AddSeconds(1), 1000));
    var row = sessions.First() with { ScreenshotDigest = first.Digest };
    var attachment = store.ReadForDiscord(row, default);
    store.Open(row.Start, first.Id);
    Check(!attachment.IsCompleted && store.Loading && decodes == 0, "short session waits for the correct commit");
    release.SetResult();
    Check((await attachment)!.SequenceEqual(fixture), "exact captured bytes");
    Check((await first.Digest)!.SequenceEqual(SHA256.HashData(fixture)) && await second.Digest == null, "digest only for Discord");
    Check(await store.ReadForDiscord(row with { ScreenshotId = second.Id, ScreenshotDigest = second.Digest }, default) == null,
        "a local-only frame has no upload proof");
    Check(sessions.Count == 2 && sessions.All(r => r.ScreenshotId == first.Id && r.ScreenshotDigest == null),
        "instantaneous releases keep one local link without reattaching");
    var json = JsonSerializer.Serialize(row);
    var restored = JsonSerializer.Deserialize<TargetSession>(json)!;
    Check(!json.Contains("Digest") && await store.ReadForDiscord(restored, default) == null, "no history replay");
    await WaitFor(() => !store.Loading);
    Check(store.Image != null && decodes == 1, "active preview");
    Check(Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Length == 2 &&
        File.Exists(ImagePath(first.Id)) && File.Exists(ImagePath(second.Id)), "only two start-day JPEGs");
    static long Poll(ScreenshotStore store)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100_000; i++)
            if (store.Image == null || store.Loading || store.TakeNotice() != null) throw new Exception("uncached");
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }
    Poll(store);
    long allocated = Poll(store);
    Check(allocated == 0 && decodes == 1 && writes == 2, $"steady-state budget {allocated} B, {decodes} decodes, {writes} writes");
    Console.WriteLine($"100k preview polls, {allocated} B, no extra file access. {writes} writes, {bytes} logical fixture bytes.");
    store.Close();
    Check(store.Image == null && disposed == 1, "release image");
    blockPreview = true;
    store.Open(start, first.Id);
    await WaitFor(() => decodes == 2);
    store.Open(start, second.Id);
    previewGate.SetResult();
    await WaitFor(() => !store.Loading);
    Check(store.Image != null && disposed == 2 && decodes == 3, "discard late preview");
    store.Close();
    await File.WriteAllBytesAsync(ImagePath(first.Id), [1, 2, 3]);
    Check(await store.ReadForDiscord(row, default) == null, "replaced file cannot be sent");
    store.Open(start, first.Id);
    await WaitFor(() => !store.Loading);
    Check(store.Image == null && disposed == 3, "damaged file");
    File.Delete(ImagePath(first.Id));
    store.Open(start, first.Id);
    await WaitFor(() => !store.Loading);
    Check(store.Image == null && await store.ReadForDiscord(row, default) == null, "missing file");
    using (var restart = new ScreenshotStore(folder, Write, Decode, errors.Add))
    {
        restart.Open(start, second.Id);
        await WaitFor(() => !restart.Loading);
        Check(restart.Image != null && writes == 2, "lazy preview after restart");
    }
    Check(disposed == 4, "release on unload");
    Check(errors.Count == 0, "healthy capture");
    using var broken = new ScreenshotStore(folder, (_, _) => throw new IOException("sensitive-path"), Decode, errors.Add);
    for (int i = 0; i < 3; i++)
    {
        var failed = broken.TryCapture(start, Environment.TickCount64 + 10_000, true)!.Value;
        Check(await failed.Digest == null, "failure is not a deliverable");
        Check(broken.TryCapture(start, Environment.TickCount64, true) == null, "failure backoff");
    }
    Check(broken.Failed && broken.TakeNotice() == "ShotsPaused" && broken.TakeNotice() == null, "pause once");
    Check(broken.TryCapture(start, long.MaxValue, true) == null && errors.SequenceEqual(["IOException", "IOException"]),
        "bounded and private errors");
    broken.Retry();
    Check(!broken.Failed, "manual resume");
    release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    var aborted = store.TryCapture(start, 200, true)!.Value;
    await WaitFor(() => File.Exists(ImagePath(aborted.Id) + ".tmp"));
    store.CancelPending();
    Check(await aborted.Digest == null && !File.Exists(ImagePath(aborted.Id)) &&
        !File.Exists(ImagePath(aborted.Id) + ".tmp"), "opt-out removes partial capture");
    var last = store.TryCapture(start, 201, true)!.Value;
    store.Dispose();
    Check(await last.Digest == null && !store.Failed && !File.Exists(ImagePath(last.Id)), "clean shutdown");
    Check(store.TryCapture(start, 202, true) == null && writes == 4, "closed store rejects writes");
    Check(Directory.GetFiles(root, "*.tmp", SearchOption.AllDirectories).Length == 0, "no leaked temp files");

    // Run through the same capture, commit, local storage and HTTP boundaries as the plugin.
    var cfg = new Configuration { Language = "ja", ScreenshotsEnabled = true };
    var server = new CaptureHttp();
    using var live = new ScreenshotStore(folder, Write, Decode, errors.Add);
    using var sender = new DiscordSender(cfg, server, live.ReadForDiscord);
    Check(sender.SetUrl($"https://discord.com/api/webhooks/{new string('8', 18)}/{new string('z', 64)}"), "mock URL");
    sender.Enabled = true;
    var ledger = Path.Combine(root, "history");
    using var history = new HistoryStore(ledger, sender.OnCommitted, sender.Pause);
    var current = new SessionBook((item, tick) => Check(history.TryAdd(item, sender.RouteFor(tick)), "local commit"));
    var at = Environment.TickCount64 + 100;
    var frame = live.TryCapture(start, at, sender.RouteFor(at) != 0)!.Value;
    for (ushort actor = 1; actor <= 2; actor++)
    {
        current.Begin(new(actor, actor), "Owner", $"Visitor {actor}", new(start, at), place, frame.Id);
        sender.OnStarted(current.Active[^1], frame.Digest);
    }
    release.SetResult();
    await WaitFor(() => sender.Status == DiscordStatus.Sent);
    Check(!Directory.Exists(ledger) && server.Calls == 1, "start during observation before history write");
    Check(server.Photo!.SequenceEqual(fixture) && server.Bytes > fixture.Length, "one exact JPEG");
    Check(server.Start!.Contains(Loc.Get("ja", "NotifyStart")) && !server.Start.Contains(frame.Id.ToString("N")),
        "no private image id");
    current.Close(EndReason.Released, new(start.AddMilliseconds(12345), at + 12345));
    history.Flush();
    await WaitFor(() => server.Calls == 2 && sender.Status == DiscordStatus.Sent);
    Check(server.End!.Contains(Loc.Get("ja", "NotifyEnd")) && server.End.Contains("00:00:12.345")
        && !server.End.Contains("attachment://"), "elapsed time and no repeated upload");
    history.Request(null, "", 0);
    await WaitFor(() => !history.Loading);
    Check(history.Page!.Rows.Length == 2 && history.Page.Rows.All(x => x.ScreenshotId == frame.Id && x.ScreenshotDigest == null),
        "both committed sessions link to the same local JPEG");
    live.Open(history.Page.Rows[0].Start, frame.Id);
    await WaitFor(() => !live.Loading);
    Check(live.Image != null && server.Calls == 2 && history.Revision == 1, "preview never replays");
    Console.WriteLine($"2 targets, 1 JPEG of {fixture.Length} bytes, 1 transaction, 2 mock POSTs of {server.Bytes} total body bytes.");
    Console.WriteLine($"{checks} screenshot checks passed.");
}
finally
{
    if (Directory.Exists(root)) Directory.Delete(root, true);
}

internal sealed class Texture(Action dispose) : IDalamudTextureWrap
{
    public int Width => 640;
    public int Height => 360;
    public ImTextureID Handle => throw new NotSupportedException();
    public void Dispose() => dispose();
}

internal sealed class CaptureHttp : HttpMessageHandler
{
    public int Calls;
    public long Bytes;
    public string? Start, End;
    public byte[]? Photo;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        var content = request.Content!;
        Bytes += (await content.ReadAsByteArrayAsync(token)).Length;
        if (content is MultipartFormDataContent multipart)
        {
            var parts = multipart.ToArray();
            if (parts.Length != 2 || Calls != 0) throw new InvalidDataException();
            Start = await parts[0].ReadAsStringAsync(token);
            Photo = (await parts[1].ReadAsByteArrayAsync(token)).ToArray();
        }
        else End = await content.ReadAsStringAsync(token);
        Interlocked.Increment(ref Calls);
        return new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK);
    }
}
