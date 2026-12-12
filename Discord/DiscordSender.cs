namespace TargetLedger;

// One short-lived worker per burst. No timer, reader or socket is started by simply
// configuring the webhook, browsing history, or running with delivery switched off.
internal sealed class DiscordSender : IDiscordControl, IDisposable
{
    private readonly object gate = new();
    private readonly Configuration config;
    private readonly DiscordTransport transport;
    private readonly Queue<TargetSession?> queue = new();
    private const int Capacity = 128, Batch = 5;
    private Task? worker;
    private CancellationTokenSource? active;
    private Uri? endpoint;
    private long route = 1, since, nextRequest;
    private int failures;
    private bool enabled, stopping, paused, testQueued;
    private volatile bool pauseNotice;
    private volatile bool overflowNotice;
    private bool overflowReported;
    private volatile DiscordStatus status;

    public DiscordSender(Configuration config, HttpMessageHandler? handler = null)
    {
        this.config = config;
        transport = new(handler);
        var saved = config.ReadWebhook();
        var url = WebhookEndpoint.Normalize(saved);
        if (url != null) endpoint = WebhookEndpoint.Confirmed(url);
        else config.DiscordEnabled = false;
        enabled = config.DiscordEnabled;
        since = Environment.TickCount64;
        status = config.DiscordLocked || (saved != null && url == null) ? DiscordStatus.Locked : IdleStatus;
    }

    public DiscordStatus Status => status;
    public bool Configured { get { lock (gate) return endpoint != null; } }
    private DiscordStatus IdleStatus => enabled ? DiscordStatus.Ready : DiscordStatus.Off;

    public bool Enabled
    {
        get { lock (gate) return enabled; }
        set
        {
            lock (gate)
            {
                if (stopping || value == enabled || endpoint == null) return;
                enabled = config.DiscordEnabled = value;
                Reset();
            }
        }
    }

    public bool SetUrl(string url)
    {
        var canonical = WebhookEndpoint.Normalize(url);
        lock (gate)
        {
            if (stopping) return false;
            if (canonical == null)
            {
                if (!paused && !config.DiscordLocked) status = DiscordStatus.Invalid;
                return false;
            }
            var next = WebhookEndpoint.Confirmed(canonical);
            if (endpoint == next)
            {
                if (status == DiscordStatus.Invalid) status = IdleStatus;
                return true;
            }
            enabled = false;
            Reset();
            endpoint = null;
            nextRequest = 0;
            if (!config.SetWebhook(canonical))
            {
                status = DiscordStatus.Locked;
                return false;
            }
            endpoint = next;
            return true;
        }
    }

    public void Clear()
    {
        lock (gate)
        {
            if (stopping) return;
            enabled = false;
            Reset();
            endpoint = null;
            nextRequest = 0;
            config.SetWebhook(null);
        }
    }

    private void Reset()
    {
        route++;
        since = Environment.TickCount64;
        failures = 0;
        paused = pauseNotice = testQueued = false;
        overflowReported = overflowNotice = false;
        queue.Clear();
        active?.Cancel();
        status = IdleStatus;
    }

    public void Resume()
    {
        lock (gate)
        {
            if (!paused || stopping) return;
            Reset();
            config.DiscordEnabled = enabled;
        }
    }

    public bool TakePauseNotice()
    {
        if (!pauseNotice) return false;
        lock (gate)
        {
            if (!pauseNotice) return false;
            pauseNotice = false;
            return true;
        }
    }

    public bool TakeOverflowNotice()
    {
        if (!overflowNotice) return false;
        overflowNotice = false;
        return true;
    }

    // The route is transient. Consent must cover the start, end and database commit.
    // Never forward old observations or redirect already queued data to a new URL.
    public long RouteFor(long startTick)
    {
        lock (gate) return enabled && !paused && !stopping && startTick > since ? route : 0;
    }

    public void OnCommitted(TargetSession row, long permission)
    {
        lock (gate)
        {
            if (stopping || !enabled || paused || permission != route) return;
            if (queue.Count >= Capacity)
            {
                status = DiscordStatus.Full;
                if (!overflowReported) overflowReported = overflowNotice = true;
                return;
            }
            queue.Enqueue(row);
            worker ??= Task.Run(Run);
        }
    }

    public void Test()
    {
        lock (gate)
        {
            if (stopping || paused || endpoint == null || testQueued || active != null || queue.Count != 0) return;
            testQueued = true;
            status = DiscordStatus.Sending;
            queue.Enqueue(null);
            worker ??= Task.Run(Run);
        }
    }

    public void Pause()
    {
        lock (gate)
        {
            Reset();
            paused = pauseNotice = true;
            config.DiscordEnabled = false;
            status = DiscordStatus.Paused;
        }
    }

    private async Task Run()
    {
        while (true)
        {
            long current;
            Uri url;
            bool test;
            using var cancel = new CancellationTokenSource();
            lock (gate)
            {
                if (queue.Count == 0 || endpoint == null || paused)
                {
                    overflowReported = false;
                    worker = null;
                    return;
                }
                current = route;
                url = endpoint;
                test = queue.Peek() == null;
                active = cancel;
                status = DiscordStatus.Sending;
            }

            Delivery result = default;
            try
            {
                // Let entries from the same local commit arrive together.
                if (!test) await Task.Delay(100, cancel.Token).ConfigureAwait(false);
                TargetSession[] rows;
                lock (gate)
                {
                    cancel.Token.ThrowIfCancellationRequested();
                    if (test) queue.Dequeue();
                    rows = test ? [] : new TargetSession[Math.Min(Batch, queue.Count)];
                    for (int i = 0; i < rows.Length; i++) rows[i] = queue.Dequeue()!;
                }
                var language = config.Language;
                var body = test ? DiscordPayload.Test(language) : DiscordPayload.Build(rows, language);
                result = await Deliver(url, body, cancel.Token).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // A timeout or disconnect can follow a successful write. Do not replay
                // ambiguous requests or expose a URL in the exception message.
            }
            lock (gate)
            {
                active = null;
                if (current != route) continue;
                if (test) testQueued = false;
                if (result.Success)
                {
                    failures = 0;
                    status = test ? DiscordStatus.TestSent : DiscordStatus.Sent;
                }
                else if (result.Pause || ++failures >= 3)
                {
                    Pause();
                }
                else status = DiscordStatus.Failed;
            }
        }
    }

    private async Task<Delivery> Deliver(Uri url, byte[] body, CancellationToken token)
    {
        // A rejected HTTP 429 is the only response safe to replay automatically.
        for (int attempt = 1; ; attempt++)
        {
            long delay;
            lock (gate)
            {
                token.ThrowIfCancellationRequested();
                delay = nextRequest - Environment.TickCount64;
                if (delay > 0) status = DiscordStatus.RateLimited;
            }
            if (delay > 30_000) return new(false, Pause: true);
            if (delay > 0) await Task.Delay((int)delay, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var response = await transport.Post(url, body, token).ConfigureAwait(false);
            if (response.WaitMs > 0)
            {
                lock (gate)
                {
                    token.ThrowIfCancellationRequested();
                    nextRequest = Environment.TickCount64 + response.WaitMs;
                }
            }
            if (response.Success || response.WaitMs == 0) return response;
            if (attempt >= 3) return new(false, Pause: true);
        }
    }

    public void Dispose()
    {
        Task? task;
        lock (gate)
        {
            if (stopping) return;
            stopping = true;
            task = worker;
        }
        // Local history has already been flushed. Bound network work on shutdown.
        if (task != null && !task.Wait(TimeSpan.FromSeconds(2)))
        {
            lock (gate) Reset();
            task.GetAwaiter().GetResult();
        }
        lock (gate) endpoint = null;
        transport.Dispose();
    }
}
