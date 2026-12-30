using System.Collections.ObjectModel;
using System.Globalization;
using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>How the threads of a board are sorted.</summary>
public enum ThreadOrder { LastAnswer, Newest, Subject, MostAnswered, Nick, Unread }

public sealed class BoardModel(ServerModel server, Board board) : Observable
{
    private int unread;
    private bool hasInside, isFolded;
    /// <summary>Others are in it, which can be put out of sight.</summary>
    public bool HasInside { get => hasInside; internal set => Set(ref hasInside, value); }
    public bool IsFolded { get => isFolded; internal set { if (Set(ref isFolded, value)) CountChanged(); } }

    /// <summary>Under an open title, each board says its own.</summary>
    private bool Counts => !IsShareRoot || isFolded;
    public bool ShowsUnread => HasUnread && Counts;
    public bool ShowsMentions => HasMentions && Counts;
    private void CountChanged() { foreach (var name in new[] { nameof(HasUnread), nameof(HasMentions), nameof(ShowsUnread), nameof(ShowsMentions) }) Changed(name); }

    /// <summary>A smart one. It has no path: nothing can be written in it, nor done to it on the server.</summary>
    internal BoardModel(ServerModel server, SmartBoard smart) : this(server, new Board("", true, false)) => (Smart, Name) = (smart, smart.Name);

    public SmartBoard? Smart { get; }
    public bool IsSmart => Smart is not null;
    /// <summary>What a smart one asks for, under its name.</summary>
    public string Criteria => (Smart is null ? null : server.Boards.Shown(Smart))?.Describe(server.Texts) ?? "";
    public bool HasCriteria => Criteria.Length > 0;
    internal string Key => Smart?.Id ?? Path;
    public string Path { get; } = board.Path;
    public string Name { get; } = NameOf(server, board);
    public string Parent { get; } = board.Path.LastIndexOf('/') is > 0 and var end ? board.Path[..end] : "";
    /// <summary>Those of another server are under its title, not inside a board.</summary>
    public int Level { get; } = Math.Max(0, board.Path.Split('/', StringSplitOptions.RemoveEmptyEntries).Length - (board.Origin is null ? 1 : 2));
    public bool IsWritable => board.Writable;

    // From another server

    /// <summary>The name of the server that shares it. Null: it is of this one.</summary>
    public string? Origin => board.Origin;
    public bool IsShared => board.Origin is not null;
    /// <summary>The one that holds all those of that server. It has no thread: it is the title of their section.</summary>
    public bool IsShareRoot => IsShared && !board.Path.Contains('/', StringComparison.Ordinal);
    /// <summary>Something can be done to it by this user.</summary>
    public bool HasActions { get; internal set => Set(ref field, value); }
    /// <summary>The linked servers whose users read this board too. None, for most.</summary>
    internal IReadOnlyList<string> Readers => board.SharedWith ?? [];
    /// <summary>In the list, before what is not read: the one that was shared, not those inside, which the same servers read.</summary>
    public bool IsSharedHere => !IsShared && Readers.Count > 0 && !FilesModel.AreSame(Readers, server.Boards.Boards.FirstOrDefault(item => item.Path == Parent)?.Readers);
    public string? MarkTip => IsSharedHere ? server.Texts.Format("Linked_AlsoRead", string.Join(", ", Readers)) : null;
    /// <summary>What "folded" is kept under. That of another server follows it when it is renamed here.</summary>
    internal string FoldKey => board.Origin is { } from ? $"/{from}{Path[Path.Split('/')[0].Length..]}" : Path;
    /// <summary>That server does not answer: what is known of it stays.</summary>
    public bool IsAway => IsShared && board.Available == false;

    private static string NameOf(ServerModel server, Board board)
    {
        var last = board.Path.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? board.Path;
        return board.Origin is { } origin && last == board.Path && UsualEnd(board) is { } end ? server.Texts.Format("Linked_BoardName", origin) + end : last;
    }

    /// <summary>The servers name it in English, with the address behind when the name is taken: what comes after the name of the server, or null when it was renamed.</summary>
    private static string? UsualEnd(Board board)
    {
        var usual = $"Shared by {board.Origin?.Replace('/', '-')}";
        if (!board.Path.StartsWith(usual, StringComparison.Ordinal)) return null;
        var end = board.Path[usual.Length..];
        return end.Length == 0 || end.StartsWith(" (", StringComparison.Ordinal) ? end : null;
    }

    public string Initials => ServerModel.InitialsOf(Name);
    public int Unread { get => unread; internal set { if (Set(ref unread, value)) CountChanged(); } }
    public bool HasUnread => unread > 0;
    /// <summary>How many of its threads have something new that names the user.</summary>
    public int Mentions { get; internal set { if (Set(ref field, value)) CountChanged(); } }
    public bool HasMentions => Mentions > 0;
    public override string ToString() => (unread == 0 ? Name : HasMentions ? server.Texts.Format("Talk_AccessibleMentions", Name, unread, Mentions) : server.Texts.Format("Talk_AccessibleUnread", Name, unread))
        + (IsAway ? ", " + server.Texts.Format("Linked_Away", Origin!) : IsSharedHere ? ", " + MarkTip : "");
}

public sealed class ThreadModel(ServerModel server, ThreadSummary summary) : Observable
{
    private ThreadSummary summary = summary;
    private bool isUnread;
    public string Id => summary.Id;
    public string Subject => summary.Subject.Length > 0 ? summary.Subject : server.Texts["Board_NoSubject"];
    public string Nick => summary.Nick;
    /// <summary>With their server, when it is another one: "Paul · The Workshop".</summary>
    public string Author => Signed(server, summary.Nick, summary.Own, summary.Author);
    /// <summary>One's own text with another server beside it: it was changed there.</summary>
    internal static string Signed(ServerModel server, string nick, bool isOwn, string? origin) => isOwn && origin is { Length: > 0 } ? server.Texts.Format("Linked_OwnChanged", origin) : Signed(nick, origin);
    /// <summary>Of another server: there is no writing to them here.</summary>
    public bool IsFromAfar => summary.Author is not null;
    internal static string Signed(string nick, string? origin) => origin is { Length: > 0 } ? $"{nick} · {origin}" : nick;
    public bool IsOwn => summary.Own;
    public DateTimeOffset Started => DateTimeOffset.FromUnixTimeMilliseconds(summary.Time);
    public long LastTime => Math.Max(summary.Time, summary.LastReplyTime ?? 0);
    public string LastTimeText => server.ShortTime(DateTimeOffset.FromUnixTimeMilliseconds(LastTime));
    public string RepliesText => summary.Replies switch { 0 => "", 1 => server.Texts["Board_OneReply"], var count => server.Texts.Format("Board_Replies", count) };
    public bool HasReplies => summary.Replies > 0;
    /// <summary>What its first post was answered with.</summary>
    public string Emojis => string.Concat((summary.Emojis ?? []).Take(5));
    public bool HasEmojis => summary.Emojis is { Count: > 0 };
    public bool IsUnread { get => isUnread; internal set => Set(ref isUnread, value); }
    /// <summary>Among what is new in it, something names the user.</summary>
    public bool HasMention { get; internal set => Set(ref field, value); }
    public override string ToString() => $"{(HasMention ? server.Texts["Line_Mentions"] + " " : "")}{(isUnread ? server.Texts["Board_Unread"] + ", " : "")}{Subject}, {Author}, {LastTimeText}{(HasReplies ? ", " + RepliesText : "")}";

    public ThreadSummary Summary { get => summary; set { summary = value; Changed(string.Empty); } }
}

public sealed class PostModel(ServerModel server, Post post, ThreadModel thread, string? words = null)
{
    internal Post Raw => post;
    /// <summary>Received again as it was: its place, its reactions and its pictures stay.</summary>
    internal bool IsSame(Post now, string? looked) => now with { Attachments = post.Attachments } == post && now.Attachments.SequenceEqual(post.Attachments) && looked == words;
    private bool isAsked, wasAsked;
    /// <summary>The connection went: what is known of its reactions may no longer be so.</summary>
    internal void Expire() => (wasAsked, isAsked) = (wasAsked || isAsked, false);
    internal void ShowAgain() { if (wasAsked) Show(); }
    /// <summary>The same for the same post: it is not open twice.</summary>
    public string Place => $"{server.Saved.Id:N}/{thread.Id}/{post.Id}";
    /// <summary>The board it is in, and those it belongs to.</summary>
    public (BoardsModel Of, string Path) Board => (server.Boards, thread.Summary.Board);
    internal string? PostId => IsThread ? null : post.Id;
    public ReactionsModel Reactions { get; } = server.Boards.ReactionsOf(thread.Id, post.Id.Length == 0 ? null : post.Id);

    /// <summary>It is on screen: only then are its reactions asked for, each post being a question.</summary>
    public void Show()
    {
        if (isAsked || !server.IsOnline) return;
        isAsked = true;
        server.Ask(new ThreadReactionsCommand(thread.Id, PostId), _ => { });
    }

    private bool May(string act) => server.Boards.MayChange(act, thread.Summary.Board, IsOwn);
    public bool CanEdit => May("edit");
    public bool CanDelete => May("delete");
    /// <summary>The subject goes with the first post.</summary>
    public bool HasSubject => IsThread;
    public string Subject => thread.Subject;
    /// <summary>What there is to change. The places of the files are put back afterwards.</summary>
    public string EditedText => MessageText.WithoutPlaces(post.Text).TrimEnd();

    /// <param name="kept">Of the files that were with it. Null: all of them, and the server is told nothing of it.</param>
    /// <param name="files">Those that come in addition.</param>
    public void Edit(string subject, string text, Action<string?> then, IReadOnlyList<Attachment>? kept = null, DraftFiles? files = null)
    {
        DraftFile[] more = [.. files?.All ?? []];
        string[]? keep = more.Length == 0 && (kept is null || kept.Count == post.Attachments.Count) ? null : [.. (kept ?? post.Attachments).Select(file => file.Id)];
        var places = keep is null ? MessageText.Places(post.Text) : MessageText.Places(post.Text, keep);
        var whole = places.Length > 0 ? $"{text.Trim()}\n\n{places}" : text.Trim();
        var place = thread.Summary.Board;
        server.AskWithCode(new ThreadEditCommand(thread.Id, IsThread ? subject.Trim() : thread.Subject, whole, PostId, keep, DraftFiles.Paths(more)), code =>
        {
            if (code is null) { files?.Sent(more); server.Boards.PostShelf.Load(); }
            then(code is null ? null : server.Boards.WritingProblem(code, place));
        });
    }

    public DraftFiles NewFiles() => server.Boards.NewFiles();
    public NickCompletion NewCompletion() => server.Boards.NewCompletion();
    public bool CanAttach => server.IsOnline && server.May("wired.account.attachment.upload") && AttachProblem is null;
    public string? AttachProblem => server.Boards.AttachProblemOf(thread.Summary.Board);

    public void Delete(Action<string?> then) => server.Ask(new ThreadDeleteCommand(thread.Id, PostId), problem =>
    {
        if (problem is null) { if (IsThread) server.Boards.ThreadShelf.Load(); else server.Boards.PostShelf.Load(); }
        then(problem);
    });

    /// <summary>The first post is the thread itself: who wrote it, and when, is in the list.</summary>
    private bool IsThread => post.Id.Length == 0;
    internal ThreadModel Thread => thread;
    public string Id => post.Id;
    public string Nick => IsThread ? thread.Nick : post.Nick;
    /// <summary>The list does not say that the text of a thread was changed on another server: its text does.</summary>
    private string? From => IsThread ? thread.Summary.Author ?? post.Author : post.Author;
    public string Author => ThreadModel.Signed(server, Nick, IsOwn, From);
    public bool IsFromAfar => From is not null;
    public bool IsOwn => IsThread ? thread.IsOwn : post.Own;
    public Portrait Portrait => new(Nick, server.Icon(post.Icon));
    public DateTimeOffset Time => IsThread ? thread.Started : DateTimeOffset.FromUnixTimeMilliseconds(post.Time);
    public string TimeText => server.ShortTime(Time) + (post.EditTime is null ? "" : " " + server.Texts["Board_Edited"]);
    public string Text => post.Text;
    /// <summary>The places of the files in the text are left out: they are shown under it.</summary>
    public IReadOnlyList<TextBlockPart> Blocks { get; } = MessageText.Mark(Named(server, post), words);
    /// <summary>It names the user, elsewhere than in what it quotes.</summary>
    public bool IsMention => post.Mention == true;
    private static IReadOnlyList<TextBlockPart> Named(ServerModel server, Post post)
    {
        var blocks = MessageText.Blocks(MessageText.WithoutPlaces(post.Text));
        if (post.Mention != true) return blocks;
        var find = server.Naming();
        return [.. blocks.Select(block => block.IsQuote ? block : block with { Pieces = MessageText.Name(block.Pieces, find) })];
    }
    public IReadOnlyList<AttachmentModel> Attachments { get; } = server.Joined(post.Attachments);
    public IReadOnlyList<WebPicture> Web { get; } = WebPicture.In(server, post.Text);
    public bool HasWeb => Web.Count > 0;
    public bool HasAttachments => post.Attachments.Count > 0;
    public override string ToString() => $"{(IsMention ? server.Texts["Line_Mentions"] + " " : "")}{Author}, {TimeText}: {Text}";
}

/// <summary>A post in which something was found.</summary>
public sealed class HitModel(ServerModel server, BoardHit hit)
{
    internal BoardHit Hit => hit;
    public string Subject => hit.Subject.Length > 0 ? hit.Subject : server.Texts["Board_NoSubject"];
    public string Snippet => MessageText.WithoutPlaces(hit.Snippet);
    public string Detail => $"{ThreadModel.Signed(hit.Nick, hit.Author)}, {server.ShortTime(DateTimeOffset.FromUnixTimeMilliseconds(hit.Time))} — {server.Boards.TrailOf(hit.Board)}";
    public override string ToString() => $"{Subject}, {Detail}: {Snippet}";
}

/// <summary>The boards of a server: a board, its threads, the posts of one.</summary>
public sealed partial class BoardsModel : Observable, IComposer
{
    private readonly ServerModel server;
    private readonly Dictionary<string, List<ThreadSummary>> threadsOf = [];
    /// <summary>A list on its way: the former one stays, with its count, until it is whole.</summary>
    private readonly Dictionary<string, List<ThreadSummary>> comingOf = [];
    private readonly List<Post> coming = [];
    private ReadMarks? marks;
    private BoardModel? board;
    private ThreadModel? thread;
    private string reply = "";
    private string? replyProblem;
    private bool isReplying, isReloading;

    internal BoardsModel(ServerModel server)
    {
        this.server = server;
        BoardShelf = new(server, "Board_None", () => server.Ask(new BoardsOpenCommand(), problem => { if (problem is not null) { mustReadBoards = false; BoardShelf!.Failed(problem); } }));
        ThreadShelf = new(server, "Board_NoThread", LoadThreads) { Hides = WhyNoThread };
        PostShelf = new(server, "Board_NoPost", LoadPosts);
        SearchShelf = new(server, "Board_NotFound", LoadSearch) { Hides = () => Hits.Count > 0 || Search is not { } wanted ? null : new(server.Texts.Format("Board_NotFoundFor", wanted)) };
        SendReply = new Command(Reply, () => CanReply && (reply.Trim().Length > 0 || Files!.HasAny) && !isReplying && Files!.IsSettled);
        Files = NewFiles();
        Files.PropertyChanged += (_, _) => SendReply.Refresh();
        Completion = NewCompletion();
    }

    // Naming someone

    public NickCompletion? Completion { get; }
    /// <summary>For a post that is written apart, too: those who write in the thread, the last first, then those who are there.</summary>
    public NickCompletion NewCompletion() => new(server.App.Bridge, server.Texts, () =>
        [.. Posts.Reverse().Where(post => !post.IsOwn).Select(post => post.Nick).Concat(server.Chats.FirstOrDefault(chat => chat.Id == 1)?.People.Where(person => !person.IsSelf && !person.IsHidden).Select(person => person.Nick) ?? []).Where(nick => nick.Length > 0 && nick != server.CurrentNick).Distinct()]);

    /// <summary>The threads with something new that names the user, the post it is in when it is not the first one, and who wrote it. As the Mac, for as long as Wired is open.</summary>
    private readonly Dictionary<string, (string? Post, string Nick, string? Origin)> named = [];
    private bool IsNamed(string thread) => named.TryGetValue(thread, out var by) && !server.Hides(by.Nick, by.Origin);
    /// <summary>In all the boards.</summary>
    public int Mentions { get; private set; }
    public bool HasMentions => Mentions > 0;

    /// <summary>To the one that was answered last.</summary>
    internal void GoToMention()
    {
        if (AllSeen.Where(item => IsNamed(item.Id)).OrderByDescending(TimeOf).FirstOrDefault() is { } next) Show(next.Id, named[next.Id].Post);
    }

    /// <summary>A thread, on one of its posts or on the first: asked for from elsewhere. One that is not known leads to the boards alone.</summary>
    internal void Show(string id, string? post, string? board = null)
    {
        if (Summary(id) is not { } found)
        {
            // A link names its board: the thread is looked for there once its list is read.
            if (board is null || !IsBoard(board)) return;
            if (IsSearching) Find("");
            Open(new HitModel(server, new BoardHit(board, id, "", "", 0, "", post)));
            return;
        }
        if (IsSearching) Find("");
        Open(new HitModel(server, new BoardHit(found.Board, found.Id, found.Subject, found.Nick, found.Time, "", post)));
    }

    // What a card of the chats needs to know, without changing what is on screen

    internal ThreadSummary? Summary(string id) => threadsOf.Values.SelectMany(all => all).FirstOrDefault(item => item.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    internal bool IsBoard(string path) => Boards.Any(item => !item.IsSmart && item.Path == path);
    internal bool KnowsThreadsOf(string board) => threadsOf.ContainsKey(board);
    internal bool KnowsAllThreads => hasAll;
    internal bool IsReadingAll => isAskingAll;

    /// <summary>The threads of one board. <paramref name="then"/> gets null, or the name of the error.</summary>
    internal void AskThreads(string board, Action<string?> then) => server.AskWithCode(new BoardThreadsCommand(board), then);

    public Shelf BoardShelf { get; }
    public Shelf ThreadShelf { get; }
    public Shelf PostShelf { get; }
    public ObservableCollection<BoardModel> Boards { get; } = [];
    public LongList<ThreadModel> Threads { get; } = [];
    public LongList<PostModel> Posts { get; } = [];
    /// <summary>In all the boards, each thread once.</summary>
    public int Unread { get; private set; }
    /// <summary>One's own new thread is in the list: it is brought into view.</summary>
    public event Action<ThreadModel>? OwnThreadShown;
    /// <summary>One's own reply is there: it is brought into view, wherever one was reading.</summary>
    public event Action? OwnReplyShown;

    public BoardModel? SelectedBoard
    {
        get => board;
        set
        {
            // The title of a section holds no thread.
            if (value is { IsShareRoot: true } || !Set(ref board, value)) return;
            smart = value?.Smart;
            SelectedThread = null;
            Threads.Clear();
            ThreadShelf.Expire(forgetsContent: true);
            // What is known shows at once, and is read again behind.
            if (value is { IsSmart: false } && threadsOf.ContainsKey(value.Path)) { ShowThreads(); ThreadShelf.Loaded(Threads.Count > 0); ThreadShelf.Load(); }
            else if (value is not null) ThreadShelf.Shown();
            Changed(nameof(HasBoard));
            Changed(nameof(CanStart));
            SourceChanged();
        }
    }

    public ThreadModel? SelectedThread
    {
        get => thread;
        set
        {
            var former = thread;
            if (!Set(ref thread, value)) return;
            KeepDraft(former);
            Posts.Clear();
            reactions.Clear();
            coming.Clear();
            (isOpening, firstAsked) = (value is not null, null);
            // Chosen by hand, and not because something was found in it.
            if (value is null || !isGoingToPost) postToShow = null;
            GiveDraft(value);
            PostShelf.Expire(forgetsContent: true);
            if (value is not null) PostShelf.Shown();
            Changed(nameof(HasThread));
            Changed(nameof(CanReply));
            Changed(nameof(CanAttach));
            SourceChanged();
        }
    }

    // A reply that was begun waits in its thread, with its files, while one reads another. Not once Wired is closed.

    private readonly Dictionary<string, (string Text, IReadOnlyList<DraftFile> Files)> drafts = [];

    private void KeepDraft(ThreadModel? former)
    {
        var files = Files.Take();
        // Those still being read do not follow to another thread.
        Files.Clear();
        // What is on its way comes back by itself if it is refused.
        if (former is null || isReplying || reply.Trim().Length == 0 && files.Count == 0) return;
        drafts[former.Id] = (reply, files);
    }

    private void GiveDraft(ThreadModel? now)
    {
        (Draft, ReplyProblem) = ("", null);
        if (now is null || !drafts.Remove(now.Id, out var kept)) return;
        Draft = kept.Text;
        if (kept.Files.Count > 0) Files.GiveBack(kept.Files);
    }

    public bool HasBoard => board is not null;
    public bool HasThread => thread is not null;

    /// <summary>The boards are on screen.</summary>
    internal void Look()
    {
        // The servers do not tell everything to everyone: after a while elsewhere, what was read is read again.
        if (hiddenAt is { } since && server.Clock.GetUtcNow() - since >= StaysTrue)
        {
            ThreadShelf.Expire();
            PostShelf.Expire();
        }
        hiddenAt = null;
        Fill();
        server.Notices.Remove(Notices.KeyOf(server, "board"));
        ReadShown();
    }

    private static readonly TimeSpan StaysTrue = TimeSpan.FromSeconds(30);
    private DateTimeOffset? hiddenAt;
    internal void Hidden() => hiddenAt ??= server.Clock.GetUtcNow();

    internal void Fill()
    {
        BoardShelf.Shown();
        if (board is not null) ThreadShelf.Shown();
        if (thread is not null) PostShelf.Shown();
    }

    // Writing

    public bool CanStart => server.IsOnline && board is { IsWritable: true } && server.May("wired.account.board.add_threads");
    public bool CanReply => server.IsOnline && thread is not null && Place is { IsWritable: true } && server.May("wired.account.board.add_posts");
    public Command SendReply { get; }
    public string Draft { get => reply; set { if (!Set(ref reply, value)) return; SendReply.Refresh(); if (From is { IsWritable: false }) SourceChanged(); } }
    public string? ReplyProblem { get => replyProblem; private set { if (Set(ref replyProblem, value)) Changed(nameof(HasReplyProblem)); } }
    public bool HasReplyProblem => replyProblem is not null;

    // As the chats and the private messages, for the field at the bottom.
    public DraftFiles Files { get; }
    internal bool MayAttach => server.May("wired.account.attachment.upload");
    public bool CanAttach => CanReply && MayAttach && AttachProblemOf(Place?.Path) is null;
    /// <summary>To another server, even a word takes its time.</summary>
    public bool IsSending => isReplying && (Files.HasAny || From is not null);
    public void Attach(IEnumerable<string> paths) { if (CanAttach) Files.Add(paths, wrong => ReplyProblem = wrong); }
    string IComposer.Placeholder => server.Texts["Board_Reply"];
    string? IComposer.SendProblem => replyProblem;
    bool IComposer.CanWrite => CanReply;
    Command IComposer.Send => SendReply;

    /// <summary>For a new thread, which is written apart.</summary>
    public DraftFiles NewFiles() => new(server.Texts, server.Thread);
    public bool CanAttachToThread => CanStart && MayAttach && AttachProblemOf(board?.Path) is null;

    /// <param name="part">What was selected in it, or null for the whole.</param>
    public void Quote(PostModel post, string? part = null) => Draft = MessageText.Quoting(string.IsNullOrWhiteSpace(part) ? MessageText.WithoutPlaces(post.Text) : part, post.Nick, post.Time) + Draft;

    public void Start(string subject, string text, DraftFiles files, Action<string?> then)
    {
        if (board is null) { then(server.Reason("board_not_found")); return; }
        DraftFile[] joined = [.. files.All];
        var place = board.Path;
        ownBefore = [.. Threads.Where(item => item.IsOwn).Select(item => item.Id)];
        server.AskWithCode(new ThreadCreateCommand(place, subject.Trim(), text.Trim(), DraftFiles.Paths(joined)), code =>
        {
            if (code is null) { files.Sent(joined); isOwnThreadComing = true; ShowOwnThread(); ThreadShelf.Load(); }
            then(code is null ? null : WritingProblem(code, place));
        });
    }

    private void Reply()
    {
        if (thread is not { } answered) return;
        var place = answered.Summary.Board;
        if (PublishQuestionOf(place, () => { if (thread == answered && SendReply.CanExecute(null)) Reply(); }) is { } question) { PublishAsked?.Invoke(question); return; }
        var text = reply.Trim();
        DraftFile[] joined = [.. Files.All];
        (isReplying, ReplyProblem) = (true, null);
        SendReply.Refresh();
        Changed(nameof(IsSending));
        server.AskWithCode(new ThreadReplyCommand(answered.Id, answered.Subject, text, DraftFiles.Paths(joined)), code =>
        {
            var problem = code is null ? null : WritingProblem(code, place);
            isReplying = false;
            Changed(nameof(IsSending));
            if (thread == answered)
            {
                ReplyProblem = problem;
                // Kept in the field until the server took it: a long text is not written twice.
                if (problem is null) { Draft = Draft.Trim() == text ? "" : Draft.TrimStart().StartsWith(text, StringComparison.Ordinal) ? Draft.TrimStart()[text.Length..].TrimStart() : Draft; Files.Sent(joined); isOwnReplyComing = true; PostShelf.Load(); }
            }
            // One went to read another thread meanwhile.
            else if (problem is null) Files.Sent(joined); else { drafts[answered.Id] = (text, joined); server.Say(problem); }
            SendReply.Refresh();
        });
    }

    private bool isOwnReplyComing, isOwnThreadComing;
    private HashSet<string> ownBefore = [];

    /// <summary>Another server takes it first and tells of it after: until then, the last one is a former one.</summary>
    private void ShowOwnThread()
    {
        if (!isOwnThreadComing || Threads.Where(item => item.IsOwn && !ownBefore.Contains(item.Id)).MaxBy(item => item.Started) is not { } own) return;
        isOwnThreadComing = false;
        OwnThreadShown?.Invoke(own);
    }

    // Searching

    private string? threadToShow, postToShow;

    public string? Search { get; private set; }
    public bool IsSearching => Search is not null;
    public bool CanSearch => server.IsOnline && server.May("wired.account.board.search_boards");
    public IReadOnlyList<HitModel> Hits { get; private set; } = [];
    /// <summary>With those of the people the user does not want to see.</summary>
    private IReadOnlyList<HitModel> found = [];
    public Shelf SearchShelf { get; }

    /// <summary>In all the boards one can read. Without a text, back to their list.</summary>
    public void Find(string text)
    {
        var wanted = text.Trim();
        if (wanted.Length > 0 && !CanSearch) return;
        Search = wanted.Length > 0 ? wanted : null;
        (Hits, found) = ([], []);
        SearchShelf.Expire(forgetsContent: true);
        if (IsSearching) SearchShelf.Shown();
        SearchChanged();
    }

    private void SearchChanged() { foreach (var name in new[] { nameof(Search), nameof(IsSearching), nameof(CanSearch), nameof(Hits) }) Changed(name); }

    private void LoadSearch()
    {
        if (Search is not { } asked) return;
        server.Ask(new BoardsSearchCommand(asked), problem => { if (problem is not null && asked == Search) SearchShelf.Failed(problem); });
    }

    internal void Apply(BoardsFoundEvent e)
    {
        ShowIfSmart(e);
        if (e.Text != Search) return;
        found = [.. e.Hits.Select(hit => new HitModel(server, hit))];
        Hits = [.. found.Where(hit => !IsHidden(hit.Hit))];
        SearchShelf.Loaded(Hits.Count > 0);
        SearchChanged();
    }

    /// <summary>Its thread, among those of its board: these may have to be read first.</summary>
    public void Open(HitModel found)
    {
        if (Boards.FirstOrDefault(item => item.Path == found.Hit.Board) is not { } place) return;
        // Without a number, it is the text the thread begins with.
        (threadToShow, postToShow) = (found.Hit.Thread, found.Hit.Post ?? "");
        Reveal(place);
        // It is open already: only the place changes, and the words.
        if (thread is { } open && open.Id.Equals(found.Hit.Thread, StringComparison.OrdinalIgnoreCase) && PostShelf.IsLoaded)
        {
            threadToShow = null;
            var again = Posts.Select(post => new PostModel(server, post.Raw, open, Search)).ToList();
            Posts.Clear();
            foreach (var post in again) Posts.Add(post);
            ShowOpened();
            return;
        }
        if (board != place) SelectedBoard = place;
        ShowWantedThread();
    }

    /// <summary>A thread was opened, and is there: on the post that was looked for, or, when there is none, on the last.</summary>
    public event Action<PostModel?>? Opened;
    /// <summary>Others answered in the thread on screen.</summary>
    public event Action? Answered;
    private bool isOpening;

    private void ShowOpened()
    {
        var wanted = postToShow is { Length: > 0 } id ? Posts.FirstOrDefault(post => post.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) : postToShow is not null ? Posts.FirstOrDefault() : null;
        (isOpening, postToShow) = (false, null);
        Opened?.Invoke(wanted);
    }

    private void ShowWantedThread()
    {
        if (threadToShow is not { } id || Threads.FirstOrDefault(item => item.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) is not { } item) return;
        threadToShow = null;
        isGoingToPost = true;
        SelectedThread = item;
        isGoingToPost = false;
    }

    private bool isGoingToPost;

    // Making and moving boards, for those who may

    /// <summary>A smart board needs no right: it is on this computer.</summary>
    public bool CanAdd => Boards.Count > 0 || CanCreateBoard;
    public bool CanCreateBoard => server.IsOnline && server.May("wired.account.board.add_boards");
    public bool CanRename => server.IsOnline && server.May("wired.account.board.rename_boards");
    public bool CanMoveBoards => server.IsOnline && server.May("wired.account.board.move_boards");
    public bool CanDelete => server.IsOnline && server.May("wired.account.board.delete_boards");
    public bool CanSeeRights => server.IsOnline && server.May("wired.account.board.get_board_info");
    public bool CanSetRights => server.IsOnline && server.May("wired.account.board.set_board_info");
    public bool CanMoveThreads => server.IsOnline && server.May("wired.account.board.move_threads");

    /// <summary>Those everyone reads and writes in: what most boards are.</summary>
    public static Rights UsualRights(string owner) => new(owner, true, true, "", false, false, true, true);
    public Rights NewRights => UsualRights(server.UsedLogin);
    private static string Within(string parent, string name) => parent.Length == 0 ? name.Trim() : $"{parent}/{name.Trim()}";

    /// <summary>Null, or what is wrong with the name of a board.</summary>
    public string? Problem(string name) => name.Trim().Length == 0 ? server.Texts["File_NameEmpty"] : name.Contains('/', StringComparison.Ordinal) || name.Any(char.IsControl) ? server.Texts["File_NameWrong"] : null;

    public void Create(string parent, string name, Rights rights, Action<string?> then) => server.Ask(new BoardCreateCommand(Within(parent, name), rights), then);

    public void Rename(BoardModel item, string name, Action<string?> then)
    {
        // Those of another server follow by themselves. Under its usual name, it keeps the language of each user.
        if (item.IsShared) { if (name.Trim() == item.Name) then(null); else server.Ask(new BoardRenameCommand(item.Path, name.Trim()), then); return; }
        Displace(item, Within(item.Parent, name), (from, to) => new BoardRenameCommand(from, to), then);
    }

    /// <summary>The servers know boards by their whole path, one by one: those inside have to be moved too, after the one that holds them.</summary>
    private void Displace(BoardModel item, string to, Func<string, string, BridgeCommand> make, Action<string?> then)
    {
        var left = new Queue<string>(Boards.Select(other => other.Path).Where(path => path == item.Path || path.StartsWith(item.Path + "/", StringComparison.Ordinal)).OrderBy(path => path, StringComparer.Ordinal));
        void Next(string? problem)
        {
            if (problem is null && left.TryDequeue(out var path)) server.Ask(make(path, to + path[item.Path.Length..]), Next); else then(problem);
        }
        Next(null);
    }

    /// <summary>A board does not go in itself, nor in one of its own.</summary>
    public IEnumerable<string> PlacesFor(BoardModel item) => item.IsShared ? [] : OwnBoards.Where(path => path != item.Path && path != item.Parent && !path.StartsWith(item.Path + "/", StringComparison.Ordinal)).Prepend("").Where(path => path != item.Parent);
    public void Move(BoardModel item, string parent, Action<string?> then) => Displace(item, Within(parent, item.Name), (from, to) => new BoardMoveCommand(from, to), then);
    public void Delete(BoardModel item, Action<string?> then) => server.Ask(new BoardDeleteCommand(item.Path), then);
    public void Move(ThreadModel item, string place, Action<string?> then) => server.Ask(new ThreadMoveCommand(item.Id, place), then);

    // A whole thread, from the list

    private bool May(string act, ThreadModel item) => MayChange(act, item.Summary.Board, item.IsOwn);
    public bool CanEditThread(ThreadModel item) => May("edit", item);
    public bool CanDeleteThread(ThreadModel item) => May("delete", item);

    public void Delete(ThreadModel item, Action<string?> then) => server.Ask(new ThreadDeleteCommand(item.Id), problem =>
    {
        if (problem is null) ThreadShelf.Load();
        then(problem);
    });

    private Action<PostModel>? firstAsked;

    /// <summary>Its first post, which holds its text: the thread is opened for that.</summary>
    public void WithFirstPost(ThreadModel item, Action<PostModel> then)
    {
        if (thread == item && PostShelf.IsLoaded && Posts.Count > 0) { then(Posts[0]); return; }
        SelectedThread = item;
        firstAsked = then;
    }

    private (string Path, Action<Rights?, string?> Then)? rightsAsked;

    public void ReadRights(BoardModel item, Action<Rights?, string?> then)
    {
        rightsAsked = (item.Path, then);
        server.Ask(new BoardRightsCommand(item.Path), problem =>
        {
            if (rightsAsked is not { } asked || asked.Path != item.Path) return;
            rightsAsked = null;
            asked.Then(null, problem ?? server.Reason("invalid_answer"));
        });
    }

    internal void Apply(BoardRightsEvent e)
    {
        if (rightsAsked is not { } asked || asked.Path != e.Path) return;
        rightsAsked = null;
        asked.Then(e.Rights, null);
    }

    public void SetRights(BoardModel item, Rights rights, Action<string?> then) => server.Ask(new BoardSetRightsCommand(item.Path, rights), then);

    // The order of the threads

    public ThreadOrder Order
    {
        get => server.App.Preferences.ThreadOrder;
        set
        {
            if (value == Order) return;
            server.App.Preferences = server.App.Preferences with { ThreadOrder = value };
            Changed(nameof(Order));
            ShowThreads();
        }
    }

    public bool IsOrderReversed
    {
        get => server.App.Preferences.IsThreadOrderReversed;
        set
        {
            if (value == IsOrderReversed) return;
            server.App.Preferences = server.App.Preferences with { IsThreadOrderReversed = value };
            Changed(nameof(IsOrderReversed));
            ShowThreads();
        }
    }

    private IEnumerable<ThreadSummary> InOrder(IEnumerable<ThreadSummary> threads) => IsOrderReversed ? Sorted(threads).Reverse() : Sorted(threads);

    private IEnumerable<ThreadSummary> Sorted(IEnumerable<ThreadSummary> threads) => Order switch
    {
        ThreadOrder.Nick => threads.OrderBy(item => item.Nick, StringComparer.CurrentCultureIgnoreCase).ThenByDescending(TimeOf),
        ThreadOrder.Unread => threads.OrderByDescending(IsUnread).ThenByDescending(TimeOf),
        ThreadOrder.Newest => threads.OrderByDescending(item => item.Time),
        ThreadOrder.Subject => threads.OrderBy(item => item.Subject, StringComparer.CurrentCultureIgnoreCase),
        ThreadOrder.MostAnswered => threads.OrderByDescending(item => item.Replies).ThenByDescending(item => Math.Max(item.Time, item.LastReplyTime ?? 0)),
        _ => threads.OrderByDescending(item => Math.Max(item.Time, item.LastReplyTime ?? 0)),
    };

    // Reactions. A post read again is made anew: what is known of it stays.

    private readonly Dictionary<string, ReactionsModel> reactions = [];
    private static string KeyOf(string thread, string? post) => $"{thread}/{post}".ToUpperInvariant();

    internal ReactionsModel ReactionsOf(string thread, string? post)
    {
        var key = KeyOf(thread, post);
        if (reactions.TryGetValue(key, out var known)) return known;
        // Where another server lets nobody write, they can be seen and not added to.
        var place = this.thread is { } open && open.Id == thread ? open.Summary.Board : "";
        var made = new ReactionsModel(server.Texts, () => SharedBoard(place) is not { IsWritable: false } && server.IsOnline && server.May("wired.account.board.add_reactions"),
            (emoji, _, then) => server.Ask(new ThreadReactCommand(thread, emoji, post), then)) { Hides = server.HidesNamed };
        made.Refused += server.Say;
        return reactions[key] = made;
    }

    internal void Apply(ThreadReactionsEvent e) { if (reactions.TryGetValue(KeyOf(e.Thread, e.Post), out var known)) known.Apply(e.Reactions); if (e.Post is null) TellEmojis(e.Thread, _ => [.. e.Reactions.Select(reaction => reaction.Emoji)]); }

    private void TellEmojis(string id, Func<IReadOnlyList<string>, IReadOnlyList<string>> change)
    {
        foreach (var known in threadsOf.Values)
        {
            if (known.FindIndex(item => item.Id == id) is not (>= 0 and var at)) continue;
            known[at] = known[at] with { Emojis = change(known[at].Emojis ?? []) };
            if (Threads.FirstOrDefault(item => item.Id == id) is { } shown) shown.Summary = known[at];
            return;
        }
    }
    internal void Apply(ThreadReactionChangedEvent e)
    {
        if (reactions.TryGetValue(KeyOf(e.Thread, e.Post), out var known)) known.Change(e.Emoji, e.Count, e.Added, e.Nick, isMine: false);
        if (e.Post is null) TellEmojis(e.Thread, all => e.Count == 0 ? [.. all.Where(emoji => emoji != e.Emoji)] : all.Contains(e.Emoji) ? all : [.. all, e.Emoji]);
        if (!e.Added || e.Nick.Length == 0 || e.Nick == server.CurrentNick || server.HidesNamed(e.Nick) || Summary(e.Thread) is { } hidden && IsHidden(hidden)) return;
        // News, as on the Mac, unless one is looking at it.
        if (!(server.IsShowingBoards && thread?.Id == e.Thread) && threadsOf.Values.SelectMany(all => all).FirstOrDefault(item => item.Id == e.Thread) is { } answered && !IsUnread(answered))
        {
            Marks().Threads[e.Thread] = UnreadByHand;
            KeepMarks();
            if (Threads.FirstOrDefault(item => item.Id == e.Thread) is { } listed) listed.IsUnread = true;
            CountUnread(answered.Board);
        }
        var subject = threadsOf.Values.SelectMany(all => all).FirstOrDefault(item => item.Id == e.Thread)?.Subject ?? "";
        var text = server.Texts.Format("Told_PostReacted", e.Nick, e.Emoji, subject.Length > 0 ? subject : server.Texts["Board_NoSubject"]);
        server.Happened(Happening.PostReacted, "board", server.Name, text, text, by: (0, e.Nick));
    }

    // Read or not, by the user's own decision

    public void MarkAllRead()
    {
        // Kept once, however many there are.
        foreach (var known in AllSeen.ToList()) if (IsUnread(known)) Mark(known, isKept: false);
        KeepMarks();
        foreach (var item in Threads) item.IsUnread = false;
        CountUnread();
    }

    private IEnumerable<ThreadSummary> In(BoardModel place) => place.Smart is { } made ? Known(made) : threadsOf.Where(entry => entry.Key == place.Path || entry.Key.StartsWith(place.Path + "/", StringComparison.Ordinal)).SelectMany(entry => Seen(entry.Value));
    public bool HasUnreadIn(BoardModel place) => In(place).Any(IsUnread);
    public bool HasReadIn(BoardModel place) => In(place).Any(item => !IsUnread(item));

    /// <summary>A board, with those inside it; or what a smart one gathers.</summary>
    public void SetUnread(BoardModel place, bool isUnread)
    {
        foreach (var known in In(place).ToList()) if (IsUnread(known) != isUnread) { if (isUnread) Marks().Threads[known.Id] = UnreadByHand; else Mark(known, isKept: false); }
        KeepMarks();
        foreach (var item in Threads) item.IsUnread = IsUnread(item.Summary);
        CountUnread();
    }

    public void SetUnread(ThreadModel item, bool isUnread)
    {
        if (isUnread) { Marks().Threads[item.Id] = UnreadByHand; KeepMarks(); }
        else Mark(item.Summary);
        item.IsUnread = isUnread && IsUnread(item.Summary);
        CountUnread();
    }

    private ThreadSummary? ThreadOf(HitModel hit) => threadsOf.Values.SelectMany(all => all).FirstOrDefault(item => item.Id.Equals(hit.Hit.Thread, StringComparison.OrdinalIgnoreCase));
    /// <summary>Null when its thread is not known here.</summary>
    public bool? IsHitUnread(HitModel hit) => ThreadOf(hit) is { } found ? IsUnread(found) : null;
    public void SetUnread(HitModel hit, bool isUnread) { if (ThreadOf(hit) is { } found) SetUnread(Threads.FirstOrDefault(item => item.Id == found.Id) ?? new ThreadModel(server, found), isUnread); }

    // Asking

    private void LoadThreads()
    {
        if (smart is not null) { LoadSmart(smart); return; }
        if (board is not { } asked) return;
        server.Ask(new BoardThreadsCommand(asked.Path), problem => { if (problem is not null && board == asked) ThreadShelf.Failed(problem); });
    }

    private void LoadPosts()
    {
        if (thread is not { } asked) return;
        server.AskWithCode(new ThreadOpenCommand(asked.Id), code =>
        {
            if (code is null || thread != asked) return;
            PostShelf.Failed(code == "link_unreachable" && SharedBoard(asked.Summary.Board) is { } from ? server.Texts.Format("Linked_Away", from.Origin!) : server.Reason(code));
        });
    }

    // What the bridge tells

    // Everything is asked for as soon as one is connected, on each server: what is not read is told before a board is opened.

    /// <summary>The threads of all the boards are known, and the server tells of what changes.</summary>
    private bool hasAll;
    private bool isAskingAll;
    private readonly HashSet<string> asked = [];

    internal void Begin()
    {
        if (server.May("wired.account.board.read_boards") && BoardShelf is { IsLoaded: false, IsLoading: false }) BoardShelf.Load();
    }

    private void AskAll()
    {
        if (isAskingAll) return;
        (isAskingAll, told, askedFor) = (true, [], [.. Boards.Select(item => item.Path)]);
        server.Ask(new ThreadsAllCommand(), problem =>
        {
            var spoken = told;
            (isAskingAll, told) = (false, null);
            // A board nobody spoke of is empty, whatever was in it before.
            if (problem is null) { foreach (var path in threadsOf.Keys.Where(path => spoken?.Contains(path) == false).ToList()) threadsOf[path] = []; HaveAll(); return; }
            if (server.IsOnline) AskEach(new(Boards.Select(item => item.Path)), HaveAll);
        });
    }

    /// <summary>For a server that does not know the other way.</summary>
    private void AskEach(Queue<string> left, Action then)
    {
        if (!server.IsOnline) return;
        if (left.TryDequeue(out var path)) AskOne(path, () => AskEach(left, then)); else then();
    }

    private void AskOne(string path, Action? then = null)
    {
        if (!asked.Add(path)) { then?.Invoke(); return; }
        server.Ask(new BoardThreadsCommand(path), _ => { asked.Remove(path); then?.Invoke(); });
    }

    private void HaveAll()
    {
        hasAll = true;
        // A board nobody spoke of is empty.
        foreach (var item in Boards) threadsOf.TryAdd(item.Path, []);
        CountUnread();
        LookForLastAnswers();
        server.Sharing.Again();
        if (smart is not null && beingRead is null) ShowSmart(isOver: true);
    }

    internal void Apply(BoardsEvent e)
    {
        Boards.Clear();
        foreach (var found in e.Boards.Where(found => found.Readable).OrderBy(found => found.Origin is not null).ThenBy(found => found.Path, StringComparer.CurrentCultureIgnoreCase)) Boards.Add(new(server, found));
        KeepShared();
        foreach (var path in threadsOf.Keys.Except(Boards.Select(found => found.Path)).ToList()) threadsOf.Remove(path);
        BoardShelf.Loaded(Boards.Count > 0);
        ListAgain();
        CountUnread();
        Refresh();
        ReadThreads();
        server.Sharing.Again();
        if (!mustReadBoards) return;
        mustReadBoards = false;
        BoardShelf.Load();
    }

    internal void Apply(ThreadsEvent e)
    {
        told?.Add(e.Board);
        if (e.First) comingOf[e.Board] = [];
        // The end of a list that another answer has replaced meanwhile: what is known is whole already.
        if (comingOf.TryGetValue(e.Board, out var coming)) coming.AddRange(e.Threads);
        if (e.Last && comingOf.Remove(e.Board, out var whole)) { threadsOf[e.Board] = whole; server.Sharing.Again(); }
        ShowIfSmart(e);
        if (e.Last) CountUnread(e.Board);
        if (smart is not null || board?.Path != e.Board) return;
        if (!e.Last) { ThreadShelf.Loaded(Threads.Count > 0 || coming is { Count: > 0 }, isOver: false); return; }
        ShowThreads();
        ShowWantedThread();
        threadToShow = null;
        ThreadShelf.Loaded(Threads.Count > 0);
        ShowOwnThread();
    }

    /// <summary>Those that stay are the same ones, in their place: neither the choice nor the place in the list is lost.</summary>
    private void ShowThreads()
    {
        if (Known() is not { } known) return;
        var chosen = thread;
        var former = new Dictionary<string, ThreadModel>(StringComparer.Ordinal);
        foreach (var item in Threads) former[item.Id] = item;
        if (chosen is not null) former[chosen.Id] = chosen;
        var made = InOrder(known).Select(found =>
        {
            if (!former.TryGetValue(found.Id, out var item)) return new ThreadModel(server, found);
            if (item.Summary != found) item.Summary = found;
            return item;
        }).ToList();
        foreach (var item in made) (item.IsUnread, item.HasMention) = (IsUnread(item.Summary), IsNamed(item.Id));
        Arrange(made);
        if (chosen is not null && !made.Contains(chosen)) SelectedThread = null;
        else if (chosen is not null) Changed(nameof(SelectedThread));
    }

    /// <summary>A few that come or go do so one by one. More, or another order, and the list is made anew.</summary>
    private void Arrange(List<ThreadModel> made)
    {
        var (wanted, there) = (made.ToHashSet(), Threads.ToHashSet());
        var (gone, come) = (Threads.Count(item => !wanted.Contains(item)), made.Count(item => !there.Contains(item)));
        if (gone + come > 40 || !Threads.Where(wanted.Contains).SequenceEqual(made.Where(there.Contains))) { Threads.Replace(made); return; }
        for (var at = Threads.Count - 1; at >= 0 && gone > 0; at--) if (!wanted.Contains(Threads[at])) { Threads.RemoveAt(at); gone--; }
        for (var at = 0; at < made.Count && come > 0; at++) if (at >= Threads.Count || Threads[at] != made[at]) { Threads.Insert(at, made[at]); come--; }
    }

    /// <summary>One thread changed: the others do not move, nor the place where one is in the list.</summary>
    private void ShowThread(string id)
    {
        if (Known() is not { } known) return;
        var at = -1;
        for (var index = 0; index < Threads.Count && at < 0; index++) if (Threads[index].Id == id) at = index;
        var now = known.Find(one => one.Id == id);
        // In a smart board, one more may fit now.
        if (at < 0) { if (smart is not null && now is not null) ShowThreads(); return; }
        var item = Threads[at];
        if (now is null)
        {
            Threads.RemoveAt(at);
            if (thread == item) SelectedThread = null;
            return;
        }
        item.Summary = now;
        item.IsUnread = IsUnread(now);
        if (thread is not null) Changed(nameof(SelectedThread));
        // Only the usual order depends on what was just said.
        if (Order != ThreadOrder.LastAnswer) return;
        if (IsOrderReversed) { ShowThreads(); return; }
        // The last to be answered first.
        var to = 0;
        while (to < at && Threads[to].LastTime > item.LastTime) to++;
        if (to >= at) return;
        Threads.Move(at, to);
        if (thread is not null) Changed(nameof(SelectedThread));
    }

    internal void Apply(ThreadPostsEvent e)
    {
        KeepAnswers(e);
        if (thread is null || thread.Id != e.Thread) return;
        if (e.First) coming.Clear();
        coming.AddRange(e.Posts);
        // The first ones show at once; read again, the page changes when all is there.
        if (!e.Last && (Posts.Count > 0 && !e.First || isReloading)) { isReloading = true; return; }
        if (!e.Last) { foreach (var post in e.Posts.Where(post => !IsHidden(post))) Posts.Add(new(server, post, thread, Search)); PostShelf.Loaded(true, isOver: false); return; }
        isReloading = false;
        // Those already shown stay in place: only what changed moves the page.
        var shown = Posts.DistinctBy(post => post.Id).ToDictionary(post => post.Id);
        var before = Posts.Count;
        whole = [.. coming.DistinctBy(post => post.Id)];
        Posts.Become([.. whole.Where(post => !IsHidden(post)).Select(post => shown.TryGetValue(post.Id, out var known) && known.IsSame(post, Search) ? known : new PostModel(server, post, thread, Search))]);
        coming.Clear();
        foreach (var post in Posts) post.ShowAgain();
        PostShelf.Loaded(Posts.Count > 0);
        ReadShown();
        if (firstAsked is { } asked && Posts.Count > 0) { firstAsked = null; asked(Posts[0]); }
        if (isOpening) { isOwnReplyComing = false; ShowOpened(); return; }
        if (!isOwnReplyComing) { if (Posts.Count > before) Answered?.Invoke(); return; }
        isOwnReplyComing = false;
        OwnReplyShown?.Invoke();
    }

    internal void Apply(ThreadChangedEvent e)
    {
        // Someone of the same name on another server is someone else.
        var isOwn = e.Own ?? (e.Author is null && e.Nick == server.CurrentNick);
        ThreadSummary? moved = null;
        string? retitled = null;
        var isKnown = false;
        foreach (var (path, known) in threadsOf)
        {
            var index = known.FindIndex(found => found.Id == e.Thread);
            if (index < 0) continue;
            isKnown = true;
            var former = known[index];
            if (e.Change is "deleted") known.RemoveAt(index);
            else if (e.Change is "moved" && e.Board is not null && e.Board != path) { moved = known[index] with { Board = e.Board }; known.RemoveAt(index); }
            else
            {
                // A server tells of a post that was changed as of a new one, but counts no more replies.
                if (e.Change == "replied" && e.Replies == known[index].Replies) e = e with { Change = "changed" };
                // Fewer: one was deleted. What was the last is the one before it, or none; nothing of it is news.
                if (e.Replies < known[index].Replies)
                {
                    e = e with { Change = "changed" };
                    var wasRead = !IsUnread(known[index]);
                    known[index] = known[index] with { LastReply = null, LastReplyTime = null };
                    if (wasRead) Mark(known[index] with { Replies = e.Replies ?? 0, LastReply = e.LastReply, LastReplyTime = e.LastReplyTime });
                }
                // The other server changed it, and only the list says whose words they are now.
                if (IsShared(path) && e.Subject is not null && e.Subject != former.Subject) retitled = path;
                known[index] = known[index] with
                {
                    Subject = e.Subject ?? known[index].Subject, Replies = e.Replies ?? known[index].Replies, LastReply = e.LastReply ?? (e.Change == "replied" ? $"{e.Replies} at {server.Clock.GetUtcNow().ToUnixTimeMilliseconds()}" : known[index].LastReply),
                    LastReplyTime = e.LastReplyTime ?? (e.Change == "replied" ? server.Clock.GetUtcNow().ToUnixTimeMilliseconds() : known[index].LastReplyTime),
                };
                if (e.Change == "replied") KeepAnswer(known[index], former, e.Nick, e.Author, isOwn);
                // What one wrote oneself, here or elsewhere, is not news.
                if (e.Change == "replied" && isOwn) Mark(known[index]);
            }
            CountUnread(path);
            break;
        }
        // A new one, or one that comes from another board: the counts are right without opening it.
        if ((moved ?? (isKnown ? null : e.Summary)) is { } come && threadsOf.TryGetValue(come.Board, out var place))
        {
            place.Add(come);
            CountUnread(come.Board);
            if (smart is { } made) { if (made.Holds(come.Board)) { ShowThreads(); if (ThreadShelf.IsLoaded) ThreadShelf.Loaded(Threads.Count > 0); } } else if (board?.Path == come.Board) { ShowThreads(); ThreadShelf.Loaded(Threads.Count > 0); ShowOwnThread(); }
        }
        // Of one that is not known, the whole board tells.
        else if (!isKnown && e.Change is not "deleted" && e.Board is { } unknown && Boards.Any(item => item.Path == unknown)) AskOne(unknown);
        if (retitled is not null) AskOne(retitled);
        ShowThread(e.Thread);
        // On screen, it is read. One's own words name nobody.
        if (e is { Mention: true, Change: "added" or "replied" } && !isOwn && !(server.IsShowingBoards && thread?.Id == e.Thread))
        {
            named[e.Thread] = (e.Post, e.Nick ?? "", e.Author);
            CountUnread(e.Board);
        }
        SearchAgainSoon();
        if (thread?.Id == e.Thread && e.Change is "replied" or "changed")
        {
            // Of another server, a reaction is told as a change of the thread, without saying which.
            if (thread is { } open && IsShared(open.Summary.Board)) foreach (var post in Posts) post.Expire();
            PostShelf.Load();
        }
        // The threads of a board that has just come are not news.
        if (!isOwn && (e.Author is null || isKnown || e.Summary is { } fresh && threadsOf.ContainsKey(fresh.Board))) Announce(e);
    }

    /// <summary>For those who wish it. What one wrote oneself, and what is on screen, is not news.</summary>
    private void Announce(ThreadChangedEvent e)
    {
        if (e.Change is not ("added" or "replied") || e.Nick is not { Length: > 0 } plain || e.Author is null && plain == server.CurrentNick) return;
        if (server.Hides(plain, e.Author) || Summary(e.Thread) is { } known && IsHidden(known)) return;
        var nick = ThreadModel.Signed(plain, e.Author);
        var about = e.Subject is { Length: > 0 } subject ? subject : server.Texts["Board_NoSubject"];
        if (e.Mention == true)
        {
            // The thread is under the eyes: nothing to tell.
            if (server.IsShowingBoards && thread?.Id == e.Thread) return;
            var told = server.App.Preferences.Told;
            if (told.InChat.Contains(Happening.MentionedOnBoard) && server.Chats.FirstOrDefault(chat => chat.Id == 1) is { } main) main.Transcript.Notice(server.Texts.Format("Told_MentionedOnBoard", nick, about), 0, e.Author is null ? plain : null);
            if (told.Notified.Contains(Happening.MentionedOnBoard))
            {
                var key = Notices.KeyOf(server, "post", e.Thread);
                server.Notices.Add([Happening.MentionedOnBoard, Happening.Posted], key, server.Texts.Format("Notice_Mentioned", nick), e.Text is { Length: > 0 } text ? text : about, $"{key}/{e.Post}", $"{about} · {server.Name}", showsInFront: true);
                return;
            }
        }
        server.Happened(Happening.Posted, "board", $"{nick} — {server.Name}", about, server.Texts.Format("Told_Posted", nick, about), by: (0, e.Author is null ? plain : ""));
    }

    internal void ConnectionLost()
    {
        // What was read stays on screen, and is asked for again with the next connection.
        BoardShelf.Expire();
        ThreadShelf.Expire();
        rightsAsked?.Then(null, server.Reason("not_connected"));
        rightsAsked = null;
        sharesAsked?.Then(null, server.Reason("not_connected"));
        sharesAsked = null;
        (hasAll, isAskingAll, mustReadBoards, told) = (false, false, false, null);
        branches.Clear();
        writings++;
        askedAt.Clear();
        asked.Clear();
        comingOf.Clear();
        answers.Clear();
        comingAnswers.Clear();
        PostShelf.Expire();
        SearchShelf.Expire();
        coming.Clear();
        foreach (var post in Posts) post.Expire();
        (isReloading, isReplying) = (false, false);
        toRead.Clear();
        beingRead = null;
        Refresh();
    }

    internal void Refresh()
    {
        foreach (var name in new[] { nameof(CanStart), nameof(CanAdd), nameof(CanReply), nameof(CanAttach), nameof(Unread) }) Changed(name);
        SourceChanged();
        foreach (var model in reactions.Values) model.Refresh();
        foreach (var name in new[] { nameof(CanSearch), nameof(CanCreateBoard), nameof(CanMoveThreads) }) Changed(name);
        foreach (var item in Boards) item.HasActions = item.IsShareRoot && (CanRenameBoard(item) || CanSeeRightsOf(item) || CanDeleteBoard(item));
        SendReply.Refresh();
    }

    // What was read

    private ReadMarks Marks()
    {
        if (marks is not null) return marks;
        // As on the Mac: where one comes for the first time, everything is to be read.
        marks = server.History.Marks(server.Saved.Id) ?? new(0, []);
        return marks = marks with { Last = marks.Last ?? [] };
    }

    internal void KeepMarks() => server.History.SaveMarks(server.Saved.Id, Marks());

    /// <summary>Kept unread by the user, however old it is.</summary>
    private const long UnreadByHand = -1;

    private static string LastOf(ThreadSummary summary) => summary.LastReply ?? summary.Id;
    private static long TimeOf(ThreadSummary summary) => Math.Max(summary.Time, summary.LastReplyTime ?? 0);

    /// <summary>
    /// The rule of the Mac: read when its last reply is. By its number, not by its time: two can be of the same second,
    /// and this computer may not have the time of the server. An earlier one than what was read means that the last was deleted.
    /// </summary>
    private bool IsUnread(ThreadSummary summary)
    {
        summary = AsSeen(summary);
        var all = Marks();
        if (!all.Threads.TryGetValue(summary.Id, out var read)) return !(summary.Own && summary.Replies == 0) && TimeOf(summary) > all.Since;
        if (read == UnreadByHand) return true;
        if (summary.Own && summary.Replies == 0) return false;
        // Without the number, the mark is of a version that only kept the time.
        if (!all.Last!.TryGetValue(summary.Id, out var last)) return TimeOf(summary) > Math.Max(read, all.Since);
        return last != LastOf(summary) && TimeOf(summary) >= read;
    }

    private void Mark(ThreadSummary summary, bool isKept = true)
    {
        // What is hidden was not read.
        summary = AsSeen(summary);
        var all = Marks();
        if (all.Last!.TryGetValue(summary.Id, out var last) && last == LastOf(summary) && all.Threads.GetValueOrDefault(summary.Id) == TimeOf(summary)) return;
        (all.Threads[summary.Id], all.Last[summary.Id]) = (TimeOf(summary), LastOf(summary));
        // Forgotten, they would be new again: only when there are very many, and the oldest first.
        if (all.Threads.Count > 50_000)
            foreach (var old in all.Threads.Where(entry => entry.Value != UnreadByHand).OrderBy(entry => entry.Value).Take(5_000).Select(entry => entry.Key).ToList()) { all.Threads.Remove(old); all.Last.Remove(old); }
        if (isKept) KeepMarks();
    }

    internal void ReadShown()
    {
        if (thread is null || !PostShelf.IsLoaded || !server.IsShowingBoards) return;
        server.Notices.Remove(Notices.KeyOf(server, "post", thread.Id));
        Mark(thread.Summary);
        thread.IsUnread = false;
        CountUnread(thread.Summary.Board);
    }

    // How many are not read, by board. A board counts those of the boards inside it too, as on the Mac.

    private readonly Dictionary<string, int> unreadIn = [];

    /// <param name="path">The board that changed, or all of them.</param>
    private void CountUnread(string? path = null)
    {
        if (path is null) unreadIn.Clear();
        foreach (var (of, known) in path is null ? threadsOf.AsEnumerable() : threadsOf.Where(entry => entry.Key == path)) unreadIn[of] = Seen(known).Count(IsUnread);
        var totals = new Dictionary<string, int>();
        foreach (var (of, count) in unreadIn.Where(entry => entry.Value > 0))
            for (var place = of; place.Length > 0; place = place.LastIndexOf('/') is > 0 and var end ? place[..end] : "") totals[place] = totals.GetValueOrDefault(place) + count;
        foreach (var item in Boards) item.Unread = totals.GetValueOrDefault(item.Path);
        CountMentions();
        // Of a smart board that looks for words, once it was opened: the server alone knows which ones they are in.
        if (hasAll || smart is not null) foreach (var item in Listed) if (item.Smart is { } made && (made == smart || hasAll && (made.Words.Length == 0 || foundIn.ContainsKey(made.Words)))) item.Unread = Known(made).Count(IsUnread);
        Unread = unreadIn.Values.Sum();
        Changed(nameof(Unread));
        server.UnreadChanged();
    }

    /// <summary>Read, a thread names the user no more.</summary>
    private void CountMentions()
    {
        List<ThreadSummary> known = named.Count == 0 ? [] : [.. AllSeen.Where(item => IsNamed(item.Id))];
        foreach (var item in known.Where(item => !IsUnread(item))) named.Remove(item.Id);
        known.RemoveAll(item => !named.ContainsKey(item.Id));
        foreach (var item in Boards) item.Mentions = known.Count(one => one.Board == item.Path || one.Board.StartsWith(item.Path + "/", StringComparison.Ordinal));
        foreach (var item in Threads) item.HasMention = IsNamed(item.Id);
        Mentions = known.Count;
        foreach (var name in new[] { nameof(Mentions), nameof(HasMentions) }) Changed(name);
    }
}
