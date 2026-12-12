using Dalamud.Interface.Textures.TextureWraps;

namespace TargetLedger;

internal interface IScreenshots
{
    string DirectoryPath { get; }
    bool Failed { get; }
    void Retry();
    void Open(DateTimeOffset start, Guid id);
    void Close();
    bool Loading { get; }
    IDalamudTextureWrap? Image { get; }
}
