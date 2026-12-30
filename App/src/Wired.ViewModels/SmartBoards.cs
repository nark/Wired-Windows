using System.Collections.ObjectModel;
using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>A board made of the threads that fit, wherever they are. The same ones for all the servers, as on the Mac.</summary>
/// <param name="Board">Empty for all of them. Those inside count too.</param>
/// <param name="Words">In the subject or in any post: the server looks for them, so that nothing has to be fetched.</param>
/// <param name="Nick">Who began the thread.</param>
public sealed record SmartBoard(string Id, string Name, string Board = "", string Subject = "", string Words = "", string Nick = "", bool UnreadOnly = false)
{
    /// <summary>In words, for who made it and forgot what it leaves out.</summary>
    public string Describe(ITexts texts, bool withUnread = true)
    {
        List<string> parts = [];
        if (Words.Length > 0) parts.Add(texts.Format("SmartBoard_SaysWords", Words));
        if (Subject.Length > 0) parts.Add(texts.Format("SmartBoard_SaysSubject", Subject));
        if (Nick.Length > 0) parts.Add(texts.Format("SmartBoard_SaysNick", Nick));
        if (Board.Length > 0) parts.Add(texts.Format("SmartBoard_SaysBoard", Board));
        if (UnreadOnly && withUnread) parts.Add(texts["SmartBoard_SaysUnread"]);
        return string.Join(" · ", parts);
    }

    internal bool Holds(string board) => Board.Length == 0 || board == Board || board.StartsWith(Board + "/", StringComparison.Ordinal);
    internal bool Fits(ThreadSummary thread) => Has(thread.Subject, Subject) && Has(thread.Nick, Nick);
    /// <summary>All the words, in any order, as the servers look for them.</summary>
    internal bool IsInSubject(ThreadSummary thread) => Words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).All(word => Has(thread.Subject, word));
    private static bool Has(string text, string part) => part.Length == 0 || text.Contains(part, StringComparison.CurrentCultureIgnoreCase);
}

public sealed partial class BoardsModel
{
    /// <summary>What the list shows: the smart boards, then the real ones.</summary>
    public LongList<BoardModel> Listed { get; } = [];

    private SmartBoard? smart;
    /// <summary>The boards whose threads are still to be asked for, one after the other.</summary>
    private readonly Queue<string> toRead = [];
    private string? beingRead;
    /// <summary>The threads in which this server found each text. None as long as it has not answered.</summary>
    private readonly Dictionary<string, HashSet<string>> foundIn = [];

    public void Keep(SmartBoard wanted)
    {
        wanted = wanted with { Words = wanted.Words.Trim(), Subject = wanted.Subject.Trim(), Nick = wanted.Nick.Trim() };
        var all = server.App.Preferences.SmartBoards;
        Save(all.Any(known => known.Id == wanted.Id) ? [.. all.Select(known => known.Id == wanted.Id ? wanted : known)] : [.. all, wanted]);
        SelectedBoard = Listed.FirstOrDefault(item => item.Smart?.Id == wanted.Id) ?? SelectedBoard;
    }

    /// <summary>One takes the place of another, which goes down.</summary>
    public void Put(SmartBoard moved, SmartBoard before)
    {
        var all = server.App.Preferences.SmartBoards.ToList();
        if (moved.Id == before.Id || all.FindIndex(known => known.Id == moved.Id) is not (>= 0 and var from) || all.FindIndex(known => known.Id == before.Id) is not (>= 0 and var to)) return;
        var one = all[from];
        all.RemoveAt(from);
        all.Insert(to, one);
        Save(all);
    }

    public void Remove(SmartBoard unwanted) => Save([.. server.App.Preferences.SmartBoards.Where(known => known.Id != unwanted.Id)]);

    private void Save(IReadOnlyList<SmartBoard> all) => server.App.Preferences = server.App.Preferences with { SmartBoards = all };

    private IReadOnlyList<BoardModel> smartOnes = [];

    /// <summary>Those inside a folded one are out of sight.</summary>
    private void ShowListed()
    {
        var start = $"{server.Saved.Id:N}/";
        var folded = server.App.Preferences.FoldedBoards.Where(path => path.StartsWith(start, StringComparison.Ordinal)).Select(path => path[start.Length..]).ToHashSet();
        List<BoardModel> wanted = [.. smartOnes];
        foreach (var item in Boards) (item.HasInside, item.IsFolded) = (Boards.Any(other => other.Parent == item.Path), folded.Contains(item.FoldKey));
        List<string> closed = [.. Boards.Where(item => item.IsFolded).Select(item => item.Path + "/")];
        wanted.AddRange(Boards.Where(item => !closed.Any(path => item.Path.StartsWith(path, StringComparison.Ordinal))));
        Listed.Become(wanted);
    }

    public void Fold(BoardModel item, bool isFolded)
    {
        if (!item.HasInside || item.IsFolded == isFolded) return;
        var key = $"{server.Saved.Id:N}/{item.FoldKey}";
        var others = server.App.Preferences.FoldedBoards.Where(path => path != key);
        server.App.Preferences = server.App.Preferences with { FoldedBoards = isFolded ? [.. others, key] : [.. others] };
        ShowListed();
        // Out of sight, the one that is read is read still; in sight again, it is the chosen one.
        Changed(nameof(SelectedBoard));
    }

    /// <summary>What holds that board is unfolded.</summary>
    private void Reveal(BoardModel item)
    {
        foreach (var holder in Boards.Where(other => other.IsFolded && item.Path.StartsWith(other.Path + "/", StringComparison.Ordinal)).ToList()) Fold(holder, false);
    }

    /// <summary>What is on screen stays, unless it is what changed.</summary>
    internal void ListAgain()
    {
        var (chosen, former, was) = (board?.Key, smart, board);
        smartOnes = Boards.Count > 0 ? [.. server.App.Preferences.SmartBoards.Select(made => new BoardModel(server, made))] : [];
        ShowListed();
        if (chosen is null) return;
        board = Listed.Concat(Boards).FirstOrDefault(item => item.Key == chosen) ?? Renamed(was);
        smart = board?.Smart;
        if (board is null) { SelectedThread = null; Threads.Clear(); ThreadShelf.Expire(forgetsContent: true); }
        Changed(nameof(SelectedBoard));
        Changed(nameof(HasBoard));
        SourceChanged();
        if (smart is null) return;
        // The threads of a board that went are not there any more.
        if (smart != former) ThreadShelf.Load(); else if (ThreadShelf.IsLoaded) { ShowThreads(); ThreadShelf.Loaded(Threads.Count > 0); }
    }

    /// <summary>Where the thread that is read really is.</summary>
    private BoardModel? Place => smart is null ? board : thread is null ? null : Boards.FirstOrDefault(item => item.Path == thread.Summary.Board);

    private void LoadSmart(SmartBoard asked)
    {
        toRead.Clear();
        beingRead = null;
        // Known since the connection, and kept right by what the server tells.
        if (!hasAll) foreach (var item in Boards.Where(item => asked.Holds(item.Path))) toRead.Enqueue(item.Path);
        AskWords(asked);
        ReadNext(asked);
    }

    /// <summary>How many times something was written on this server: what it found before is old.</summary>
    private int writings;
    /// <summary>For the texts it was asked for: how many things were written then.</summary>
    private readonly Dictionary<string, int> askedAt = [];

    /// <summary>The server looks in the posts: once, however often the board is opened, as long as nobody wrote. What it found before stays until it has answered.</summary>
    private void AskWords(SmartBoard asked)
    {
        if (asked.Words is not { Length: > 0 } words) return;
        if (askedAt.TryGetValue(words, out var when) && when == writings) return;
        wordsProblem.Remove(words);
        void Fail(string problem)
        {
            askedAt.Remove(words);
            wordsProblem[words] = problem;
            if (smart?.Words == words) ShowSmart(isOver: beingRead is null && toRead.Count == 0);
        }
        if (!CanSearch) { Fail(server.Texts["Board_SmartNeedsSearch"]); return; }
        askedAt[words] = writings;
        server.Ask(new BoardsSearchCommand(words), problem => { if (problem is not null) Fail(problem); });
    }

    /// <summary>Why the posts could not be looked into. The subjects are, here.</summary>
    private readonly Dictionary<string, string> wordsProblem = [];
    private bool isSearchComing;

    /// <summary>Someone wrote: only the server knows whether the words are in it. Once for several, and once it has put it in its index.</summary>
    private void SearchAgainSoon()
    {
        writings++;
        if (isSearchComing || smart is not { Words.Length: > 0 }) return;
        isSearchComing = true;
        server.Thread.PostAfter(TimeSpan.FromSeconds(1.5), () =>
        {
            isSearchComing = false;
            if (server.IsOnline && smart is { } asked) AskWords(asked);
        });
    }

    private Hiding? WhyNoThread()
    {
        if (smart is not { } asked || Threads.Count > 0) return null;
        var words = asked is { Words.Length: > 0, Subject: "", Nick: "", Board: "" };
        var what = words ? asked.Words : Shown(asked).Describe(server.Texts, withUnread: false);
        // Said only of what is read, or hidden for another reason than that there is none.
        if (asked.UnreadOnly && Known(asked).Count() is > 0 and var read)
            return new(read == 1 ? server.Texts.Format(words ? "SmartBoard_OneReadWords" : "SmartBoard_OneReadAll", what) : server.Texts.Format(words ? "SmartBoard_ReadWords" : "SmartBoard_ReadAll", what, read), server.Texts["SmartBoard_ShowRead"], () => Keep(asked with { UnreadOnly = false }));
        return new(what.Length == 0 ? server.Texts["Board_NoThread"] : server.Texts.Format(words ? "SmartBoard_NoneWords" : "SmartBoard_NoneAll", what));
    }

    private void ReadNext(SmartBoard asked)
    {
        if (smart != asked) return;
        beingRead = null;
        if (!toRead.TryDequeue(out var path)) { ShowSmart(isOver: true); return; }
        beingRead = path;
        server.Ask(new BoardThreadsCommand(path), problem =>
        {
            if (problem is null || smart != asked || beingRead != path) return;
            // One that was closed to this account meanwhile does not hide the others.
            if (server.IsOnline) ReadNext(asked);
        });
    }

    /// <summary>Those that are there already are shown, without waiting for the other boards.</summary>
    private void ShowSmart(bool isOver)
    {
        if (smart is not { } asked) return;
        ShowThreads();
        // Those whose subject fits show at once; the server has not said the rest.
        var problem = asked.Words.Length > 0 ? wordsProblem.GetValueOrDefault(asked.Words) : null;
        if (asked.Words.Length > 0 && problem is null && !foundIn.ContainsKey(asked.Words)) isOver = false;
        if (isOver) { ShowWantedThread(); threadToShow = null; }
        ThreadShelf.Loaded(Threads.Count > 0, isOver);
        // Beside what is there, or in its place.
        if (isOver && problem is not null) ThreadShelf.Failed(problem);
        CountUnread();
    }

    /// <summary>True when the event was about the smart board on screen.</summary>
    private void ShowIfSmart(ThreadsEvent e)
    {
        if (smart is not { } asked || !e.Last || !asked.Holds(e.Board)) return;
        if (beingRead == e.Board) { ShowSmart(isOver: toRead.Count == 0); ReadNext(asked); } else ShowSmart(isOver: beingRead is null);
    }

    private void ShowIfSmart(BoardsFoundEvent e)
    {
        if (!server.App.Preferences.SmartBoards.Any(made => made.Words == e.Text)) return;
        foundIn[e.Text] = e.Hits.Select(hit => hit.Thread).ToHashSet(StringComparer.OrdinalIgnoreCase);
        wordsProblem.Remove(e.Text);
        if (smart?.Words != e.Text) return;
        ShowSmart(isOver: beingRead is null && toRead.Count == 0);
    }

    private IEnumerable<ThreadSummary> Known(SmartBoard asked) => threadsOf.Where(known => asked.Holds(known.Key)).SelectMany(known => Seen(known.Value))
        .Where(item => asked.Fits(item) && (asked.Words.Length == 0 || asked.IsInSubject(item) || foundIn.GetValueOrDefault(asked.Words)?.Contains(item.Id) == true));

    /// <summary>The threads of the board on screen. One that has just been read stays under the eyes of who reads it.</summary>
    private List<ThreadSummary>? Known() => smart is { } asked ? [.. Known(asked).Where(item => !asked.UnreadOnly || item.Id == thread?.Id || IsUnread(item))]
        : board is not null && threadsOf.TryGetValue(board.Path, out var known) ? [.. Seen(known)] : null;
}
