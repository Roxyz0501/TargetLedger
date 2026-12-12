using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.InteropServices;
using Dalamud.Interface.Textures;
using TerraFX.Interop.Windows;

// Optional Windows-only SDK integration check. Feed synthetic post-readback data
// to the WIC stage of API 15's SaveToStreamAsync, without launching a D3D device.
// These SDK implementation details are confined to this test executable.
internal static class WicFixture
{
    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(nint reserved, int flags);
    [DllImport("ole32.dll")]
    private static extern void CoUninitialize();

    private delegate void Encode(RawImageSpecification spec, ReadOnlySpan<byte> pixels,
        Guid format, ComPtr<IStream> stream, IReadOnlyDictionary<string, object> props, CancellationToken token);

    public static void Run(Action<byte[]>? sample = null)
    {
        Marshal.ThrowExceptionForHR(CoInitializeEx(0, 0));
        try { Verify(sample); }
        finally { CoUninitialize(); }
    }

    private static void Verify(Action<byte[]>? sample)
    {
        var sdk = typeof(RawImageSpecification).Assembly;
        var wic = sdk.GetType("Dalamud.Interface.Textures.Internal.TextureManager+WicManager", true)!;
        // No texture manager is needed after raw pixels have been read back.
        using var encoder = (IDisposable)Activator.CreateInstance(wic, new object?[] { null })!;
        var save = wic.GetMethod("SaveToStreamUsingWic")!.CreateDelegate<Encode>(encoder);
        var stream = sdk.GetType("Dalamud.Utility.TerraFxCom.ManagedIStream", true)!
            .GetMethod("Create")!.CreateDelegate<Func<Stream, bool, ComPtr<IStream>>>();
        var format = new Guid("19e4a5aa-5662-4fc5-a0c0-1758028e1057");
        const int width = 111, height = 69;
        foreach (int dxgi in new[] { 28, 29, 87, 88, 91, 93, 24, 10 })
        {
            int pitch = dxgi == 10 ? 1024 : 512;
            var spec = new RawImageSpecification(width, height, dxgi, pitch);
            var pixels = new byte[pitch * height];
            var random = new Random(1234);
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int offset = y * pitch + x * (dxgi == 10 ? 8 : 4);
                if (dxgi == 10)
                    for (int c = 0; c < 4; c++)
                        BinaryPrimitives.WriteHalfLittleEndian(pixels.AsSpan(offset + c * 2),
                            (Half)(c == 3 ? 1 : random.NextDouble()));
                else
                    BinaryPrimitives.WriteUInt32LittleEndian(pixels.AsSpan(offset), 0xFF000000u | (uint)random.Next(1 << 24));
            }

            long Length(float quality)
            {
                using var output = new MemoryStream();
                using var destination = stream(output, true);
                save(spec, pixels, format, destination, new Dictionary<string, object> { ["ImageQuality"] = quality }, default);
                var jpeg = output.GetBuffer().AsSpan(0, (int)output.Length);
                int sof = jpeg.IndexOf((ReadOnlySpan<byte>)[0xff, 0xc0]);
                if (jpeg is not [0xff, 0xd8, .., 0xff, 0xd9] || sof < 0 ||
                    BinaryPrimitives.ReadUInt16BigEndian(jpeg[(sof + 5)..]) != height ||
                    BinaryPrimitives.ReadUInt16BigEndian(jpeg[(sof + 7)..]) != width)
                    throw new InvalidDataException($"Invalid JPEG for DXGI {dxgi}.");
                if (dxgi == 28 && quality == .92f) sample?.Invoke(jpeg.ToArray());
                return jpeg.Length;
            }
            long low = Length(0.2f), high = Length(0.92f);
            if (low >= high) throw new InvalidDataException($"ImageQuality not applied to DXGI {dxgi}.");
            Console.WriteLine($"DXGI {dxgi}, {width}x{height}, JPEG bytes at 20% / 92%: {low} / {high}");
        }
    }
}
