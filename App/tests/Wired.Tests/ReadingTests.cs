using Wired.Bridge;
using Wired.ViewModels;

namespace Wired.Tests;

internal sealed class ReadingTests
{
    private static ThreadSummary Thread(string id, string board, string subject = "", string nick = "Bob", long time = 1, uint replies = 0, bool own = false) => new(id, board, subject.Length > 0 ? subject : id, nick, own, replies, time);

    private static BoardsModel Open(Stage stage, params ThreadSummary[] threads)
    {
        stage.Online();
        stage.Tell(new PrivilegesEvent(["wired.account.board.read_boards", "wired.account.board.search_boards", "wired.account.board.add_posts", "wired.account.board.edit_own_threads_and_posts", "wired.account.board.delete_own_threads_and_posts"]));
        stage.Server.Section = Section.Boards;
        stage.Tell(new BoardsEvent([new("A", true, true), new("A/B", true, true), new("A/B/C", true, true), new("Z", true, true)]));
        foreach (var board in new[] { "A", "A/B", "A/B/C", "Z" }) stage.Tell(new ThreadsEvent(board, [.. threads.Where(thread => thread.Board == board)], true, true, false));
        return stage.Server.Boards;
    }

    private static void Posts(Stage stage, string thread, params string[] texts) =>
        stage.Tell(new ThreadPostsEvent(thread, [.. texts.Select((text, index) => new Post(index == 0 ? "" : $"p{index}", "Bob", text, false, index + 1, []))], true, true, false));

    public void AThreadOpensAtItsEndOrWhereSomethingWasFound()
    {
        using var stage = new Stage();
        var boards = Open(stage, Thread("t", "A"), Thread("u", "A"));
        var opened = new List<string>();
        var answered = 0;
        boards.Opened += post => opened.Add(post is null ? "end" : post.Id.Length == 0 ? "first" : post.Id);
        boards.Answered += () => answered++;
        boards.SelectedBoard = boards.Boards[0];
        boards.SelectedThread = boards.Threads.First(thread => thread.Id == "t");
        Posts(stage, "t", "un", "deux", "trois");
        Check.Same("end", string.Join(' ', opened));
        // Someone answers: who is at the end follows. The same posts again move nothing.
        Posts(stage, "t", "un", "deux", "trois", "quatre");
        Posts(stage, "t", "un", "deux", "trois", "quatre");
        Check.That(answered == 1 && opened.Count == 1);

        boards.Find("deux TROIS");
        stage.Tell(new BoardsFoundEvent("deux TROIS", [new("A", "t", "t", "Bob", 1, "deux", "p1"), new("A", "u", "u", "Bob", 1, "un"), new("A", "u", "u", "Bob", 1, "un", "gone")]));
        boards.Open(boards.Hits[0]);
        Check.Same("end p1", string.Join(' ', opened));
        Check.That(boards.Posts[1].Blocks[0].Pieces.Single() is { Text: "deux", Style: TextStyle.Found } && boards.Posts[2].Blocks[0].Pieces.Single().Style == TextStyle.Found && boards.Posts[0].Blocks[0].Pieces.Single().Style == TextStyle.Plain);
        boards.Open(boards.Hits[1]);
        Posts(stage, "u", "un", "deux");
        Check.Same("end p1 first", string.Join(' ', opened));
        // Another one by hand: at its end again.
        boards.SelectedThread = boards.Threads.First(thread => thread.Id == "t");
        Posts(stage, "t", "un", "deux");
        Check.Same("end p1 first end", string.Join(' ', opened));
    }

    public void WordsAreMarkedWhereTheyAre()
    {
        static string Marked(string text, string words) => string.Join('|', MessageText.Mark(MessageText.Blocks(text), words).SelectMany(block => block.Pieces).Select(piece => (piece.Style.HasFlag(TextStyle.Found) ? "#" : "") + piece.Text));
        Check.Same("Le |#jardin| des |#Jardin|iers", Marked("Le jardin des Jardiniers", "jardin"));
        Check.Same("rien", Marked("rien", ""));
        Check.Same("a|#bc|d", Marked("a**bc**d", "bc"));
        Check.Same("x", Marked("x", "x"));
        Check.Same("#été| |#ÉTÉ", Marked("été ÉTÉ", "Été"));
    }

    public void BoardsFoldAndStayFolded()
    {
        var store = new Wired.ViewModels.Demo.DemoStore();
        using (var stage = new Stage(store: store))
        {
            var boards = Open(stage);
            Check.That(boards.Boards.First(board => board.Path == "A") is { HasInside: true, IsFolded: false } && !boards.Boards.First(board => board.Path == "Z").HasInside);
            boards.SelectedBoard = boards.Boards.First(board => board.Path == "A/B/C");
            boards.Fold(boards.Boards.First(board => board.Path == "A"), true);
            Check.Same("A Z", string.Join(' ', boards.Listed.Select(board => board.Path)));
            Check.Same("A/B/C", boards.SelectedBoard!.Path);
            boards.Fold(boards.Boards.First(board => board.Path == "Z"), true);
            Check.Same(1, stage.Model.Preferences.FoldedBoards.Count);
        }
        using (var again = new Stage(store: store))
        {
            var boards = Open(again);
            Check.Same("A Z", string.Join(' ', boards.Listed.Select(board => board.Path)));
            boards.Fold(boards.Boards.First(board => board.Path == "A"), false);
            Check.Same(4, boards.Listed.Count);
        }
    }

    public void OneBoardIsReadWithThoseInside()
    {
        using var stage = new Stage();
        var boards = Open(stage, Thread("1", "A"), Thread("2", "A/B"), Thread("3", "Z"));
        Check.Same(3, boards.Unread);
        var a = boards.Boards.First(board => board.Path == "A");
        Check.That(boards.HasUnreadIn(a) && !boards.HasReadIn(a));
        boards.SetUnread(a, isUnread: false);
        Check.That(boards.Unread == 1 && !boards.HasUnreadIn(a) && boards.HasReadIn(a));
        boards.SetUnread(boards.Boards.First(board => board.Path == "A/B"), isUnread: true);
        Check.Same(2, boards.Unread);
    }

    public void TheThreadsInBothWays()
    {
        using var stage = new Stage();
        var boards = Open(stage, Thread("1", "A", "b", "Zoé", 1), Thread("2", "A", "a", "Bob", 2), Thread("3", "A", "c", "Ana", 3));
        boards.SelectedBoard = boards.Boards[0];
        string Order() => string.Join("", boards.Threads.Select(thread => thread.Id));
        Check.Same("321", Order());
        boards.IsOrderReversed = true;
        Check.Same("123", Order());
        stage.Tell(new ThreadChangedEvent("replied", "1", "A", "b", "Bob", 1, "r", 9));
        Check.Same("231", Order());
        boards.IsOrderReversed = false;
        boards.Order = ThreadOrder.Nick;
        Check.Same("321", Order());
        boards.SetUnread(boards.Threads.First(thread => thread.Id == "3"), isUnread: false);
        boards.Order = ThreadOrder.Unread;
        Check.Same("123", Order());
    }

    public void AThreadFromTheList()
    {
        using var stage = new Stage();
        var boards = Open(stage, Thread("1", "A", own: true, replies: 1), Thread("2", "A"));
        boards.SelectedBoard = boards.Boards[0];
        var (mine, other) = (boards.Threads.First(thread => thread.Id == "1"), boards.Threads.First(thread => thread.Id == "2"));
        Check.That(boards.CanEditThread(mine) && boards.CanDeleteThread(mine) && !boards.CanEditThread(other) && !boards.CanDeleteThread(other));
        PostModel? first = null;
        boards.WithFirstPost(mine, post => first = post);
        Check.That(first is null && boards.SelectedThread == mine);
        Posts(stage, "1", "le texte", "une réponse");
        Check.That(first is { EditedText: "le texte", HasSubject: true });
        boards.Quote(boards.Posts[1], "  une part\nde réponse ");
        Check.That(boards.Draft.EndsWith("> une part\n> de réponse\n\n", StringComparison.Ordinal), boards.Draft);
        boards.Delete(mine, _ => { });
        Check.That(stage.Sent<ThreadDeleteCommand>() is { Thread: "1", Post: null });
    }

    public void WhatWasSentComesBack()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        Check.That(!chat.Recall(true) && !chat.Recall(false));
        foreach (var text in new[] { "un", "deux", "deux", "/stats" }) { chat.Draft = text; chat.Send.Execute(null); }
        chat.Draft = "en cours";
        Check.That(chat.Recall(true) && chat.Draft == "/stats" && chat.Recall(true) && chat.Draft == "deux" && chat.Recall(true) && chat.Draft == "un" && !chat.Recall(true) && chat.Draft == "un");
        Check.That(chat.Recall(false) && chat.Draft == "deux");
        // Corrected, it is a new text.
        chat.Draft = "deux et demi";
        Check.That(!chat.Recall(false) && chat.Recall(true) && chat.Draft == "/stats" && chat.Recall(false) && chat.Draft == "deux et demi" && !chat.Recall(false));
    }
}
