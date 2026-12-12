using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures.TextureWraps;
using TargetLedger;

internal sealed class FakeScreenshots : IScreenshots
{
    public string DirectoryPath { get { FolderRequests++; return ""; } }
    public bool Failed { get; set; }
    public bool Loading { get; set; }
    public IDalamudTextureWrap? Image { get; set; }
    public int Opens, Closes, Retries, FolderRequests;
    public DateTimeOffset Start;
    public Guid Id;
    public void Open(DateTimeOffset start, Guid id)
    {
        Opens++;
        Start = start;
        Id = id;
        Loading = true;
    }
    public void Close()
    {
        Closes++;
        Image?.Dispose();
        Image = null;
        Loading = false;
    }
    public void Retry() { Retries++; Failed = false; }
}

internal sealed class FakeTexture(int width, int height) : IDalamudTextureWrap
{
    public bool Disposed;
    public int Width => width;
    public int Height => height;
    public ImTextureID Handle => new(77UL);
    public void Dispose() => Disposed = true;
}
