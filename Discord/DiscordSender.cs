namespace TargetLedger;

// One short-lived worker per burst. No timer, reader or socket is started by simply
// configuring the webhook, browsing history, or running with delivery switched off.
internal sealed class DiscordSender : IDiscordControl, IDisposable
{
    private readonly object gate = new();
    private readonly Configuration config;
    private readonly DiscordTransport transport;
    private readonly record struct Pending(TargetSession? Row, bool Start, CancellationToken Capture);
    private readonly Queue<Pending> queue = new();
    private readonly Func<TargetSession, CancellationToken, Task<byte[]?>>? readScreenshot;
    private const int Capacity = 128, Batch = 5;
    private Task? worker;
    private CancellationTokenSource? active;
    private Uri? endpoint;
    private long route = 1, since, nextRequest;
    private int failures;
    private bool enabled, stopping, paused, dutyPaused, testQueued;
    private volatile bool pauseNotice;
    private volatile bool overflowNotice;
    private bool overflowReported;
    private volatile DiscordStatus status;

    public DiscordSender(Configuration config, HttpMessageHandler? handler = null,
        Func<TargetSession, CancellationToken, Task<byte[]?>>? readScreenshot = null)
    {
        this.config = config;
        this.readScreenshot = readScreenshot;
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

    private void InvalidateRoute()
    {
        route++;
        since = Environment.TickCount64;
        testQueued = false;
        queue.Clear();
        active?.Cancel();
    }

    private void Reset()
    {
        InvalidateRoute();
        failures = 0;
        paused = pauseNotice = false;
        overflowReported = overflowNotice = false;
        status = IdleStatus;
    }

    // Transient gate for automatic notifications. Keep opt-in, rate limits and
    // any failure pause intact. A manual test contains no observation or image.
    public void SetDutyPaused(bool paused)
    {
        lock (gate)
        {
            if (stopping || paused == dutyPaused) return;
            dutyPaused = paused;
            if (paused)
            {
                InvalidateRoute();
                if (status is DiscordStatus.Sending or DiscordStatus.RateLimited or DiscordStatus.Full)
                    status = IdleStatus;
            }
            else since = Environment.TickCount64;
        }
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
    private bool CanNotify => enabled && !paused && !dutyPaused && !stopping;

    public long RouteFor(long startTick)
    {
        lock (gate) return CanNotify && startTick > since ? route : 0;
    }

    public void OnStarted(ActiveTarget row, Task<byte[]?>? screenshotDigest)
    {
        lock (gate)
        {
            if (!CanNotify || row.StartTick <= since) return;
            var capture = readScreenshot != null && row.ScreenshotId != null && screenshotDigest != null
                ? config.CapturePermission(row.StartTick) : default;
            // Transient view for the uploader only. Start payloads never render end
            // fields and never write a partially completed observation to history.
            var notice = new TargetSession(default, row.Owner, row.Player, row.Start, default, 0,
                row.From, row.From, default, capture.CanBeCanceled ? row.ScreenshotId : null)
                { ScreenshotDigest = capture.CanBeCanceled ? screenshotDigest : null };
            Enqueue(new(notice, true, capture));
        }
    }

    public void OnCommitted(TargetSession row, long permission)
    {
        lock (gate)
        {
            if (!CanNotify || permission != route) return;
            Enqueue(new(row, false, default));
        }
    }

    private void Enqueue(Pending item)
    {
        if (queue.Count >= Capacity)
        {
            status = DiscordStatus.Full;
            if (!overflowReported) overflowReported = overflowNotice = true;
            return;
        }
        queue.Enqueue(item);
        worker ??= Task.Run(Run);
    }

    public void Test()
    {
        lock (gate)
        {
            if (stopping || paused || endpoint == null || testQueued || active != null || queue.Count != 0) return;
            testQueued = true;
            status = DiscordStatus.Sending;
            queue.Enqueue(default);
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
            bool test, start;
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
                test = queue.Peek().Row == null;
                start = queue.Peek().Start;
                active = cancel;
                status = DiscordStatus.Sending;
            }

            Delivery result = default;
            try
            {
                // Coalesce simultaneous starts or a burst from one local commit.
                // Never merge an end with a start or let an end overtake its start.
                if (!test) await Task.Delay(100, cancel.Token).ConfigureAwait(false);
                TargetSession[] rows;
                CancellationToken revoked = default;
                lock (gate)
                {
                    cancel.Token.ThrowIfCancellationRequested();
                    int count = 0;
                    if (test) queue.Dequeue();
                    else
                    {
                        foreach (var pending in queue)
                        {
                            if (pending.Start != start || count == Batch) break;
                            count++;
                        }
                    }
                    rows = test ? [] : new TargetSession[count];
                    for (int i = 0; i < rows.Length; i++)
                    {
                        var item = queue.Dequeue();
                        var row = item.Row!;
                        if (start && row.ScreenshotId != null)
                        {
                            if (config.MayUpload(item.Capture)) revoked = item.Capture;
                            else row = row with { ScreenshotId = null, ScreenshotDigest = null };
                        }
                        rows[i] = row;
                    }
                }
                result = await Deliver(url, rows, start, config.Language, revoked, cancel.Token).ConfigureAwait(false);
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

    private async Task<Delivery> Deliver(Uri url, TargetSession[] rows, bool start, string language, CancellationToken revoked,
        CancellationToken token)
    {
        bool MayAttach() => revoked.CanBeCanceled && config.MayUpload(revoked);
        using var images = MayAttach() ? new DiscordFiles(rows.Length) : null;
        using var upload = images == null ? null : CancellationTokenSource.CreateLinkedTokenSource(token, revoked);
        DiscordFiles? attached = null;
        byte[]? body = null;
        // Only an explicit rejection permits another POST. Recheck capture consent
        // after any rate-limit wait, after reading, and just before each upload.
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
            if (attempt == 1 && images != null && MayAttach())
            {
                await images.Load(rows, readScreenshot!, upload!.Token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (images.Count > 0) attached = images;
            }
            if (attached != null && !MayAttach())
            {
                attached.Dispose();
                attached = null;
                body = null;
            }
            body ??= rows.Length == 0 ? DiscordPayload.Test(language) :
                start ? DiscordPayload.Start(rows, language, attached) : DiscordPayload.Build(rows, language);
            var response = await transport.Post(url, body, attached == null ? token : upload!.Token, attached)
                .ConfigureAwait(false);
            if (response.TooLarge && attached != null && attempt < 3)
            {
                attached.Dispose();
                attached = null;
                body = null;
                continue;
            }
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
        config.ReleaseCapturePermission();
        transport.Dispose();
    }
}
