using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace TargetLedger;

// Windows DPAPI, current user, no prompts. Neither descriptions nor exception
// messages contain the endpoint. The clear input is pinned only during the call.
internal static unsafe class WebhookSecret
{
    private const int NoUi = 1; // CRYPTPROTECT_UI_FORBIDDEN, no LOCAL_MACHINE flag.
    private static ReadOnlySpan<byte> Context => "TargetLedger/Discord/v1"u8;

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob(int length, byte* data)
    {
        public int Length = length;
        public byte* Data = data;
    }

    [DllImport("crypt32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool CryptProtectData(in Blob source, nint description, in Blob entropy,
        nint reserved, nint prompt, int flags, out Blob result);

    [DllImport("crypt32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool CryptUnprotectData(in Blob source, nint description, in Blob entropy,
        nint reserved, nint prompt, int flags, out Blob result);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint LocalFree(nint memory);

    internal static byte[] Fingerprint(string text) => SHA256.HashData(MemoryMarshal.AsBytes(text.AsSpan()));
    internal static string? Protect(string text) => Transform(MemoryMarshal.AsBytes(text.AsSpan()), true);

    internal static string? Reveal(string encoded)
    {
        if (encoded.Length is 0 or > 8192) return null;
        try { return Transform(Convert.FromBase64String(encoded), false); }
        catch (FormatException) { return null; }
    }

    private static string? Transform(ReadOnlySpan<byte> input, bool protect)
    {
        if (input.Length == 0 || protect && input.Length > 4096 || !OperatingSystem.IsWindows()) return null;
        fixed (byte* data = input, context = Context)
        {
            var source = new Blob(input.Length, data);
            var entropy = new Blob(Context.Length, context);
            Blob result = default;
            try
            {
                bool ok = protect
                    ? CryptProtectData(source, 0, entropy, 0, 0, NoUi, out result)
                    : CryptUnprotectData(source, 0, entropy, 0, 0, NoUi, out result);
                if (!ok || result.Data == null || result.Length <= 0) return null;
                var bytes = new ReadOnlySpan<byte>(result.Data, result.Length);
                if (protect) return bytes.Length <= 6144 ? Convert.ToBase64String(bytes) : null;
                return bytes.Length <= 4096 && bytes.Length % 2 == 0 ? new string(MemoryMarshal.Cast<byte, char>(bytes)) : null;
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            { return null; }
            finally
            {
                if (result.Data != null)
                {
                    CryptographicOperations.ZeroMemory(new Span<byte>(result.Data, result.Length));
                    LocalFree((nint)result.Data);
                }
            }
        }
    }
}
