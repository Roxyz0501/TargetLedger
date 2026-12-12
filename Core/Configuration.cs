using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TargetLedger;

internal sealed class Configuration
{
    private readonly object gate = new();
    private bool enabled = true;
    private bool chatEnabled = true;
    private bool pauseInCombatDuties;
    private bool screenshotsEnabled;
    private long captureSince;
    private CancellationTokenSource? capturePermission;
    private string language = "en";
    private bool discordEnabled, discordLocked;
    private string? protectedWebhook;
    private byte[]? fingerprint;
    public bool Enabled { get => Volatile.Read(ref enabled); set { lock (gate) Volatile.Write(ref enabled, value); } }
    public bool ChatEnabled { get { lock (gate) return chatEnabled; } set { lock (gate) chatEnabled = value; } }
    public bool PauseInCombatDuties { get { lock (gate) return pauseInCombatDuties; } set { lock (gate) pauseInCombatDuties = value; } }
    public bool ScreenshotsEnabled
    {
        get => Volatile.Read(ref screenshotsEnabled);
        set
        {
            CancellationTokenSource? previous;
            lock (gate)
            {
                if (value == screenshotsEnabled) return;
                previous = capturePermission;
                capturePermission = null;
                captureSince = Environment.TickCount64;
                Volatile.Write(ref screenshotsEnabled, value);
            }
            // Never run cancellation callbacks under the configuration lock.
            previous?.Cancel();
            previous?.Dispose();
        }
    }

    // Transient consent only. Switching capture off and back on must not revive old images.
    internal CancellationToken CapturePermission(long startTick)
    {
        lock (gate)
        {
            if (!screenshotsEnabled || startTick <= captureSince) return default;
            return (capturePermission ??= new()).Token;
        }
    }

    internal bool MayUpload(CancellationToken permission)
    {
        lock (gate)
            return discordEnabled && fingerprint != null && screenshotsEnabled &&
                capturePermission != null && capturePermission.Token == permission;
    }

    internal void ReleaseCapturePermission()
    {
        lock (gate)
        {
            capturePermission?.Dispose();
            capturePermission = null;
        }
    }
    public string Language { get { lock (gate) return language; } set { lock (gate) language = value; } }
    public bool DiscordEnabled
    {
        get { lock (gate) return discordEnabled && fingerprint != null; }
        set { lock (gate) discordEnabled = value && fingerprint != null; }
    }
    public bool DiscordLocked { get { lock (gate) return discordLocked; } }
    public bool HasWebhook { get { lock (gate) return fingerprint != null; } }

    internal void RestoreDiscord(Settings saved, bool recovered)
    {
        lock (gate)
        {
            protectedWebhook = saved.ProtectedWebhook;
            discordEnabled = !recovered && saved.DiscordEnabled && protectedWebhook != null;
            fingerprint = null;
        }
    }

    // Called at startup, never by the autosaver or renderer. Keep only an in-memory
    // digest to recognize unchanged input without repeatedly decrypting the URL.
    public string? ReadWebhook()
    {
        lock (gate)
        {
            if (protectedWebhook == null) return null;
            var value = WebhookSecret.Reveal(protectedWebhook);
            fingerprint = value == null ? null : WebhookSecret.Fingerprint(value);
            discordLocked = value == null;
            if (discordLocked) discordEnabled = false;
            return value;
        }
    }

    public bool SetWebhook(string? canonicalUrl)
    {
        lock (gate)
        {
            var next = canonicalUrl == null ? null : WebhookSecret.Fingerprint(canonicalUrl);
            if (next != null && fingerprint != null && CryptographicOperations.FixedTimeEquals(next, fingerprint))
                return true;
            discordEnabled = false;
            var encrypted = canonicalUrl == null ? null : WebhookSecret.Protect(canonicalUrl);
            discordLocked = canonicalUrl != null && encrypted == null;
            fingerprint = discordLocked ? null : next;
            if (!discordLocked) protectedWebhook = encrypted;
            return !discordLocked;
        }
    }

    internal Settings Snapshot() { lock (gate) return new(enabled, language, discordEnabled, protectedWebhook, chatEnabled, screenshotsEnabled, pauseInCombatDuties); }
}

internal readonly record struct Settings(bool Enabled, string Language,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool DiscordEnabled = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ProtectedWebhook = null,
    bool ChatEnabled = true,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ScreenshotsEnabled = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool PauseInCombatDuties = false)
{
    public override string ToString() => $"Settings ({Language}, Enabled={Enabled}, DiscordEnabled={DiscordEnabled})";
}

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
        Value.ChatEnabled = initial?.ChatEnabled ?? true;
        Value.PauseInCombatDuties = initial?.PauseInCombatDuties ?? false;
        Value.ScreenshotsEnabled = !Recovered && initial?.ScreenshotsEnabled == true;
        if (initial is { } loaded) Value.RestoreDiscord(loaded, Recovered);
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
            if (code.GetString() is not ("ja" or "en" or "de" or "fr" or "ko" or "zh-Hans" or "zh-Hant")) return null;
            bool discord = root.TryGetProperty(nameof(Settings.DiscordEnabled), out var optIn) && optIn.GetBoolean();
            string? cipher = root.TryGetProperty(nameof(Settings.ProtectedWebhook), out var secret) ? secret.GetString() : null;
            if (cipher != null && (cipher.Length > 8192 || !System.Buffers.Text.Base64.IsValid(cipher))) cipher = "";
            bool chat = !root.TryGetProperty(nameof(Settings.ChatEnabled), out var chatFlag) || chatFlag.GetBoolean();
            bool screenshots = root.TryGetProperty(nameof(Settings.ScreenshotsEnabled), out var capture) && capture.GetBoolean();
            bool pause = root.TryGetProperty(nameof(Settings.PauseInCombatDuties), out var dutyFlag) && dutyFlag.GetBoolean();
            return new Settings(flag.GetBoolean(), code.GetString()!, discord, cipher, chat, screenshots, pause);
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
