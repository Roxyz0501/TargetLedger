using System.Reflection;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;
using TargetLedger;

if (args.Contains("--wic")) await Task.Run(() => WicFixture.Run());

// No ImGui context, graphics device, game frame or external image is used.
var root = Path.Combine(AppContext.BaseDirectory, "fixture-" + Guid.NewGuid().ToString("N"));
var file = Path.Combine(root, "frame.tmp");
int checks = 0;
void Check(bool ok, string test)
{
    if (!ok) throw new InvalidDataException(test);
    Interlocked.Increment(ref checks);
}
async Task Throws<T>(Task task) where T : Exception
{
    try { await task.WaitAsync(TimeSpan.FromSeconds(5)); }
    catch (T) { Check(task.IsCompleted, "adapter did not complete"); return; }
    throw new InvalidDataException($"Expected {typeof(T)}");
}
try
{
    foreach (var (w, h, targetW, targetH) in new[]
    {
        (1920, 1080, 1920, 1080), (2560, 1440, 2560, 1440), (3840, 2160, 2560, 1440),
        (2160, 3840, 1440, 2560), (3440, 1440, 2560, 1072), (8192, 1, 2560, 1)
    })
    {
        var fixture = new Fixture(w, h);
        var jpeg = await fixture.Adapter.WriteViewportAsync(42, file, default);
        bool resized = w != targetW || h != targetH;
        Check(fixture.Captures == 1 && fixture.Saves == 1, "one-shot capture and encode");
        Check(fixture.Scales == (resized ? 1 : 0), "scale only if needed");
        Check(fixture.Encoded is { } frame && frame.Width == targetW && frame.Height == targetH, "aspect ratio");
        Check(fixture.Frame.Disposals == 1 && (!resized || fixture.Reduced?.Disposals == 1), "wrap ownership");
        Check(File.ReadAllBytes(file).SequenceEqual(Fixture.Bytes), "exact bytes without capacity padding");
        Check(jpeg.Span.SequenceEqual(File.ReadAllBytes(file)), "returned memory matches disk");
        await Throws<IOException>(fixture.Adapter.WriteViewportAsync(42, file, default));
        Check(File.ReadAllBytes(file).SequenceEqual(Fixture.Bytes), "no overwrite");
        File.Delete(file);
    }
    var invalid = new Fixture(0, 500);
    await Throws<InvalidOperationException>(invalid.Adapter.WriteViewportAsync(0, file, default));
    await Throws<OperationCanceledException>(invalid.Adapter.WriteAsync(file, new CancellationToken(true)));
    Check(invalid.Captures == 0, "early exit before requesting texture");
    await Throws<InvalidDataException>(invalid.Adapter.WriteViewportAsync(42, file, default));
    Check(invalid.Frame.Disposals == 1 && invalid.Saves == 0, "empty frame");

    var resizeFailure = new Fixture(4096, 3072) { FailResize = true };
    await Throws<InvalidOperationException>(resizeFailure.Adapter.WriteViewportAsync(42, file, default));
    Check(resizeFailure.Frame.Disposals == 1 && resizeFailure.Saves == 0, "scale error");
    var failure = new Fixture(4096, 3072) { FailSave = true };
    await Throws<IOException>(failure.Adapter.WriteViewportAsync(42, file, default));
    Check(failure.Frame.Disposals == 1 && failure.Reduced?.Disposals == 1, "encoder error");

    var delayed = new Fixture(800, 600) { CaptureGate = new() };
    await Throws<TimeoutException>(delayed.Adapter.WriteViewportAsync(42, file, default));
    Check(delayed.CaptureToken.IsCancellationRequested, "independent first-frame deadline");
    delayed.CaptureGate.SetResult(delayed.Frame);
    await delayed.Frame.Closed.Task.WaitAsync(TimeSpan.FromSeconds(1));
    Check(delayed.Frame.Disposals == 1 && delayed.Saves == 0, "late frame discarded");

    using var cancel = new CancellationTokenSource();
    var blocked = new Fixture(4096, 3072) { SaveGate = new() };
    var job = blocked.Adapter.WriteViewportAsync(42, file, cancel.Token);
    await blocked.Saving.Task.WaitAsync(TimeSpan.FromSeconds(1));
    cancel.Cancel();
    await Throws<OperationCanceledException>(job);
    Check(blocked.Frame.Disposals == 0 && blocked.Reduced?.Disposals == 0, "in-use wraps remain valid");
    blocked.SaveGate.SetResult();
    await blocked.Frame.Closed.Task.WaitAsync(TimeSpan.FromSeconds(1));
    Check(blocked.Frame.Disposals == 1 && blocked.Reduced?.Disposals == 1, "late readback cleanup");
    Check(!File.Exists(file), "no file from cancelled or failed requests");
    Console.WriteLine($"{checks} viewport checks passed with SDK proxies.");
}
finally
{
    if (File.Exists(file)) File.Delete(file);
    if (Directory.Exists(root)) Directory.Delete(root);
}

internal sealed class Frame(int width, int height) : IDalamudTextureWrap
{
    public int Width => width;
    public int Height => height;
    public ImTextureID Handle => throw new NotSupportedException();
    public int Disposals;
    public readonly TaskCompletionSource Closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void Dispose() { Interlocked.Increment(ref Disposals); Closed.TrySetResult(); }
}

internal sealed class Fixture
{
    public static readonly byte[] Bytes = [0xFF, 0xD8, 0x01, 0x02, 0xFF, 0xD9];
    public readonly ViewportCapture Adapter;
    public readonly Frame Frame;
    public Frame? Reduced, Encoded;
    public int Captures, Scales, Saves;
    public bool FailResize, FailSave;
    public CancellationToken CaptureToken;
    public TaskCompletionSource<IDalamudTextureWrap>? CaptureGate;
    public TaskCompletionSource? SaveGate;
    public readonly TaskCompletionSource Saving = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Fixture(int width, int height)
    {
        Frame = new(width, height);
        Adapter = new(Service<ITextureProvider>(), Service<ITextureReadbackProvider>());
    }

    private T Service<T>() where T : class
    {
        var proxy = DispatchProxy.Create<T, Stub>();
        ((Stub)(object)proxy).Callback = Handle;
        return proxy;
    }

    private object Handle(string method, object?[] args)
    {
        switch (method)
        {
            case nameof(ITextureProvider.CreateFromImGuiViewportAsync):
                if (args[0] is not ImGuiViewportTextureArgs { ViewportId: 42, AutoUpdate: false,
                    TakeBeforeImGuiRender: true, KeepTransparency: false }) throw new Exception("capture flags");
                Captures++;
                CaptureToken = (CancellationToken)args[2]!;
                return CaptureGate?.Task ?? Task.FromResult<IDalamudTextureWrap>(Frame);
            case nameof(ITextureProvider.CreateFromExistingTextureAsync):
                if (args[0] != Frame || args[2] is not true) throw new Exception("resize input");
                Scales++;
                if (FailResize) throw new InvalidOperationException();
                var modification = (TextureModificationArgs)args[1]!;
                Reduced = new(modification.NewWidth, modification.NewHeight);
                return Task.FromResult<IDalamudTextureWrap>(Reduced);
            case nameof(ITextureReadbackProvider.SaveToStreamAsync):
                if (args[0] != (Reduced ?? Frame) || args[4] is not true || args[5] is not true ||
                    !Equals(args[1], new Guid("19e4a5aa-5662-4fc5-a0c0-1758028e1057")) ||
                    ((IReadOnlyDictionary<string, object>)args[3]!)["ImageQuality"] is not float quality ||
                    quality is < 0.9f or > 1f) throw new Exception("encoder settings");
                Saves++;
                Encoded = (Frame)args[0]!;
                if (FailSave) throw new IOException();
                ((Stream)args[2]!).Write(Bytes);
                Saving.TrySetResult();
                return SaveGate?.Task ?? Task.CompletedTask;
            default: throw new NotSupportedException(method);
        }
    }
}

public class Stub : DispatchProxy
{
    public Func<string, object?[], object> Callback = null!;
    protected override object Invoke(MethodInfo? targetMethod, object?[]? args) => Callback(targetMethod!.Name, args!);
}
