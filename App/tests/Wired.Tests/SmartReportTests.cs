using Wired.Bridge;
using Wired.ViewModels;
using Wired.ViewModels.Demo;

namespace Wired.Tests;

/// <summary>A smart board that looks for a word finds it, whichever the field, on a server where everything is read.</summary>
internal sealed class SmartReportTests
{
    private static readonly string[] Places = ["Welcome", "Wired", "Wired/Announcements", "Wired/Help"];
    private static readonly ThreadSummary[] All =
    [
        new("1", "Welcome", "Bienvenue", "Bob", false, 0, 1), new("2", "Wired", "WIRED et vous", "Bob", false, 0, 1), new("3", "Wired/Announcements", "Wired 3.0", "Bob", false, 0, 1),
        new("4", "Wired/Help", "Aide wired", "Bob", false, 0, 1), new("5", "Wired/Help", "Autre", "Bob", false, 0, 1),
    ];

    private static BoardsModel Connect(Stage stage)
    {
        stage.Online();
        stage.Tell(new PrivilegesEvent(["wired.account.board.read_boards", "wired.account.board.search_boards"]));
        // The single request of the connection: the boards are known, then all their threads come.
        stage.Tell(new BoardsEvent([.. Places.Select(path => new Board(path, true, true))]));
        Check.That(stage.Bridge.Sent[^1].Command is ThreadsAllCommand);
        foreach (var path in Places) stage.Tell(new ThreadsEvent(path, [.. All.Where(thread => thread.Board == path)], true, true, false));
        stage.Answer();
        stage.Server.Section = Section.Boards;
        return stage.Server.Boards;
    }

    private static string Shown(BoardsModel boards) => string.Join(' ', boards.Threads.Select(thread => thread.Id).Order());

    public void BySubjectWithEverythingRead()
    {
        var store = new DemoStore();
        using (var stage = new Stage(store: store))
        {
            var boards = Connect(stage);
            boards.MarkAllRead();
            boards.SelectedBoard = boards.Boards.First(board => board.Path == "Welcome");
            boards.Keep(new("s", "Wired", Subject: "wired"));
            Check.Same("2 3 4", Shown(boards));
            // The switch the editor used to set by itself: the page was empty.
            boards.Keep(new("s", "Wired", Subject: "wired", UnreadOnly: true));
            Check.Same("", Shown(boards));
            Check.Same("SmartBoard_ReadAll(SmartBoard_SaysSubject(wired),3)", boards.ThreadShelf.Text);
            Check.That(!new SmartBoard("n", "new").UnreadOnly, "nobody asked for it");
            boards.Keep(new("s", "Wired", Subject: "wired"));
        }
        using (var again = new Stage(store: store))
        {
            var boards = Connect(again);
            Check.Same(0, boards.Unread);
            boards.SelectedBoard = boards.Listed[0];
            Check.Same("2 3 4", Shown(boards));
        }
    }
}
