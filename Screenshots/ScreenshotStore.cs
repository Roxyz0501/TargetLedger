using System.Globalization;
using System.Security.Cryptography;
using Dalamud.Interface.Textures.TextureWraps;

namespace TargetLedger;

// A capture belongs to its start date, even if encoding or the target ends after midnight.
// Never store, accept or resolve user-supplied paths from the history database.
internal sealed class ScreenshotStore(
    string directory,
    Func<string, CancellationToken, Task<ReadOnlyMemory<byte>>> write,
    Func<Stream, CancellationToken, Task<IDalamudTextureWrap>> decode,
    Action<string> report) : IScreenshots, IDisposable
{
    private sealed class Capture
    {
        public readonly CancellationTokenSource Cancel = new(TimeSpan.FromSeconds(15));
        public bool Aborted;
        public Task Done = Task.CompletedTask;
    }

    private readonly object gate = new();
    private readonly Dictionary<Guid, Capture> pending = [];
    private long retryAt, nextBusyNotice;
    private int failures;
    private volatile string? notice;
    private bool disposed;
    private CancellationTokenSource? preview;
    private Task reader = Task.CompletedTask;
    private IDalamudTextureWrap? image;
    private volatile bool loading;

    public string DirectoryPath { get; } = directory;
    public bool Failed => Volatile.Read(ref failures) >= 3;
    public IDalamudTextureWrap? Image => Volatile.Read(ref image);
    public bool Loading => loading;

    private string PathFor(DateTimeOffset start, Guid id) => Path.Combine(DirectoryPath,
        start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), $"{id:N}.jpg");

    public string? TakeNotice() => notice == null ? null : Interlocked.Exchange(ref notice, null);

    public void Retry()
    {
        lock (gate)
        {
            failures = 0;
            retryAt = 0;
            notice = null;
        }
    }

    // Called on the update thread. Never queue frames to capture later.
    public (Guid Id, Task<byte[]?> Digest)? TryCapture(DateTimeOffset start, long now, bool forDiscord)
    {
        lock (gate)
        {
            if (disposed || Failed || now < retryAt) return null;
            if (pending.Count >= 2)
            {
                if (now >= nextBusyNotice)
                {
                    notice = "ShotsBusy";
                    nextBusyNotice = now + 60_000;
                }
                return null;
            }
            var id = Guid.NewGuid();
            var file = PathFor(start, id);
            var job = new Capture();
            pending.Add(id, job);
            Task<ReadOnlyMemory<byte>> writing;
            try { writing = write(file + ".tmp", job.Cancel.Token); }
            catch (Exception ex) { writing = Task.FromException<ReadOnlyMemory<byte>>(ex); }
            var digest = CompleteAsync(id, job, file, writing, forDiscord);
            job.Done = digest;
            return (id, digest);
        }
    }

    private async Task<byte[]?> CompleteAsync(Guid id, Capture job, string file,
        Task<ReadOnlyMemory<byte>> writing, bool forDiscord)
    {
        try
        {
            // Even a synchronously completed encoder must not touch the disk on the game thread.
            var jpeg = await writing.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
            job.Cancel.Token.ThrowIfCancellationRequested();
            File.Move(file + ".tmp", file);
            lock (gate)
                if (!Failed) { failures = 0; retryAt = 0; }
            return forDiscord ? SHA256.HashData(jpeg.Span) : null;
        }
        catch (Exception ex)
        {
            try { File.Delete(file + ".tmp"); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            lock (gate)
            {
                if (disposed || job.Aborted || Failed) return null;
                retryAt = Environment.TickCount64 + 2000;
                if (++failures == 3) notice = "ShotsPaused";
                if (failures is 1 or 3) report(ex.GetType().Name);
            }
            return null;
        }
        finally
        {
            lock (gate) pending.Remove(id);
            job.Cancel.Dispose();
        }
    }

    // Only a new, eligible live session carries a digest. Do not send replaced files,
    // oversize files or old screenshots, even if the local history is edited externally.
    public async Task<byte[]?> ReadForDiscord(TargetSession row, CancellationToken token)
    {
        if (row.ScreenshotId is not { } id || row.ScreenshotDigest == null) return null;
        try
        {
            var digest = await row.ScreenshotDigest.WaitAsync(token).ConfigureAwait(false);
            if (digest == null) return null;
            token.ThrowIfCancellationRequested();
            await using var source = new FileStream(PathFor(row.Start, id), FileMode.Open, FileAccess.Read,
                FileShare.Read, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var length = source.Length;
            if (length is <= 0 or > 8 * 1024 * 1024) return null;
            var bytes = GC.AllocateUninitializedArray<byte>((int)length);
            await source.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
            return SHA256.HashData(bytes).AsSpan().SequenceEqual(digest) ? bytes : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public void CancelPending()
    {
        lock (gate)
            foreach (var job in pending.Values.ToArray())
            {
                job.Aborted = true;
                job.Cancel.Cancel();
            }
    }

    // A click made while the JPEG is being written waits for that exact image. At most
    // one file is decoded at a time, even when quickly switching between different rows.
    public void Open(DateTimeOffset start, Guid id)
    {
        lock (gate)
        {
            if (disposed) return;
            Close();
            var path = PathFor(start, id);
            var saving = pending.GetValueOrDefault(id)?.Done ?? Task.CompletedTask;
            var previous = reader;
            var request = preview = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            loading = true;
            reader = Task.Run(() => ReadAsync(previous, saving, request, path));
        }
    }

    private async Task ReadAsync(Task previous, Task saving, CancellationTokenSource request, string path)
    {
        IDalamudTextureWrap? result = null;
        try
        {
            await previous.ConfigureAwait(false);
            var token = request.Token;
            token.ThrowIfCancellationRequested();
            await saving.WaitAsync(token).ConfigureAwait(false);
            await using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (source.Length is <= 0 or > 16 * 1024 * 1024) return;
            result = await decode(source, token).ConfigureAwait(false);
        }
        catch (Exception) { /* The preview shows an unavailable file and allows another click. */ }
        finally
        {
            lock (gate)
            {
                if (preview == request)
                {
                    if (!request.IsCancellationRequested)
                    {
                        Volatile.Write(ref image, result);
                        result = null;
                    }
                    preview = null;
                    loading = false;
                }
            }
            request.Dispose();
            result?.Dispose();
        }
    }

    public void Close()
    {
        lock (gate)
        {
            preview?.Cancel();
            preview = null;
            loading = false;
            Interlocked.Exchange(ref image, null)?.Dispose();
        }
    }

    public void Dispose()
    {
        Task[] stopping;
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            CancelPending();
            Close();
            stopping = pending.Values.Select(job => job.Done).Append(reader).ToArray();
        }
        // Capture cancellation stops the writer independently of the next render tick.
        // A late SDK decode will dispose its own texture, never publish it to the UI.
        Task.WaitAll(stopping, TimeSpan.FromMilliseconds(500));
    }
}
