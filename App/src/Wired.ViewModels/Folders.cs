using System.Globalization;
using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>How the files are shown: as columns, side by side, or as a list whose folders unfold.</summary>
public enum FilesLayout { Columns, List }

/// <summary>What a list of files is sorted by. The folders come first whatever it is.</summary>
public enum FileOrder { Name, Kind, Time, Size }

/// <summary>The paths of a server.</summary>
internal static class Paths
{
    public static string Parent(string path) => path[..Math.Max(1, path.LastIndexOf('/'))];
    public static string Name(string path) => path[(path.LastIndexOf('/') + 1)..];
    public static string Join(string folder, string name) => folder == "/" ? "/" + name : $"{folder}/{name}";
    /// <summary>"é" is one letter, or an "e" and its accent: a Mac server and this computer do not write the same.</summary>
    public static bool AreSame(string one, string other) => string.Equals(one, other, StringComparison.Ordinal) || string.Equals(one.Normalize(), other.Normalize(), StringComparison.Ordinal);
    /// <summary>The folder itself, or anything inside.</summary>
    public static bool IsIn(string path, string folder) => folder == "/" || AreSame(path, folder) || path.Normalize().StartsWith(folder.Normalize() + "/", StringComparison.Ordinal);

    /// <summary>From the first folder to this one.</summary>
    public static IReadOnlyList<string> Way(string path)
    {
        List<string> way = ["/"];
        for (var at = path.IndexOf('/', 1); at > 0; at = path.IndexOf('/', at + 1)) way.Add(path[..at]);
        if (path != "/") way.Add(path);
        return way;
    }

    /// <summary>Without what is inside another one of them: it goes along.</summary>
    public static IReadOnlyList<FileModel> Outermost(IReadOnlyList<FileModel> files) => [.. files.Where(file => !files.Any(other => other != file && other.IsFolder && !AreSame(other.Path, file.Path) && IsIn(file.Path, other.Path)))];
}

/// <summary>A folder on screen, with what it holds. It is read again when the server says that it changed.</summary>
public sealed class FolderModel : Observable
{
    private static readonly TimeSpan Rest = TimeSpan.FromSeconds(0.5);

    private readonly ServerModel server;
    private readonly FilesModel files;
    private readonly List<FileEntry> coming = [];
    private bool isReloadComing;

    internal FolderModel(ServerModel server, FilesModel files, string path)
    {
        (this.server, this.files, Path) = (server, files, path);
        Shelf = new(server, "File_Empty", Load);
    }

    public string Path { get; }
    public string Name => Path == "/" ? server.Name : files.ShownName(Path);
    public Shelf Shelf { get; }
    public LongList<FileModel> Entries { get; } = [];
    public ulong? Available { get; private set; }
    /// <summary>There were more than this program shows: nothing is hidden in silence.</summary>
    public bool IsTruncated { get; private set; }
    /// <summary>What is chosen in it, by path: it stays chosen when the folder is read again.</summary>
    internal IReadOnlyList<string> Chosen { get; set; } = [];
    public IReadOnlyList<FileModel> ChosenFiles => Chosen.Count == 0 ? [] : [.. Entries.Where(file => Chosen.Contains(file.Path))];
    /// <summary>What it holds changed: a list that lost what was chosen in it finds it here.</summary>
    public event Action? Filled;

    private void Load()
    {
        coming.Clear();
        server.Ask(new FilesListCommand(Path), problem => { if (problem is not null) files.Failed(this, problem); });
    }

    internal void Apply(FilesEvent e)
    {
        if (e.First) coming.Clear();
        coming.AddRange(e.Entries);
        if (!e.Last)
        {
            // The first ones show at once. A folder already on screen changes when all is there.
            if (e.First && !Shelf.HasContent) { Show(); Shelf.Loaded(Entries.Count > 0, isOver: false); }
            return;
        }
        (Available, IsTruncated) = (e.Available, e.Truncated);
        Changed(nameof(IsTruncated));
        Show();
        coming.Clear();
        Shelf.Loaded(Entries.Count > 0);
        files.Read(this);
    }

    private void Show()
    {
        var known = Entries.ToDictionary(file => file.Path, StringComparer.Ordinal);
        List<FileModel> made = [];
        var isSame = known.Count > 0;
        foreach (var entry in coming.DistinctBy(entry => entry.Path))
        {
            isSame &= known.TryGetValue(entry.Path, out var file) && file.Entry == entry;
            if (file is not null) file.Entry = entry; else file = new(server, entry);
            made.Add(file);
        }
        // Most of the time, what changed is somewhere else: nothing to sort, nor to draw.
        if (made.Count == Entries.Count && isSame) return;
        Entries.Become(files.InOrder(made));
        Filled?.Invoke();
        files.Changed(this);
    }

    /// <summary>Another order.</summary>
    internal void Sort()
    {
        Entries.Become(files.InOrder([.. Entries]));
        Filled?.Invoke();
    }

    /// <summary>A hundred files that arrive are one change.</summary>
    /// <param name="evenFailed">It could not be read, and may be now.</param>
    internal void ReloadSoon(bool evenFailed = false)
    {
        if (isReloadComing) return;
        isReloadComing = true;
        server.Thread.PostAfter(Rest, () =>
        {
            isReloadComing = false;
            if (!server.IsOnline || !files.IsShown(this)) return;
            // On its way: what it holds may be from before the change.
            if (Shelf.IsLoading) ReloadSoon(evenFailed); else if (Shelf.IsLoaded || evenFailed) Shelf.Load();
        });
    }

    internal void ConnectionLost()
    {
        coming.Clear();
        Shelf.Expire();
    }
}

/// <summary>A line of the list, at its depth.</summary>
public sealed class FileRow(FileModel file, int level) : Observable
{
    private bool isUnfolded;
    public FileModel File => file;
    public int Level => level;
    public bool IsUnfolded { get => isUnfolded; internal set => Set(ref isUnfolded, value); }
    /// <summary>A result of a search is alone: its folder is somewhere else.</summary>
    public bool CanUnfold => file is { IsFolder: true, IsFound: false };
    public override string ToString() => file.ToString();
}

/// <summary>What someone holds with the mouse, from the files of a server.</summary>
/// <param name="Files">Without those inside a folder that is held too.</param>
public sealed record Held(FilesModel From, IReadOnlyList<FileModel> Files);

/// <summary>What becomes of files let go somewhere. Refused, it says why.</summary>
public sealed record Drop(string Text, bool IsPossible, bool IsLink = false);

internal static class FileSort
{
    // The order of the Explorer: "file 2" before "file 10".
    private static readonly StringComparer Names = StringComparer.Create(CultureInfo.CurrentCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);

    public static IReadOnlyList<FileModel> Sort(IEnumerable<FileModel> files, FileOrder order, bool isReversed)
    {
        // Those of other servers come after those of this one.
        var folders = files.OrderBy(file => !file.IsFolder).ThenBy(file => file.IsShareRoot);
        IOrderedEnumerable<FileModel> By<T>(Func<FileModel, T> key, IComparer<T>? comparer = null) => isReversed ? folders.ThenByDescending(key, comparer) : folders.ThenBy(key, comparer);
        return order switch
        {
            FileOrder.Kind => [.. By(file => file.KindName, Names).ThenBy(file => file.Name, Names)],
            FileOrder.Time => [.. By(file => file.Entry.Time ?? 0).ThenBy(file => file.Name, Names)],
            FileOrder.Size => [.. By(file => file.IsFolder ? file.Entry.Items : file.Entry.Size).ThenBy(file => file.Name, Names)],
            _ => [.. By(file => file.Name, Names)],
        };
    }
}

/// <summary>What of the columns shows: the one in use, with what it opened beside it when there is room.</summary>
public static class ColumnsSight
{
    /// <summary>Moves as little as possible; when everything does not fit, the column in use wins.</summary>
    /// <param name="from">Where the view is.</param>
    /// <param name="visible">Its width.</param>
    /// <param name="whole">That of all the columns.</param>
    /// <param name="left">Where the column in use begins, and ends.</param>
    /// <param name="end">Where what it opened ends.</param>
    public static double Offset(double from, double visible, double whole, double left, double right, double end)
    {
        var target = from;
        if (end > target + visible) target = end - visible;
        if (right > target + visible) target = right - visible;
        if (left < target) target = left;
        return Math.Min(Math.Max(0, target), Math.Max(0, whole - visible));
    }
}

/// <summary>Letters typed one after the other over a list go to the item that begins with them.</summary>
public sealed class TypeAhead(TimeProvider clock)
{
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(1);
    private string typed = "";
    private long since;

    public bool IsTyping => typed.Length > 0 && clock.GetElapsedTime(since) < Pause;

    /// <summary>Where to go, or -1.</summary>
    public int Find(char letter, IReadOnlyList<string> names, int current)
    {
        if (char.IsControl(letter)) return -1;
        typed = IsTyping ? typed + letter : $"{letter}";
        since = clock.GetTimestamp();
        // The same letter again goes to the next one that begins with it.
        var isRepeated = typed.Length > 1 && typed.All(other => other == typed[0]);
        var wanted = isRepeated ? typed[..1] : typed;
        var start = typed.Length == 1 || isRepeated ? current + 1 : Math.Max(current, 0);
        for (var step = 0; step < names.Count; step++)
        {
            var at = (start + step) % names.Count;
            if (names[at].StartsWith(wanted, StringComparison.CurrentCultureIgnoreCase)) return at;
        }
        return -1;
    }
}
