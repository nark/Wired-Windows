using System.Collections.ObjectModel;
using System.ComponentModel;

namespace Wired.ViewModels;

/// <summary>A file that waits beside the text being written.</summary>
public sealed record DraftFile(string Path, string Name, ulong Size, string? Warning = null)
{
    public string Text => $"{Name} ({ServerModel.SizeText(Size)})";
    public bool HasWarning => Warning is not null;
    public override string ToString() => HasWarning ? $"{Text}, {Warning}" : Text;
}

/// <summary>Files that tell where they were taken, or may. None is joined before the user said so.</summary>
public sealed class PlaceQuestion
{
    internal PlaceQuestion(ITexts texts, IReadOnlyList<DraftFile> files)
    {
        Files = files;
        Text = files.Count == 1 ? texts.Format("Place_One", files[0].Name) : texts.Format("Place_Many", string.Join(", ", files.Select(file => file.Name)));
    }

    internal IReadOnlyList<DraftFile> Files { get; }
    public string Text { get; }
}

/// <summary>What is joined to the message being written.</summary>
public sealed class DraftFiles(ITexts texts, IInterfaceThread thread) : Observable
{
    // Those of the servers.
    public const int Most = 8;
    public const long LargestOne = 16 * 1024 * 1024, LargestTogether = 32 * 1024 * 1024;

    private int reading, generation;
    private PlaceQuestion? question;

    public ObservableCollection<DraftFile> All { get; } = [];
    public bool HasAny => All.Count > 0;
    /// <summary>A disk can take its time, a network one more: the window does not wait, the message does.</summary>
    public bool IsReading => reading > 0;
    public PlaceQuestion? Question { get => question; private set { if (Set(ref question, value)) Changed(nameof(HasQuestion)); } }
    public bool HasQuestion => question is not null;
    /// <summary>Nothing is on its way, and nothing waits for an answer.</summary>
    public bool IsSettled => !IsReading && !HasQuestion;

    /// <summary><paramref name="then"/> gets null, or why some of them were not taken.</summary>
    public void Add(IEnumerable<string> paths, Action<string?> then)
    {
        string[] wanted = [.. paths];
        if (wanted.Length == 0) return;
        reading++;
        var asked = generation;
        Changed(nameof(IsReading));
        List<(string Name, DraftFile? File, PlaceOutcome Outcome, bool IsTooLarge)> found = [];
        thread.Aside(() => { foreach (var path in wanted.Take(Most + 1)) found.Add(Read(path)); }, () =>
        {
            if (asked != generation) { foreach (var (_, file, _, _) in found) if (file is not null) Forget(file); return; }
            reading--;
            string? wrong = null;
            List<DraftFile> doubtful = [.. question?.Files ?? []];
            foreach (var (name, file, outcome, isTooLarge) in found)
            {
                if (All.Count + doubtful.Count >= Most) { wrong = texts.Format("Files_TooMany", Most); if (file is not null) Forget(file); continue; }
                if (!isTooLarge && file is null) { wrong = texts.Format("Files_NotReadable", name); continue; }
                if (file is null || All.Concat(doubtful).Sum(known => (long)known.Size) + (long)file.Size > LargestTogether)
                {
                    wrong = texts.Format("Files_TooLarge", name, ServerModel.SizeText(LargestOne));
                    if (file is not null) Forget(file);
                    continue;
                }
                if (outcome == PlaceOutcome.MayRemain) doubtful.Add(file with { Warning = texts["Place_Warning"] }); else All.Add(file);
            }
            if (doubtful.Count > (question?.Files.Count ?? 0)) Question = new(texts, doubtful);
            Tell();
            then(wrong);
        });
    }

    private void Tell() { Changed(nameof(HasAny)); Changed(nameof(IsReading)); Changed(nameof(IsSettled)); }

    /// <summary>The user knows what they tell, and sends them as they are.</summary>
    public void Accept()
    {
        foreach (var file in question?.Files ?? []) All.Add(file);
        Question = null;
        Tell();
    }

    public void Refuse()
    {
        Question = null;
        Tell();
    }

    public void Remove(DraftFile file)
    {
        All.Remove(file);
        Forget(file);
        Tell();
    }

    /// <summary>They are with the server.</summary>
    internal void Sent(IEnumerable<DraftFile> files) { foreach (var file in files) Remove(file); }

    /// <summary>The message is given up. A file still being read will not come.</summary>
    public void Clear()
    {
        generation++;
        reading = 0;
        question = null;
        Sent([.. All]);
        Changed(string.Empty);
    }

    internal IReadOnlyList<DraftFile> Take()
    {
        DraftFile[] taken = [.. All];
        All.Clear();
        Tell();
        return taken;
    }

    internal void GiveBack(IReadOnlyList<DraftFile> files)
    {
        foreach (var file in files) All.Add(file);
        Tell();
    }

    internal static IReadOnlyList<string>? Paths(IReadOnlyList<DraftFile> files) => files.Count > 0 ? [.. files.Select(file => file.Path)] : null;

    // The copies of the photos, without the place they were taken.

    private static string Copies => System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Wired-photos");

    /// <summary>Away from the thread of the interface.</summary>
    private static (string Name, DraftFile? File, PlaceOutcome Outcome, bool IsTooLarge) Read(string path)
    {
        var name = System.IO.Path.GetFileName(path);
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length == 0) return (name, null, default, false);
            if (file.Length > LargestOne) return (name, null, default, true);
            var (clean, outcome) = PlaceInFile.Remove(File.ReadAllBytes(path), name);
            if (clean is null) return (name, new(path, name, (ulong)file.Length), outcome, false);
            // A folder of its own keeps the name as it is.
            var copy = System.IO.Path.Combine(NewFolder(), name);
            File.WriteAllBytes(copy, clean);
            return (name, new(copy, name, (ulong)clean.Length), outcome, false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return (name, null, default, false); }
    }

    /// <summary>For what becomes a file only to be sent. It goes with the message.</summary>
    public static string NewFolder() => Directory.CreateDirectory(System.IO.Path.Combine(Copies, Guid.NewGuid().ToString("N"))).FullName;

    internal static void Forget(DraftFile file)
    {
        if (!file.Path.StartsWith(Copies, StringComparison.OrdinalIgnoreCase)) return;
        try { Directory.Delete(System.IO.Path.GetDirectoryName(file.Path)!, recursive: true); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Those of a former run that ended too soon.</summary>
    internal static void ForgetAll()
    {
        try { if (Directory.Exists(Copies)) Directory.Delete(Copies, recursive: true); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>What the field at the bottom writes to: a chat, someone, a thread.</summary>
public interface IComposer : INotifyPropertyChanged
{
    string Draft { get; set; }
    bool CanWrite { get; }
    string Placeholder { get; }
    string? SendProblem { get; }
    Command Send { get; }
    DraftFiles Files { get; }
    bool CanAttach { get; }
    /// <summary>Why no file can be joined where one can write all the same. Null for most.</summary>
    string? AttachProblem => null;
    /// <summary>What to know before it is sent. Null for most.</summary>
    string? Notice => null;
    bool IsSending { get; }
    void Attach(IEnumerable<string> paths);
    /// <summary>What was sent before comes back in the field.</summary>
    bool Recall(bool isBack) => false;
    /// <summary>Null where nobody is named: in a private message.</summary>
    NickCompletion? Completion => null;
}
