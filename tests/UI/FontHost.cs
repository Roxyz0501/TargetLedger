using System.Reflection;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;

// Route the plugin's font requests into an isolated native ImGui context.
public unsafe class FontHost : DispatchProxy
{
    internal static readonly List<ImFontPtr> Fonts = [];
    internal static readonly List<GCHandle> Ranges = [];
    private ImFontPtr font;

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        switch (method!.Name)
        {
            case "get_UiBuilder":
            case "get_FontAtlas":
                return Create(method.ReturnType, typeof(FontHost));
            case "get_BuildStep":
                return FontAtlasBuildStep.PreBuild;
            case "NewDelegateFontHandle":
                var toolkit = Create<IFontAtlasBuildToolkitPreBuild, FontHost>();
                ((FontAtlasBuildStepDelegate)args![0]!)(toolkit);
                var handle = Create<IFontHandle, FontHost>();
                ((FontHost)handle).font = Fonts[^1];
                return handle;
            case "AddDalamudAssetFont":
                var spec = (SafeFontConfig)args![1]!;
                var ranges = GCHandle.Alloc(spec.GlyphRanges, GCHandleType.Pinned);
                Ranges.Add(ranges);
                var native = ImGui.ImFontConfig();
                try
                {
                    native.FontDataOwnedByAtlas = true;
                    native.FontNo = spec.FontNo;
                    native.OversampleH = 2;
                    native.OversampleV = 1;
                    native.GlyphMaxAdvanceX = float.MaxValue;
                    native.RasterizerMultiply = 1;
                    string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                        "XIVLauncher/dalamudAssets/dev/UIRes/NotoSansCJK-Regular.ttc");
                    var loaded = ImGui.GetIO().Fonts.AddFontFromFileTTF(file, spec.SizePx, native, (ushort*)ranges.AddrOfPinnedObject());
                    Fonts.Add(loaded);
                    return loaded;
                }
                finally { native.Destroy(); }
            case "Push":
                ImGui.PushFont(font);
                return Pop.Instance;
            case "Dispose":
                return null;
            default:
                throw new NotSupportedException(method.Name);
        }
    }

    private sealed class Pop : IDisposable
    {
        public static readonly Pop Instance = new();
        public void Dispose() => ImGui.PopFont();
    }
}
