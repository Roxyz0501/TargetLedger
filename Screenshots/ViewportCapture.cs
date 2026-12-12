using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;

namespace TargetLedger;

internal sealed class ViewportCapture(ITextureProvider textures, ITextureReadbackProvider readback)
{
    private const int MaxEdge = 2560;
    // WIC GUID_ContainerFormatJpeg and its VT_R4 ImageQuality option.
    private static readonly Guid Jpeg = new("19e4a5aa-5662-4fc5-a0c0-1758028e1057");
    private static readonly IReadOnlyDictionary<string, object> Quality =
        new Dictionary<string, object> { ["ImageQuality"] = 0.92f };

    public async Task<ReadOnlyMemory<byte>> WriteAsync(string tempPath, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (ImGui.GetCurrentContext().IsNull) throw new InvalidOperationException("ImGui is unavailable.");
        var main = ImGui.GetMainViewport();
        if (main.IsNull) throw new InvalidOperationException("No game viewport.");
        return await WriteViewportAsync(main.ID, tempPath, token).ConfigureAwait(false);
    }

    internal async Task<ReadOnlyMemory<byte>> WriteViewportAsync(uint viewportId, string tempPath, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (viewportId == 0) throw new InvalidOperationException("Invalid viewport ID.");

        // The SDK may need another Present for capture, scaling or readback. On unload
        // stop waiting without closing resources still in use by the render thread.
        // EncodeAsync owns the wraps. A late completion has no file path to write to.
        var encoding = EncodeAsync(viewportId, token);
        ReadOnlyMemory<byte> jpeg;
        try { jpeg = await encoding.WaitAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _ = encoding.ContinueWith(static task => { _ = task.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            throw;
        }

        await Task.Run(async () =>
        {
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.GetDirectoryName(tempPath)!);
            await using var output = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous);
            await output.WriteAsync(jpeg, token).ConfigureAwait(false);
        }, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return jpeg;
    }

    private async Task<IDalamudTextureWrap> CaptureAsync(uint viewportId, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(1));
        var capture = textures.CreateFromImGuiViewportAsync(new ImGuiViewportTextureArgs
        {
            ViewportId = viewportId,
            AutoUpdate = false,
            TakeBeforeImGuiRender = true,
            KeepTransparency = false
        }, "Target Ledger", deadline.Token);
        try { return await capture.WaitAsync(deadline.Token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            // A stopped render loop may never complete the SDK's first-frame task.
            _ = capture.ContinueWith(static task =>
            {
                if (task.IsCompletedSuccessfully) task.Result.Dispose();
                else _ = task.Exception;
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            token.ThrowIfCancellationRequested();
            throw new TimeoutException("Game viewport was not available within one second.");
        }
    }

    private async Task<ReadOnlyMemory<byte>> EncodeAsync(uint viewportId, CancellationToken token)
    {
        using var frame = await CaptureAsync(viewportId, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        int width = frame.Width, height = frame.Height;
        if (width <= 0 || height <= 0) throw new InvalidDataException("Empty viewport.");
        int edge = Math.Max(width, height);
        int Scale(int value) => Math.Max(1, (int)Math.Round(value * (double)MaxEdge / edge));
        using var reduced = edge <= MaxEdge ? null :
            await textures.CreateFromExistingTextureAsync(frame, new TextureModificationArgs
            {
                NewWidth = Scale(width),
                NewHeight = Scale(height)
            }, leaveWrapOpen: true, debugName: "Target Ledger (scaled)", cancellationToken: token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var source = reduced ?? frame;
        using var buffer = new MemoryStream(Math.Clamp(source.Width * source.Height / 3, 16384, 2097152));
        await readback.SaveToStreamAsync(source, Jpeg, buffer, Quality, leaveWrapOpen: true,
            leaveStreamOpen: true, cancellationToken: token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (buffer.Length == 0) throw new InvalidDataException("Empty screenshot.");
        return buffer.GetBuffer().AsMemory(0, checked((int)buffer.Length));
    }
}
