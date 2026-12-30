using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>The boards other servers share: read like the others, never written in. Their first one, which holds them, belongs to who runs this server.</summary>
public sealed partial class BoardsModel
{
    /// <summary>Above this many, all the threads are read at once rather than board by board.</summary>
    private const int ReadOneByOne = 20;
    private readonly Dictionary<string, BoardModel> shared = [];
    /// <summary>Those whose threads are to be read again, once the list of the boards is there.</summary>
    private readonly HashSet<string> branches = [];
    private bool mustReadBoards;
    /// <summary>The boards the server spoke of since everything was asked for.</summary>
    private HashSet<string>? told;
    /// <summary>The boards that were there then.</summary>
    private HashSet<string> askedFor = [];

    /// <summary>Whether that board comes from another server.</summary>
    internal bool IsShared(string path) => shared.ContainsKey(path);
    internal BoardModel? SharedBoard(string path) => shared.GetValueOrDefault(path);

    /// <summary>"Tools › Lathes", the first one in the language of the user when it is that of another server.</summary>
    internal string TrailOf(string path)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 0 && SharedBoard(parts[0]) is { } root) parts[0] = root.Name;
        return string.Join(" › ", parts);
    }

    /// <summary>A path as it is shown to be chosen.</summary>
    public string ShownPath(string path) => path.Split('/') is [var first, .. var rest] && SharedBoard(first) is { } root ? string.Join('/', rest.Prepend(root.Name)) : path;
    internal SmartBoard Shown(SmartBoard made) => made with { Board = ShownPath(made.Board) };

    private BoardModel? From => Place is { IsShared: true } place ? place : null;

    /// <summary>Above the threads: where the board comes from, or that its server does not answer. Null for the boards of this server.</summary>
    public string? SourceText => board is not { IsShared: true } from ? null
        : from.IsAway ? server.Texts.Format("Linked_Away", from.Origin!)
        : from is { IsShareRoot: true, HasUsualName: true } ? null : server.Texts.Format("Linked_SharedBy", from.Origin!);
    public bool HasSource => SourceText is not null;
    /// <summary>The thread is of another server: in the place of the field for the answers.</summary>
    public bool IsReadOnlyHere => thread is not null && From is not null;
    public bool HasComposer => thread is not null && From is null;

    /// <summary>Where a thread or a board of this server may be put.</summary>
    public IEnumerable<string> OwnBoards => Boards.Where(item => !item.IsShared).Select(item => item.Path);

    // The first board of another server can be renamed, hidden, and closed to some. Those inside it are not to be touched.

    private static bool IsOurs(BoardModel item) => !item.IsSmart && (!item.IsShared || item.IsShareRoot);
    public bool CanRenameBoard(BoardModel item) => CanRename && IsOurs(item);
    public bool CanMoveBoard(BoardModel item) => CanMoveBoards && !item.IsSmart && !item.IsShared;
    /// <summary>Said "hide" for a board of another server: nothing is deleted.</summary>
    public bool CanDeleteBoard(BoardModel item) => CanDelete && IsOurs(item);
    public bool CanSeeRightsOf(BoardModel item) => CanSeeRights && IsOurs(item);
    public bool CanMoveThread(ThreadModel item) => CanMoveThreads && !IsShared(item.Summary.Board);
    public bool CanShare(BoardModel item) => !item.IsSmart && !item.IsShared && server.Administration.Links is { IsAllowed: true, HasAny: true };

    /// <summary>Where the first board of another server was, the same one now: renamed, it is still what one reads.</summary>
    private BoardModel? Renamed(BoardModel? former)
    {
        if (former is not { IsShared: true }) return null;
        var root = former.Path.Split('/')[0];
        // Still there: it is another board that went.
        if (Boards.Any(item => item.Path == root)) return null;
        var rest = former.Path[root.Length..];
        return Listed.FirstOrDefault(item => item.IsShared && item.Origin == former.Origin && item.Path[item.Path.Split('/')[0].Length..] == rest);
    }

    private void KeepShared()
    {
        shared.Clear();
        foreach (var item in Boards) if (item.IsShared) shared[item.Path] = item;
    }

    internal void Apply(BoardChangedEvent e)
    {
        if (e.Branch is { } branch) branches.Add(branch);
        // Many may come at once: the list is read once more at the end, not once for each.
        if (BoardShelf.IsLoading) mustReadBoards = true; else BoardShelf.Load();
    }

    /// <summary>The boards are known: the threads of those that are new, and of those the server said to read again.</summary>
    private void ReadThreads()
    {
        var again = Boards.Where(item => branches.Any(branch => item.Path == branch || item.Path.StartsWith(branch + "/", StringComparison.Ordinal))).Select(item => item.Path).ToList();
        branches.Clear();
        if (Boards.Count == 0) return;
        if (!hasAll && !isAskingAll) { AskAll(); return; }
        // Those that came while all of them are being read are not in the answer.
        string[] wanted = [.. Boards.Select(item => item.Path).Where(path => !threadsOf.ContainsKey(path) && !(isAskingAll && askedFor.Contains(path))).Union(again)];
        if (wanted.Length > ReadOneByOne && !isAskingAll) AskAll(); else foreach (var path in wanted) AskOne(path);
    }

    private void SourceChanged()
    {
        foreach (var name in new[] { nameof(SourceText), nameof(HasSource), nameof(IsReadOnlyHere), nameof(HasComposer) }) Changed(name);
    }
}
