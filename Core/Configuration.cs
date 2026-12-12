using System.Text.Json;

namespace TargetLedger;

internal sealed class Configuration
{
    private readonly object gate = new();
    private bool enabled = true;
    private string language = "en";
    public bool Enabled { get => Volatile.Read(ref enabled); set { lock (gate) Volatile.Write(ref enabled, value); } }
    public string Language { get { lock (gate) return language; } set { lock (gate) language = value; } }
    internal Settings Snapshot() { lock (gate) return new(enabled, language); }
}

internal readonly record struct Settings(bool Enabled, string Language);

internal sealed class ConfigurationStore : IDisposable
{
    private readonly string path;
    private readonly object gate = new();
    private readonly Action<Exception> report;
    private long next = Environment.TickCount64 + 60_000, sequence;
    private bool disposed;
    private int failures;
    private Settings? saved;
    internal readonly Configuration Value = new();
    internal bool Recovered { get; }
    internal bool Reset { get; }
    internal bool Failed => failures >= 3;
    internal int Writes { get; private set; }
    internal long Bytes { get; private set; }

    public ConfigurationStore(string path, Func<string> firstLanguage, Action<Exception> report)
    {
        this.path = path;
        this.report = report;
        saved = Read(path);
        Settings? initial = saved;
        if (initial is null)
        {
            foreach (var backup in Backups())
            {
                if ((initial = Read(backup)) != null) break;
            }
            Recovered = initial != null || File.Exists(path);
            Reset = Recovered && initial == null;
        }
        Value.Language = initial?.Language ?? firstLanguage();
        Value.Enabled = initial?.Enabled ?? true;
        if (Recovered) Flush();
    }

    private static Settings? Read(string file)
    {
        try
        {
            if (!File.Exists(file) || new FileInfo(file).Length > 16384) return null;
            using var doc = JsonDocument.Parse(File.ReadAllBytes(file));
            var root = doc.RootElement;
            if (!root.TryGetProperty("Enabled", out var flag) || !root.TryGetProperty("Language", out var code)) return null;
            return code.GetString() is "ja" or "en" or "de" or "fr" or "ko" or "zh-Hans" or "zh-Hant"
                ? new Settings(flag.GetBoolean(), code.GetString()!) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException)
        { return null; }
    }

    private string[] Backups()
    {
        try
        {
            var directory = Path.GetDirectoryName(path)!;
            if (!Directory.Exists(directory)) return [];
            var list = Directory.GetFiles(directory, Path.GetFileName(path) + ".bak.*");
            Array.Sort(list, StringComparer.Ordinal);
            Array.Reverse(list);
            if (list.Length > 0 && long.TryParse(list[0].Split('.')[^2], out var latest))
                sequence = Math.Max(sequence, latest);
            return list;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    public void Tick(long tick)
    {
        if (tick < next) return;
        next = tick + 60_000;
        Flush();
    }

    public void Retry() { lock (gate) { failures = 0; Flush(); } }

    public void Flush()
    {
        lock (gate)
        {
            if (disposed || Failed) return;
            var change = Value.Snapshot();
            if (change == saved) { failures = 0; return; }
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var bytes = JsonSerializer.SerializeToUtf8Bytes(change);
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    file.Write(bytes);
                    Bytes += bytes.Length;
                    file.Flush(true);
                }
                if (Read(temp) != change) throw new IOException("Settings verification failed.");
                if (File.Exists(path))
                {
                    Backups();
                    sequence = Math.Max(sequence + 1, DateTime.UtcNow.Ticks);
                    var kind = Read(path) == null ? "corrupt" : "bak";
                    File.Replace(temp, path, $"{path}.{kind}.{sequence:D19}.{Guid.NewGuid():N}");
                }
                else File.Move(temp, path);
                saved = change;
                failures = 0;
                Writes++;
                foreach (var stale in Backups().Where(p => Read(p) != null).Skip(3))
                {
                    try { File.Delete(stale); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { report(ex); }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                if (++failures is 1 or 3) report(ex);
            }
            finally
            {
                try { File.Delete(temp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    public void Dispose() { lock (gate) { if (!disposed) Flush(); disposed = true; } }
}
