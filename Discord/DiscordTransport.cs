using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace TargetLedger;

internal readonly record struct Delivery(bool Success, bool Pause = false, int WaitMs = 0, bool TooLarge = false);

internal sealed class DiscordTransport(HttpMessageHandler? handler = null) : IDisposable
{
    private HttpClient? client;

    private static HttpClient Create(HttpMessageHandler? handler)
    {
        var http = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            ActivityHeadersPropagator = null,
            ConnectTimeout = TimeSpan.FromSeconds(4),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            MaxConnectionsPerServer = 1,
        });
        var version = typeof(DiscordTransport).Assembly.GetName().Version;
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"DiscordBot (https://github.com/Roxyz0501/TargetLedger, {version})");
        return http;
    }

    public async Task<Delivery> Post(Uri url, byte[] body, CancellationToken cancel, DiscordFiles? files = null)
    {
        cancel.ThrowIfCancellationRequested();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(files == null ? 8 : 20));
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        var json = new ByteArrayContent(body);
        json.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        if (files == null) request.Content = json;
        else
        {
            var form = new MultipartFormDataContent();
            request.Content = form;
            form.Add(json, "payload_json");
            for (int i = 0; i < files.Count; i++)
            {
                var content = new ByteArrayContent(files[i]);
                content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
                form.Add(content, $"files[{i}]", DiscordFiles.Name(i));
            }
        }
        client ??= Create(handler);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
            .ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var wait = await RetryDelay(response, timeout.Token).ConfigureAwait(false);
            return new(false, WaitMs: wait);
        }
        if (!response.IsSuccessStatusCode)
            return new(false, Pause: (int)response.StatusCode is >= 300 and < 500,
                TooLarge: response.StatusCode == HttpStatusCode.RequestEntityTooLarge);
        // The confirmation can contain names, coordinates and the message itself.
        // Never deserialize it or put request/response contents into the plugin log.
        var reset = Header(response, "X-RateLimit-Remaining") == "0"
            ? Milliseconds(Header(response, "X-RateLimit-Reset-After")) : 0;
        return new(true, WaitMs: reset);
    }

    private static string? Header(HttpResponseMessage message, string name) =>
        message.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

    private static int Milliseconds(string? value)
    {
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) ||
            !double.IsFinite(seconds) || seconds <= 0) return 0;
        return (int)Math.Clamp(Math.Ceiling(seconds * 1000), 250, int.MaxValue);
    }

    private static async Task<int> RetryDelay(HttpResponseMessage response, CancellationToken token)
    {
        var delay = Milliseconds(Header(response, "Retry-After"));
        if (delay > 0) return delay;
        if (response.Content.Headers.ContentLength is > 4096) return 2000;
        try
        {
            await response.Content.LoadIntoBufferAsync(4096, token).ConfigureAwait(false);
            using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
            if (json.RootElement.TryGetProperty("retry_after", out var seconds))
                delay = Milliseconds(seconds.GetRawText());
        }
        catch (Exception ex) when (ex is JsonException or HttpRequestException or InvalidOperationException) { }
        return delay > 0 ? delay : 2000;
    }

    public void Dispose()
    {
        if (client != null) client.Dispose();
        else handler?.Dispose();
    }
}
