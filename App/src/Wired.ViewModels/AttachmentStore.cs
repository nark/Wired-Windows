using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Wired.ViewModels;

/// <summary>
/// The files of the messages that were seen or sent, for as long as the program is open. The server keeps
/// those of a chat for a while only; asked for again each time they come back on screen, pictures vanished
/// under the eyes of who had seen them. Kept by what they contain, in a folder of this user, up to a weight.
/// </summary>
public sealed class AttachmentStore : IDisposable
{
    private const string Prefix = "Wired-attachments-";
    private readonly string folder;
    private readonly long limit;
    private readonly Lock guard = new();
    /// <summary>The most recently used last.</summary>
    private readonly List<(string Key, long Size)> kept = [];

    public AttachmentStore(string? folder = null, long limit = 512L * 1024 * 1024)
    {
        this.limit = limit;
        this.folder = folder ?? Path.Combine(Path.GetTempPath(), Prefix + Environment.ProcessId);
        if (folder is null) ForgetFormer();
    }

    /// <summary>Those of a run that is over, or that ended badly; not those of a program still open.</summary>
    private static void ForgetFormer()
    {
        try
        {
            foreach (var old in Directory.EnumerateDirectories(Path.GetTempPath(), Prefix + "*"))
                if (int.TryParse(Path.GetFileName(old).AsSpan(Prefix.Length), out var process) && (process == Environment.ProcessId || !IsThere(process))) Delete(old);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static bool IsThere(int process)
    {
        try { using var found = Process.GetProcessById(process); return !found.HasExited; }
        catch (ArgumentException) { return false; }
        // It is there, and not ours to look at.
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { return true; }
    }

    private static void Delete(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static string? KeyOf(string sha256) => sha256.Length == 64 && sha256.All(char.IsAsciiHexDigit) ? sha256.ToUpperInvariant() : null;
    private static string PreviewOf(string id) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id.ToUpperInvariant()))) + ".preview";

    public bool Has(string sha256) => KeyOf(sha256) is { } key && Knows(key);
    public bool HasPreview(string id) => Knows(PreviewOf(id));
    private bool Knows(string key) { lock (guard) return kept.Exists(one => one.Key == key); }

    // These read and write: away from the thread of the interface.

    public byte[]? Find(string sha256) => KeyOf(sha256) is { } key ? Read(key) : null;
    public byte[]? Preview(string id) => Read(PreviewOf(id));

    /// <summary>Only what is what it says: the number comes with the message, the content from the server.</summary>
    public void Keep(byte[] data, string sha256)
    {
        if (KeyOf(sha256) is { } key && Convert.ToHexString(SHA256.HashData(data)) == key) Write(key, data);
    }

    /// <summary>A reduced picture made by the server: nothing tells what it should contain.</summary>
    public void KeepPreview(byte[] data, string id) => Write(PreviewOf(id), data);

    /// <summary>One that was just sent: it will come back in the message, and need not be asked for.</summary>
    internal void KeepFile(string path)
    {
        try { var data = File.ReadAllBytes(path); Write(Convert.ToHexString(SHA256.HashData(data)), data); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private byte[]? Read(string key)
    {
        lock (guard)
        {
            var at = kept.FindIndex(one => one.Key == key);
            if (at < 0) return null;
            var found = kept[at];
            kept.RemoveAt(at);
            try
            {
                var data = File.ReadAllBytes(Path.Combine(folder, key));
                kept.Add(found);
                return data;
            }
            // Someone cleaned the folder: it is asked for again.
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
        }
    }

    private void Write(string key, byte[] data)
    {
        lock (guard)
        {
            if (data.Length == 0 || data.Length > limit / 4 || kept.Exists(one => one.Key == key)) return;
            try
            {
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(Path.Combine(folder, key), data);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return; }
            kept.Add((key, data.Length));
            for (var weight = kept.Sum(one => one.Size); weight > limit && kept.Count > 1; kept.RemoveAt(0))
            {
                weight -= kept[0].Size;
                try { File.Delete(Path.Combine(folder, kept[0].Key)); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    public void Dispose() { lock (guard) { kept.Clear(); Delete(folder); } }

    // On the disk of the user

    private static readonly string[] Reserved = ["CON", "PRN", "AUX", "NUL", "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "CONIN$", "CONOUT$", "CLOCK$"];

    /// <summary>A name chosen by someone else: a name of this folder, and nothing else.</summary>
    public static string SafeName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        // What turns the writing round makes "gpj.exe" look like "exe.jpg".
        var safe = string.Concat(name.Where(letter => !char.IsControl(letter) && char.GetUnicodeCategory(letter) != System.Globalization.UnicodeCategory.Format).Select(letter => invalid.Contains(letter) || letter is '/' or '\\' or ':' ? '_' : letter)).Trim().TrimEnd('.', ' ');
        if (safe.Length > 120) { var ending = Path.GetExtension(safe); safe = ending.Length is > 0 and < 20 ? safe[..(120 - ending.Length)].TrimEnd() + ending : safe[..120].TrimEnd('.', ' '); }
        if (safe.Length == 0) return "file";
        return Reserved.Contains(safe.Split('.')[0].TrimEnd().ToUpperInvariant()) ? "_" + safe : safe;
    }

    /// <summary>In that folder, without ever replacing a file that is there. Null when it could not be written.</summary>
    internal static string? Save(string folder, string name, byte[] data)
    {
        var safe = SafeName(name);
        var (stem, ending) = (Path.GetFileNameWithoutExtension(safe), Path.GetExtension(safe));
        for (var number = 1; number < 1_000; number++)
        {
            var path = Path.Combine(folder, number == 1 ? safe : $"{stem} ({number}){ending}");
            if (File.Exists(path) || Directory.Exists(path)) continue;
            return SaveAs(path, data, FileMode.CreateNew) ? path : null;
        }
        return null;
    }

    /// <summary>Where the user said, in place of what was there: Windows asked them.</summary>
    internal static bool SaveAs(string path, byte[] data, FileMode mode = FileMode.Create)
    {
        try
        {
            using (var file = new FileStream(path, mode, FileAccess.Write)) file.Write(data);
            // From the network, as Windows notes it for a file of a browser. A disk without such notes is no reason to refuse.
            try { File.WriteAllText(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=about:internet\r\n"); } catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException) { }
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }
}
