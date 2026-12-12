namespace TargetLedger;

// Only the current message owns image data. Never use local filenames or IDs on the wire.
internal sealed class DiscordFiles(int rows) : IDisposable
{
    private const int MaxFile = 8 * 1024 * 1024;
    private const int MaxBatch = 3 * MaxFile; // Leave room below Discord's 25 MiB message limit.
    private readonly List<byte[]> files = [];
    private readonly int?[] indices = new int?[rows];
    public int Count => files.Count;
    public byte[] this[int index] => files[index];
    public static string Name(int index) => $"start-{index + 1}.jpg";
    public string? ForRow(int row) => indices[row] is int index ? Name(index) : null;

    public async Task Load(TargetSession[] batch, Func<TargetSession, CancellationToken, Task<byte[]?>> read,
        CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        var seen = new Dictionary<(DateOnly, Guid), int?>();
        int remaining = MaxBatch;
        for (int i = 0; i < batch.Length; i++)
        {
            var row = batch[i];
            if (row.ScreenshotId is not { } id) continue;
            var key = (DateOnly.FromDateTime(row.Start.DateTime), id);
            if (seen.TryGetValue(key, out var index)) { indices[i] = index; continue; }
            if (deadline.IsCancellationRequested || remaining == 0) continue;
            seen[key] = null;
            byte[]? bytes;
            try { bytes = await read(row, deadline.Token).ConfigureAwait(false); }
            catch (Exception) { continue; } // A missing image must not prevent text delivery.
            if (bytes == null) continue;
            if (deadline.IsCancellationRequested || bytes.Length is < 5 or > MaxFile || bytes.Length > remaining ||
                bytes[0] != 0xff || bytes[1] != 0xd8 || bytes[2] != 0xff || bytes[^2] != 0xff || bytes[^1] != 0xd9)
            {
                Array.Clear(bytes);
                continue;
            }
            indices[i] = seen[key] = files.Count;
            files.Add(bytes);
            remaining -= bytes.Length;
        }
    }

    public void Dispose()
    {
        foreach (var bytes in files) Array.Clear(bytes);
        files.Clear();
    }
}
