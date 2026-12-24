using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace Wired.Bridge;

/// <summary>Closes content for this user of this computer. Null when it cannot be done.</summary>
public interface ISealer
{
    /// <param name="purpose">Part of the seal: what is closed for one purpose does not open for another.</param>
    byte[]? Seal(string purpose, ReadOnlySpan<byte> content);
    byte[]? Open(string purpose, byte[] closed);
}

/// <summary>Content that only this Windows account can open.</summary>
[SupportedOSPlatform("windows")]
public sealed partial class Dpapi : ISealer
{
    private const int UiForbidden = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob { public int Size; public nint Data; }

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptProtectData(in Blob input, nint description, in Blob entropy, nint reserved, nint prompt, int flags, out Blob output);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptUnprotectData(in Blob input, nint description, in Blob entropy, nint reserved, nint prompt, int flags, out Blob output);

    // An empty array has no address, and an empty password is one: a byte stands before.
    public byte[]? Seal(string purpose, ReadOnlySpan<byte> content) => Transform([1, .. content], purpose, isSealing: true);
    public byte[]? Open(string purpose, byte[] closed) => Transform(closed, purpose, isSealing: false) is { Length: > 0 } opened ? opened[1..] : null;

    private static unsafe byte[]? Transform(byte[] content, string purpose, bool isSealing)
    {
        if (content.Length == 0) return null;
        var salt = Encoding.UTF8.GetBytes("fr.read-write.wired:" + purpose);
        fixed (byte* contentAt = content, saltAt = salt)
        {
            var input = new Blob { Size = content.Length, Data = (nint)contentAt };
            var entropy = new Blob { Size = salt.Length, Data = (nint)saltAt };
            var isDone = isSealing ? CryptProtectData(input, 0, entropy, 0, 0, UiForbidden, out var output) : CryptUnprotectData(input, 0, entropy, 0, 0, UiForbidden, out output);
            if (isSealing) CryptographicOperations.ZeroMemory(content);
            // No profile to seal with, as in a session opened with a key instead of a password; or closed by another account.
            if (!isDone) return null;
            var found = new Span<byte>((void*)output.Data, output.Size);
            var result = found.ToArray();
            CryptographicOperations.ZeroMemory(found);
            Marshal.FreeHGlobal(output.Data);
            return result;
        }
    }
}
