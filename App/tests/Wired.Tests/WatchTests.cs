using Wired.Bridge;
using Wired.ViewModels;

namespace Wired.Tests;

internal sealed class ActivityTests
{
    private static Active One(uint id, string nick, string? transfer = null, uint position = 0) => new(new(id, nick, "", false, 0), 5, transfer, transfer is null ? null : $"/{nick}.bin", 50, 200, 10, position);

    public void WatchedAsLongAsOneLooks()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Tell(new PrivilegesEvent(["wired.account.user.get_users", "wired.account.banlist.get_bans"]));
        var model = stage.Server.Administration;
        Check.Same("Dashboard Activity Bans", string.Join(' ', model.Parts));
        model.Part = AdministrationPart.Activity;
        stage.Server.Section = Section.Administration;
        Check.That(model.Part == AdministrationPart.Activity && stage.Count<ActivityReadCommand>() == 1);
        stage.Tell(new ActivityEvent([One(3, "Zoé"), One(1, "Bob"), One(9, "Lou", "upload"), One(8, "Zoé", "download", 2)]));
        stage.Answer();
        string Shown() => string.Join(' ', model.Activity.Shown.Select(one => one.Id));
        Check.Same("1 3 8 9", Shown());
        var lou = model.Activity.Shown[3];
        Check.That(lou is { Percent: 25, IsMeasured: true, IsUpload: true } && lou.Detail.StartsWith("Activity_Sends(/Lou.bin)", StringComparison.Ordinal), lou.Detail);
        Check.That(!model.Activity.Shown[2].IsMeasured && model.Activity.Shown[2].Detail.Contains("Transfer_Queued(2)", StringComparison.Ordinal), "it waits for its turn");

        Check.Same("Activity_SendsSome", new ActivityModel(stage.Server, One(9, "Lou", "upload") with { Path = "" }).Detail.Split(" — ")[0]);

        // Asked for again, and the same rows change in place.
        stage.Thread.Advance(3);
        Check.Same(2, stage.Count<ActivityReadCommand>());
        stage.Tell(new ActivityEvent([One(1, "Bob"), One(9, "Lou", "upload") with { Done = 100 }, One(4, "Ana")]));
        stage.Answer();
        Check.That(Shown() == "1 4 9" && ReferenceEquals(lou, model.Activity.Shown[2]) && lou.Percent == 50, Shown());
        model.Search = "bo";
        Check.Same("1", Shown());
        model.Search = "nobody";
        Check.Same("Filter_Hides(nobody,3)", model.Shelf.Text);
        model.Shelf.TakeWay();
        model.Activity.OnlyTransfers = true;
        Check.That(Shown() == "9" && model.Search.Length == 0 && !model.Shelf.HasText);

        // Nobody looks any more: nothing is asked, until one comes back.
        stage.Server.Section = Section.Chat;
        stage.Thread.Advance(60);
        Check.Same(2, stage.Count<ActivityReadCommand>());
        stage.Server.Section = Section.Administration;
        Check.Same(3, stage.Count<ActivityReadCommand>());
    }
}

internal sealed class SmartBoardTests
{
    private static readonly long Now = new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
    private static ThreadSummary Thread(string id, string board, string subject, string nick, long time = -1_000) => new(id, board, subject, nick, false, 0, Now + time);

    private static Stage Ready(out BoardsModel boards, params string[] privileges)
    {
        // Someone who has been there before.
        var store = new Wired.ViewModels.Demo.DemoStore();
        store.SaveMarks(store.Servers[0].Id, new(Now, []));
        var stage = new Stage(store: store);
        stage.Online();
        stage.Tell(new PrivilegesEvent([.. privileges, "wired.account.board.read_boards", "wired.account.board.add_threads", "wired.account.board.add_posts"]));
        stage.Server.Section = Section.Boards;
        boards = stage.Server.Boards;
        stage.Tell(new BoardsEvent([new("A", true, true), new("A/B", true, false), new("C", true, true)]));
        return stage;
    }

    /// <summary>Answers what is asked, board after board.</summary>
    private static void Give(Stage stage, params ThreadSummary[] all)
    {
        while (stage.Bridge.Sent[^1].Command is BoardThreadsCommand asked)
        {
            var before = stage.Bridge.Sent.Count;
            stage.Tell(new ThreadsEvent(asked.Board, [.. all.Where(thread => thread.Board == asked.Board)], true, true, false));
            if (stage.Bridge.Sent.Count == before) return;
        }
    }

    private static string Shown(BoardsModel boards) => string.Join(' ', boards.Threads.Select(thread => thread.Id).Order());

    public void ThreadsFromEverywhere()
    {
        using var stage = Ready(out var boards);
        ThreadSummary[] all = [Thread("1", "A", "Semis de mai", "Bob"), Thread("2", "A/B", "semis de juin", "Zoé"), Thread("3", "C", "Semis", "Bob"), Thread("4", "C", "Autre", "Bob")];
        boards.Keep(new("s", "Semis", "", "SEMIS"));
        Check.That(boards.Listed.Count == 4 && boards.Boards.Count == 3 && boards.SelectedBoard is { IsSmart: true, Name: "Semis", IsWritable: false }, "first in the list, and opened");
        Give(stage, all);
        Check.Same("1 2 3", Shown(boards));
        Check.That(boards.ThreadShelf is { IsLoaded: true, HasContent: true } && !boards.CanStart);
        boards.Keep(new("s", "Semis", "A", "semis", Nick: "zo"));
        Give(stage, all);
        Check.Same("2", Shown(boards));
        // One answers where the thread really is: this board takes no answers.
        boards.SelectedThread = boards.Threads[0];
        Check.That(!boards.CanReply);
        boards.Keep(new("s", "Semis", "C"));
        Give(stage, all);
        boards.SelectedThread = boards.Threads[0];
        Check.That(boards.CanReply);
        Check.That(stage.Server.App.Preferences.SmartBoards.Count == 1, "changed, not added");
        boards.Remove(boards.SelectedBoard!.Smart!);
        Check.That(boards.SelectedBoard is null && boards.Listed.Count == 3 && boards.Threads.Count == 0);
    }

    public void OnlyWhatIsNotRead()
    {
        using var stage = Ready(out var boards);
        boards.Keep(new("s", "Non lus", UnreadOnly: true));
        Give(stage, Thread("1", "A", "x", "Bob", 60_000), Thread("2", "C", "y", "Bob", 60_000), Thread("3", "C", "z", "Bob", -90_000_000));
        Check.Same("1 2", Shown(boards));
        Check.Same(2, boards.SelectedBoard!.Unread);
        boards.SelectedThread = boards.Threads.Single(thread => thread.Id == "1");
        stage.Tell(new ThreadPostsEvent("1", [new("", "Bob", "x", false, 1, [])], true, true, false));
        Check.That(boards.SelectedBoard.Unread == 1 && Shown(boards) == "1 2", "the one that is read does not go away under the eyes");
        // An answer brings back one that was read.
        stage.Clock.Advance(TimeSpan.FromSeconds(200));
        stage.Tell(new ThreadChangedEvent("replied", "3", "C", null, "Bob", 1));
        Check.Same("1 2 3", Shown(boards));
        stage.Tell(new ThreadChangedEvent("deleted", "2", "C"));
        Check.Same("1 3", Shown(boards));
    }

    public void WordsAreLookedForByTheServer()
    {
        using var stage = Ready(out var boards);
        boards.Keep(new("s", "Citron", Words: "citron"));
        Give(stage);
        Check.That(boards.ThreadShelf.Problem is null && boards.ThreadShelf.Text == "Board_SmartNeedsSearch", boards.ThreadShelf.Text);
        stage.Tell(new PrivilegesEvent(["wired.account.board.search_boards"]));
        boards.ThreadShelf.Load();
        Check.Same("citron", stage.Sent<BoardsSearchCommand>().Text);
        Give(stage, Thread("AB", "A", "x", "Bob"), Thread("CD", "C", "y", "Bob"));
        Check.That(boards.Threads.Count == 0 && boards.ThreadShelf.Text == "Shelf_Loading", "the answer to the search is awaited");
        stage.Tell(new BoardsFoundEvent("citron", [new("C", "cd", "y", "Bob", 1, "un citron")]));
        Check.Same("CD", Shown(boards));
        // Someone's own search is something else.
        boards.Find("autre");
        stage.Tell(new BoardsFoundEvent("autre", []));
        Check.Same("CD", Shown(boards));
    }

    /// <summary>What a person does: makes it, looks, reads, closes, comes back, corrects it.</summary>
    public void ASmartBoardAsOneUsesIt()
    {
        ThreadSummary[] all = [Thread("1", "A", "Wired sur Linux", "Bob", 5_000), Thread("2", "A/B", "Bienvenue", "Zoé", 5_000), Thread("3", "C", "Autre", "Bob", 5_000)];
        using var stage = Ready(out var boards, "wired.account.board.search_boards");
        foreach (var board in new[] { "A", "A/B", "C" }) stage.Tell(new ThreadsEvent(board, [.. all.Where(thread => thread.Board == board)], true, true, false));
        stage.Answer();
        // The usual board, with its spaces: only what is asked for.
        boards.Keep(new("s", "Wired", Words: " wired "));
        Check.That(Shown(boards) == "1" && !boards.ThreadShelf.IsLoaded, "a subject shows without waiting for the server");
        Check.Same("wired", stage.Sent<BoardsSearchCommand>().Text);
        stage.Tell(new BoardsFoundEvent("wired", [new("A", "1", "Wired sur Linux", "Bob", 1, "wired"), new("A/B", "2", "Bienvenue", "Zoé", 1, "wired", "p7")]));
        Check.That(Shown(boards) == "1 2" && boards.ThreadShelf.IsLoaded, "in the subject, or in an answer");
        // Everything is read. It still shows it: nobody asked for the unread ones.
        boards.MarkAllRead();
        boards.SelectedBoard = boards.Boards[0];
        boards.SelectedBoard = boards.Listed[0];
        Check.Same("1 2", Shown(boards));
        // Only the unread ones: empty, and it says why.
        boards.Keep(new("s", "Wired", Words: "wired", UnreadOnly: true));
        stage.Tell(new BoardsFoundEvent("wired", [new("A", "1", "", "", 1, ""), new("A/B", "2", "", "", 1, "", "p7")]));
        Check.That(boards.ThreadShelf is { Text: "SmartBoard_ReadWords(wired,2)", WayText: "SmartBoard_ShowRead" }, boards.ThreadShelf.Text);
        Check.Same(1, stage.Count<BoardsSearchCommand>());
        boards.ThreadShelf.TakeWay();
        Check.That(Shown(boards) == "1 2" && boards.SelectedBoard!.Criteria == "SmartBoard_SaysWords(wired)" && !stage.Model.Preferences.SmartBoards[0].UnreadOnly);
        boards.Keep(new("s", "Wired", Words: "wired", UnreadOnly: true));
        Check.Same("SmartBoard_SaysWords(wired) · SmartBoard_SaysUnread", boards.SelectedBoard!.Criteria);
        // Opened again and again, saved several times: the server was asked once.
        Check.Same(1, stage.Count<BoardsSearchCommand>());
        // A new one while it is on screen: the server is asked again, once for several.
        var asked = stage.Count<BoardsSearchCommand>();
        foreach (var id in new[] { "4", "5" }) stage.Tell(new ThreadChangedEvent("added", id, "C", "Salut", "Bob", 0, null, null, false, Thread(id, "C", "Salut", "Bob", 90_000)));
        Check.Same("", Shown(boards));
        stage.Thread.Advance(2);
        Check.Same(asked + 1, stage.Count<BoardsSearchCommand>());
        stage.Tell(new BoardsFoundEvent("wired", [new("A", "1", "", "", 1, ""), new("C", "5", "", "", 1, "")]));
        Check.That(Shown(boards) == "5" && boards.SelectedBoard!.Unread == 1);
        // Other words, that nothing holds.
        boards.Keep(new("s", "Wired", Words: "introuvable"));
        Check.Same("Shelf_Loading", boards.ThreadShelf.Text);
        stage.Tell(new BoardsFoundEvent("introuvable", []));
        Check.Same("SmartBoard_NoneWords(introuvable)", boards.ThreadShelf.Text);
        // The server refuses: it is said, never an empty list alone.
        boards.Keep(new("s", "Wired", Words: "linus"));
        stage.Answer("busy");
        Check.Same("Reason_busy", boards.ThreadShelf.Text);
        // The same ones on another server, with what that one holds.
        var other = stage.Model.Servers[1].Boards;
        Check.That(other.Threads.Count == 0 && other.SelectedBoard is null);
    }

    public void ABoardThatIsClosedHidesNoOther()
    {
        using var stage = Ready(out var boards);
        boards.Keep(new("s", "Tout"));
        stage.Answer("permission_denied");
        Give(stage, Thread("2", "A/B", "x", "Bob"), Thread("3", "C", "y", "Bob"));
        Check.That(Shown(boards) == "2 3" && boards.ThreadShelf.IsLoaded);
    }
}
