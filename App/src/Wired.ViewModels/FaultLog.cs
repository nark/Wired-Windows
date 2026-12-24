using System.Collections.Concurrent;
using System.Globalization;
using System.IO.MemoryMappedFiles;
using System.Text;
using System.Text.RegularExpressions;

namespace Wired.ViewModels;

/// <summary>
/// What went wrong, in a file of this computer: the kind of each error and where it was, never what was being
/// said, nor to whom, nor on which server. The last steps are kept too, in a memory that outlives the program:
/// some errors of Windows end it before anything can be written.
/// </summary>
public sealed partial class FaultLog : IDisposable
{
    private const int StepSize = 96, StepCount = 80, Head = 16;
    private const long Largest = 512 * 1024;
    private const int MostFaults = 200;

    private readonly Lock guard = new();
    private readonly string path;
    private readonly HashSet<string> seen = [];
    private MemoryMappedFile? memory;
    private MemoryMappedViewAccessor? steps;
    private int step, faults;

    /// <param name="about">The version, the system: nothing that says who.</param>
    public FaultLog(string folder, string about)
    {
        Folder = folder;
        path = Path.Combine(folder, "Wired.log");
        Quietly(() =>
        {
            Directory.CreateDirectory(folder);
            if (File.Exists(path) && new FileInfo(path).Length > Largest) File.Move(path, Path.Combine(folder, "Wired.old.log"), overwrite: true);
            var former = Recall(Path.Combine(folder, "last-steps.bin"));
            Write($"=== {DateTime.Now:yyyy-MM-dd HH:mm:ss} {about}\n", isUrgent: false);
            if (former is null) return;
            WasCut = true;
            Write($"The last time, the program did not end by itself. Its last steps:\n{former}", isUrgent: true);
        });
        // Another Wired that runs already holds it: this one does without.
        Quietly(() =>
        {
            var file = new FileStream(Path.Combine(folder, "last-steps.bin"), FileMode.Create, FileAccess.ReadWrite, FileShare.Read);
            memory = MemoryMappedFile.CreateFromFile(file, null, Head + StepSize * StepCount, MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, leaveOpen: false);
            steps = memory.CreateViewAccessor();
            steps.Write(0, 1);
        });
    }

    public string Folder { get; }
    /// <summary>The run before this one ended without closing.</summary>
    public bool WasCut { get; private set; }

    /// <summary>Costs nothing: it is only written on the disk if the program does not end by itself.</summary>
    public void Step(string what)
    {
        lock (guard)
        {
            if (steps is null) return;
            var line = Encoding.UTF8.GetBytes($"{DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)} {what}");
            var place = new byte[StepSize];
            line.AsSpan(0, Math.Min(line.Length, StepSize - 1)).CopyTo(place);
            steps.WriteArray(Head + step % StepCount * StepSize, place, 0, StepSize);
            step++;
            steps.Write(4, step);
        }
    }

    private static string? Recall(string file)
    {
        if (!File.Exists(file)) return null;
        byte[] all;
        using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) { all = new byte[stream.Length]; stream.ReadExactly(all); }
        if (all.Length < Head + StepSize * StepCount || BitConverter.ToInt32(all, 0) != 1) return null;
        var count = BitConverter.ToInt32(all, 4);
        var text = new StringBuilder();
        for (var index = Math.Max(0, count - StepCount); index < count; index++)
            text.Append("    ").Append(Encoding.UTF8.GetString(all, Head + index % StepCount * StepSize, StepSize).TrimEnd('\0')).Append('\n');
        return text.ToString();
    }

    /// <summary>An error that would have ended the program. Written at once, down to the disk. False when it was told already.</summary>
    public bool Fault(Exception error, string where, string? more = null)
    {
        bool isNew;
        lock (guard)
        {
            isNew = seen.Add($"{where} {error.GetType()} {FirstPlace(error)}");
            if (++faults > MostFaults) return isNew;
        }
        Write($"{DateTime.Now:HH:mm:ss.fff} FAULT, {where}: {Told(error)}{(more is null ? "" : $"  {Clean(more, isOfWindows: true)}\n")}", isUrgent: true);
        return isNew;
    }

    /// <summary>
    /// One that is only passing by, and may be caught. An error inside Windows ends the program without a word: what was
    /// raised just before is then all there is to go by. Each kind once.
    /// </summary>
    public void Seen(Exception error, string stack)
    {
        lock (guard)
        {
            if (seen.Count > MostFaults || !seen.Add($"passing {error.GetType()} {error.HResult} {stack.Split('\n').Skip(2).FirstOrDefault(line => !line.Contains("WinRT.", StringComparison.Ordinal))}")) return;
        }
        Write($"{DateTime.Now:HH:mm:ss.fff} passing: {error.GetType().FullName} ({error.HResult:X8}) {Clean(error.Message, IsOfWindows(error))}\n{Places(string.Join('\n', stack.Split('\n').Take(24)).TrimEnd())}\n", isUrgent: false);
    }

    private static string FirstPlace(Exception error) => error.StackTrace?.Split('\n').FirstOrDefault()?.Trim() ?? "";
    private static bool IsOfWindows(Exception error) => error is System.Runtime.InteropServices.COMException || error.GetType().Name.Contains("Xaml", StringComparison.Ordinal) || error.GetType().Name.Contains("Layout", StringComparison.Ordinal);

    internal static string Told(Exception error)
    {
        var text = new StringBuilder();
        for (var (now, depth) = (error, 0); now is not null && depth < 6; now = now.InnerException!, depth++)
            text.Append(depth > 0 ? "  because of " : "").Append(now.GetType().FullName).Append(CultureInfo.InvariantCulture, $" ({now.HResult:X8}) ").Append(Clean(now.Message, IsOfWindows(now))).Append('\n').Append(Places(now.StackTrace ?? "   (nowhere)")).Append('\n');
        return text.ToString();
    }

    [GeneratedRegex(@"^[A-Za-z]+_\w+(?=,|$)")] private static partial Regex Key();
    [GeneratedRegex(@"[A-Za-z][A-Za-z0-9+.-]*://\S+|\\\\\S.*|[A-Za-z]:[\\/].*|\S+@\S+|\b\d{1,3}(\.\d{1,3}){3}(:\d+)?\b|\b[\w-]+(\.[\w-]+)*\.[a-z]{2,}(:\d+)?\b")] private static partial Regex Address();
    [GeneratedRegex(@"(?<= in )\S.*[\\/](?=[^\\/\r\n]+:line)")] private static partial Regex SourceFolder();
    /// <summary>The name of the file, not the folder of who built it.</summary>
    private static string Places(string stack) => SourceFolder().Replace(stack, "");

    /// <summary>
    /// The messages of .NET can hold what they were given: a text, a path, an address. Only their name is kept. Those of
    /// the screens name a property or a resource, which is what one looks for.
    /// </summary>
    internal static string Clean(string message, bool isOfWindows)
    {
        // Here .NET gives the name of its message, then what it is about.
        if (Key().Match(message) is { Success: true } key) return key.Value;
        if (!isOfWindows) return message.Length == 0 ? "" : "[…]";
        var line = string.Join(' ', message.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        line = Address().Replace(line, "[…]");
        return line.Length > 400 ? line[..400] + "…" : line;
    }

    private readonly ConcurrentQueue<(string Text, bool IsUrgent)> lines = new();
    /// <summary>Only touched by who writes.</summary>
    private readonly StringBuilder late = new();
    private int writing;

    /// <summary>
    /// Nobody waits here for a disk: whoever writes takes the lines of the others too. The thread of a window that waits for a
    /// lock goes on with its queue meanwhile, and a second error would come in the middle of the first.
    /// </summary>
    private void Write(string text, bool isUrgent)
    {
        lines.Enqueue((text, isUrgent));
        // Again if one more came between the last line and the end of the writing.
        while (!lines.IsEmpty && Interlocked.CompareExchange(ref writing, 1, 0) == 0)
        {
            try { Quietly(WriteLines); } finally { Volatile.Write(ref writing, 0); }
        }
    }

    private void WriteLines()
    {
        var isUrgent = false;
        // Another program may be reading the file, and let nobody write meanwhile: what it kept out comes with the next one.
        while (lines.TryDequeue(out var line))
        {
            isUrgent |= line.IsUrgent;
            if (late.Length < 64 * 1024) late.Append(line.Text);
        }
        using var file = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        file.Write(Encoding.UTF8.GetBytes(late.ToString().ReplaceLineEndings("\n")));
        file.Flush(flushToDisk: isUrgent);
        late.Clear();
    }

    private static void Quietly(Action action)
    {
        try { action(); }
        // A disk that is full, a folder that is closed: what tells of errors must not make any.
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { }
    }

    /// <summary>The program ends as it should.</summary>
    public void Dispose()
    {
        // What was kept out, and what another thread is still writing.
        Write("", isUrgent: true);
        SpinWait.SpinUntil(() => Volatile.Read(ref writing) == 0, 1_000);
        lock (guard)
        {
            Quietly(() => steps?.Write(0, 0));
            steps?.Dispose();
            memory?.Dispose();
            (steps, memory) = (null, null);
        }
    }
}
