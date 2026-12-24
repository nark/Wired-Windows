using System.Diagnostics;
using Wired.Bridge;
using Wired.ViewModels;
using Wired.ViewModels.Demo;

namespace Wired.Tests;

/// <summary>What is not read shows as soon as one is connected, by the rule of the Mac.</summary>
internal sealed class UnreadTests
{
    private static readonly long Noon = new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
    private static ThreadSummary Thread(string id, string board, string? lastReply = null, long time = -1_000, bool own = false, uint replies = 0) =>
        new(id, board, id, "Bob", own, lastReply is null ? replies : Math.Max(replies, 1), Noon - 100_000, lastReply is null ? null : Noon + time, lastReply);
    private static readonly Board[] Usual = [new("Welcome", true, true), new("Wired", true, true), new("Wired/Help", true, true), new("Wired/News", true, true)];

    private static BoardsModel Connect(Stage stage, params ThreadSummary[] threads)
    {
        stage.Tell(new ConnectionEvent("online", "x", 1, 0));
        stage.Tell(new PrivilegesEvent(["wired.account.board.read_boards"]));
        stage.Tell(new BoardsEvent(Usual));
        // As the bridge gives them: board by board, and nothing of those that are empty.
        foreach (var group in threads.GroupBy(thread => thread.Board)) stage.Tell(new ThreadsEvent(group.Key, [.. group], true, true, false));
        stage.Answer();
        return stage.Server.Boards;
    }

    private static string Counts(BoardsModel boards) => string.Join(' ', boards.Boards.Select(board => $"{board.Name}{board.Unread}")) + $" = {boards.Unread}";

    public void AtTheConnectionWithoutOpeningAnything()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Server.Disconnect.Execute(null);
        stage.Server.Connect.Execute(null);
        // The page of the boards was never shown; another server is on screen.
        stage.Model.Selected = stage.Model.Servers[1];
        var boards = Connect(stage, Thread("a", "Welcome"), Thread("b", "Wired/Help", "r1"), Thread("c", "Wired/Help"), Thread("d", "Wired"));
        Check.That(stage.Count<ThreadsAllCommand>() == 1 && stage.Count<BoardThreadsCommand>() == 0 && stage.Count<ThreadOpenCommand>() == 0, "one question, and no post");
        // As on the Mac, a board counts those inside it, and the first time everything is to be read.
        Check.Same("Welcome1 Wired3 Help2 News0 = 4", Counts(boards));
        Check.That(stage.Server.HasBoardUnread && stage.Server.Unread == 4, "and the server in the rail");
        Check.That(stage.Server.Notices is not null && !stage.Server.HasNews, "nothing is announced for what is old");
    }

    public void AServerThatDoesNotKnowThatQuestion()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Tell(new PrivilegesEvent(["wired.account.board.read_boards"]));
        stage.Tell(new BoardsEvent(Usual));
        stage.Answer("board_not_found");
        foreach (var path in new[] { "Welcome", "Wired", "Wired/Help", "Wired/News" })
        {
            Check.Same(path, stage.Sent<BoardThreadsCommand>().Board);
            if (path == "Wired/Help") stage.Tell(new ThreadsEvent(path, [Thread("a", path)], true, true, false));
            stage.Answer(path == "Wired" ? "permission_denied" : null);
        }
        Check.Same("Welcome0 Wired1 Help1 News0 = 1", Counts(stage.Server.Boards));
    }

    public void WhatWasReadStaysReadFromOneDayToTheNext()
    {
        var store = new DemoStore();
        using (var stage = new Stage(store: store))
        {
            stage.Online();
            var boards = Connect(stage, Thread("a", "Welcome"), Thread("b", "Wired", "r1"), Thread("own", "Wired", own: true));
            Check.Same(2, boards.Unread, "one's own thread, that nobody answered, is not news");
            boards.MarkAllRead();
            Check.Same("Welcome0 Wired0 Help0 News0 = 0", Counts(boards));
            boards.SelectedBoard = boards.Boards[0];
            boards.SetUnread(boards.Threads[0], isUnread: true);
            Check.Same(1, boards.Unread);
        }
        using (var stage = new Stage(store: store))
        {
            stage.Online();
            // Meanwhile: an answer in b, of the same second as the one that was read; a new thread; nothing in a, kept unread by hand.
            var boards = Connect(stage, Thread("a", "Welcome"), Thread("b", "Wired", "r2"), Thread("own", "Wired", own: true), Thread("new", "Wired/News"));
            Check.Same("Welcome1 Wired2 Help0 News1 = 3", Counts(boards));
            boards.MarkAllRead();
        }
        using (var stage = new Stage(store: store))
        {
            stage.Online();
            // The last answer was deleted: what is left had been read.
            Check.Same(0, Connect(stage, Thread("a", "Welcome"), Thread("b", "Wired", "r0", time: -50_000), Thread("own", "Wired", own: true), Thread("new", "Wired/News")).Unread);
        }
    }

    /// <summary>The marks of the first versions held the time of this computer, and nothing else: what they hold as read stays so.</summary>
    public void TheMarksOfAnEarlierVersion()
    {
        var store = new DemoStore();
        store.SaveMarks(store.Servers[0].Id, new ReadMarks(Noon - 500_000, new() { ["a"] = Noon }));
        using var stage = new Stage(store: store);
        stage.Online();
        var boards = Connect(stage, Thread("a", "Welcome", "r1"), Thread("b", "Wired", "r2", time: -600_000) with { Time = Noon - 900_000 }, Thread("c", "Wired", "r3"));
        Check.Same("Welcome0 Wired1 Help0 News0 = 1", Counts(boards));
    }

    public void WhatComesWhileOneIsConnected()
    {
        using var stage = new Stage();
        stage.Online();
        var boards = Connect(stage, Thread("a", "Welcome"));
        boards.MarkAllRead();
        stage.Tell(new ThreadChangedEvent("added", "n", "Wired/News", "Neuf", "Bob", 0, Own: false, Summary: Thread("n", "Wired/News")));
        Check.Same("Welcome0 Wired1 Help0 News1 = 1", Counts(boards));
        stage.Tell(new ThreadChangedEvent("added", "m", "Wired/News", "Le mien", "Me", 0, Own: true, Summary: Thread("m", "Wired/News", own: true)));
        Check.Same(1, boards.Unread);
        // The clock of the server is late: an answer is new all the same.
        stage.Tell(new ThreadChangedEvent("replied", "a", "Welcome", null, "Bob", 1, "r1", Noon - 60_000, false));
        Check.Same(2, boards.Unread);
        // One's own answer, from another computer.
        stage.Tell(new ThreadChangedEvent("replied", "a", "Welcome", null, "Autre nom", 2, "r2", Noon, true));
        Check.Same(1, boards.Unread);
        // Of a thread that is not known, the board tells.
        stage.Tell(new ThreadChangedEvent("replied", "x", "Wired/Help", null, "Bob", 4, "r9", Noon, false));
        Check.Same("Wired/Help", stage.Sent<BoardThreadsCommand>().Board);
        stage.Tell(new ThreadsEvent("Wired/Help", [Thread("x", "Wired/Help", "r9")], true, true, false));
        Check.Same("Welcome0 Wired2 Help1 News1 = 2", Counts(boards));
        stage.Tell(new ThreadChangedEvent("moved", "x", "Welcome"));
        Check.Same("Welcome1 Wired1 Help0 News1 = 2", Counts(boards));
        stage.Tell(new ThreadChangedEvent("deleted", "x", "Welcome"));
        Check.Same(1, boards.Unread);
    }

    public void AfterAReconnection()
    {
        using var stage = new Stage();
        stage.Online();
        var boards = Connect(stage, Thread("a", "Welcome"));
        boards.MarkAllRead();
        stage.Tell(new ConnectionEvent("waiting", "x", 1, 30, "lost"));
        Connect(stage, Thread("a", "Welcome", "r1"), Thread("b", "Wired/Help"));
        Check.Same("Welcome1 Wired1 Help1 News0 = 2", Counts(boards));
        Check.Same(2, stage.Count<ThreadsAllCommand>());
    }

    public void ManyThreads()
    {
        using var stage = new Stage();
        stage.Online();
        var threads = Enumerable.Range(0, 20_000).Select(index => Thread($"t{index}", Usual[index % 4].Path, $"r{index}", time: -index)).ToArray();
        var watch = Stopwatch.StartNew();
        var boards = Connect(stage, threads);
        Check.That(boards.Unread == 20_000 && watch.ElapsedMilliseconds < 2_000, $"{boards.Unread} in {watch.ElapsedMilliseconds} ms");
        watch.Restart();
        boards.MarkAllRead();
        Check.That(boards.Unread == 0 && watch.ElapsedMilliseconds < 2_000, $"{watch.ElapsedMilliseconds} ms");
        watch.Restart();
        for (var index = 0; index < 100; index++) stage.Tell(new ThreadChangedEvent("replied", $"t{index}", null, null, "Bob", 5, $"n{index}", Noon, false));
        Check.That(boards.Unread == 100 && watch.ElapsedMilliseconds < 3_000, $"100 answers in {watch.ElapsedMilliseconds} ms");
    }

    /// <summary>The list does not start again for one thread more: who reads it keeps their place, and one's own is shown.</summary>
    public void ANewThreadInTheList()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Server.Section = Section.Boards;
        var boards = Connect(stage, Thread("a", "Welcome", "r1", time: -5_000), Thread("b", "Welcome", "r2", time: -9_000));
        boards.SelectedBoard = boards.Boards[0];
        Check.That(boards.Threads.Count == 2 && boards.ThreadShelf.HasContent, "known already: shown at once");
        var (first, resets, inserted) = (boards.Threads[0], 0, new List<int>());
        boards.Threads.CollectionChanged += (_, change) => { if (change.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset) resets++; else if (change.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add) inserted.Add(change.NewStartingIndex); };
        stage.Tell(new ThreadChangedEvent("added", "c", "Welcome", "c", "Bob", 0, Own: false, Summary: Thread("c", "Welcome") with { Time = Noon }));
        Check.That(resets == 0 && inserted is [0] && ReferenceEquals(first, boards.Threads[1]) && boards.Threads[0].IsUnread);

        ThreadModel? shown = null;
        boards.OwnThreadShown += item => shown = item;
        boards.Start("Le mien", "texte", boards.NewFiles(), _ => { });
        stage.Answer();
        stage.Tell(new ThreadsEvent("Welcome", [Thread("a", "Welcome", "r1", time: -5_000), Thread("b", "Welcome", "r2", time: -9_000), Thread("c", "Welcome") with { Time = Noon }, Thread("mine", "Welcome", own: true) with { Time = Noon + 1 }], true, true, false));
        Check.That(shown?.Id == "mine" && resets == 0 && boards.Threads[0] == shown && !shown.IsUnread);
    }
}
