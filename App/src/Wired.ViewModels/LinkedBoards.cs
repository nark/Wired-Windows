using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>Asked once for each board of another server, before the first text that goes there. What is written stays where it is until then.</summary>
public sealed record PublishQuestion(string Title, string Text, string Button, Action Accept);

/// <summary>The boards other servers share: read like the others, and written in where they allow it. Their first one, which holds them, belongs to who runs this server.</summary>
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

    /// <summary>Above the threads: where the board comes from, or that its server does not answer; for one of this server, who else reads it. Null for most.</summary>
    public string? SourceText => board is not { IsSmart: false } shown ? null
        : shown.IsAway ? server.Texts.Format("Linked_Away", shown.Origin!)
        : shown.IsShared ? server.Texts.Format(shown.IsWritable ? "Linked_SharedWriting" : "Linked_SharedBy", shown.Origin!)
        : shown.Readers.Count > 0 ? server.Texts.Format("Linked_AlsoRead", Named(shown.Readers)) : null;
    /// <summary>All of it: the line is cut when there is no room, and does not name everyone.</summary>
    public string? SourceTip => Tip(board) ?? SourceText;

    /// <summary>Where one writes: that it goes to another server, or that others read it too. Null for most.</summary>
    public string? NoticeOf(string? path) => Boards.FirstOrDefault(item => item.Path == path) switch
    {
        { IsShared: true, IsWritable: true } place => server.Texts.Format("Linked_WritingPublished", place.Origin!),
        { IsShared: true } => server.Texts["Linked_ReadOnlyNow"],
        { Readers.Count: > 0 } place => server.Texts.Format("Linked_WritingRead", Named(place.Readers)),
        _ => null,
    };
    public string? NoticeTipOf(string? path) => Tip(Boards.FirstOrDefault(item => item.Path == path));
    /// <summary>Above the field for the answers.</summary>
    public string? ReplyNotice => HasComposer ? NoticeOf(Place?.Path) : null;
    public string? ReplyNoticeTip => Tip(Place);
    public bool HasReplyNotice => ReplyNotice is not null;

    private const int MostNamed = 3;
    private static string? Tip(BoardModel? place) => place is { IsShared: false, Readers.Count: > MostNamed } ? string.Join("\n", place.Readers) : null;
    internal string Named(IReadOnlyList<string> names) => names.Count switch
    {
        1 => names[0],
        > MostNamed => server.Texts.Format("Linked_OtherServers", names.Count),
        _ => server.Texts.Format("Linked_And", string.Join(", ", names.SkipLast(1)), names[^1]),
    };
    public bool HasSource => SourceText is not null;
    public string SourceGlyph => board is { IsShared: true } ? FilesModel.LinkGlyph : FilesModel.ReadersGlyph;
    /// <summary>The thread is of another server: in the place of the field for the answers.</summary>
    public bool IsReadOnlyHere => thread is not null && !HasComposer;
    /// <summary>What was begun stays in sight, where writing was allowed until now.</summary>
    public bool HasComposer => thread is not null && (From is not { IsWritable: false } || reply.Trim().Length > 0);

    // Writing there

    /// <summary>One moderates nothing on another server: only what one wrote can be changed.</summary>
    internal bool MayChange(string act, string path, bool isOwn) => server.IsOnline && (SharedBoard(path) is { } from
        ? from.IsWritable && isOwn && server.May($"wired.account.board.{act}_own_threads_and_posts")
        : server.May($"wired.account.board.{act}_all_threads_and_posts") || isOwn && server.May($"wired.account.board.{act}_own_threads_and_posts"));

    /// <summary>The files stay on the server they are sent to: why none can be joined. Null where they can.</summary>
    public string? AttachProblemOf(string? path) => path is not null && SharedBoard(path) is { IsWritable: true } from ? server.Texts.Format("Linked_NoFiles", from.Origin!) : null;
    string? IComposer.AttachProblem => CanReply ? AttachProblemOf(Place?.Path) : null;

    /// <summary>The first text for that board waits for an answer.</summary>
    public event Action<PublishQuestion>? PublishAsked;

    /// <summary>Null when it was answered already, and for the boards of this server.</summary>
    public PublishQuestion? PublishQuestionOf(string? path, Action then)
    {
        if (path is null || SharedBoard(path) is not { } from) return null;
        var key = $"{server.Saved.Id:N}/{from.FoldKey}";
        if (server.App.Preferences.PublishedBoards.Contains(key)) return null;
        return new(server.Texts.Format("Linked_PublishTitle", from.Origin!), server.Texts["Linked_PublishText"], server.Texts["Linked_PublishButton"], () =>
        {
            if (!server.App.Preferences.PublishedBoards.Contains(key)) server.App.Preferences = server.App.Preferences with { PublishedBoards = [.. server.App.Preferences.PublishedBoards, key] };
            then();
        });
    }

    /// <summary>Why the other server did not take a text, which is still there. For the boards of this one, the usual reason.</summary>
    internal string WritingProblem(string code, string path) => SharedBoard(path) is not { } from ? server.Reason(code) : server.LinkedProblem(code, from.Origin!);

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
        return Boards.FirstOrDefault(item => item.IsShared && item.Origin == former.Origin && item.Path[item.Path.Split('/')[0].Length..] == rest);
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
        // Many changes are told at once, without saying which: the thread that is open may be one of them.
        if (thread is { } open && again.Contains(open.Summary.Board) && SharedBoard(open.Summary.Board) is { IsAway: false })
        {
            foreach (var post in Posts) post.Expire();
            PostShelf.Load();
        }
        if (!hasAll && !isAskingAll) { AskAll(); return; }
        // Those that came while all of them are being read are not in the answer.
        string[] wanted = [.. Boards.Select(item => item.Path).Where(path => !threadsOf.ContainsKey(path) && !(isAskingAll && askedFor.Contains(path))).Union(again)];
        if (wanted.Length > ReadOneByOne && !isAskingAll) AskAll(); else foreach (var path in wanted) AskOne(path);
    }

    private void SourceChanged()
    {
        foreach (var name in new[] { nameof(SourceText), nameof(SourceTip), nameof(SourceGlyph), nameof(HasSource), nameof(ReplyNotice), nameof(ReplyNoticeTip), nameof(HasReplyNotice), nameof(IsReadOnlyHere), nameof(HasComposer) }) Changed(name);
    }
}
