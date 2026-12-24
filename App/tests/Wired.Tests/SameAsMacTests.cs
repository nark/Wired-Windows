using Wired.Bridge;
using Wired.ViewModels;

namespace Wired.Tests;

/// <summary>Defects another client of Wired has had, looked for here.</summary>
internal sealed class SameAsMacTests
{
    private static BoardsModel Open(Stage stage, uint replies)
    {
        stage.Online();
        stage.Tell(new PrivilegesEvent(["wired.account.board.read_boards", "wired.account.board.add_posts"]));
        stage.Server.Section = Section.Boards;
        stage.Tell(new BoardsEvent([new("A", true, true)]));
        stage.Tell(new ThreadsEvent("A", [new("t", "A", "sujet", "Bob", false, replies, 1, replies > 0 ? 100 + replies : null, replies > 0 ? $"p{replies}" : null)], true, true, false));
        var boards = stage.Server.Boards;
        boards.SelectedBoard = boards.Boards[0];
        return boards;
    }

    private static Post Of(int number, string? text = null) => new(number == 0 ? "" : $"p{number}", "Bob", text ?? $"texte {number}", false, number, []);

    public void PostsReceivedAgainStayInPlace()
    {
        using var stage = new Stage();
        var boards = Open(stage, 4);
        boards.SelectedThread = boards.Threads[0];
        stage.Tell(new ThreadPostsEvent("t", [.. Enumerable.Range(0, 5).Select(number => Of(number))], true, true, false));
        var former = boards.Posts.ToList();
        var wholes = 0;
        var ends = 0;
        boards.Posts.CollectionChanged += (_, e) => { if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset) wholes++; };
        boards.Opened += _ => ends++;
        boards.Answered += () => ends++;
        stage.Tell(new ThreadPostsEvent("t", [.. Enumerable.Range(0, 5).Select(number => Of(number))], true, true, false));
        Check.That(boards.Posts.SequenceEqual(former) && wholes == 0 && ends == 0);
        // One is changed, another deleted: the others are the same ones.
        stage.Tell(new ThreadPostsEvent("t", [Of(0), Of(1, "corrigé"), Of(3), Of(4)], true, true, false));
        Check.That(boards.Posts.Count == 4 && boards.Posts[0] == former[0] && boards.Posts[1] is { Text: "corrigé" } && boards.Posts[2] == former[3] && boards.Posts[3] == former[4] && wholes == 0 && ends == 0);
    }

    public void ADeletedReplyIsNoNews()
    {
        using var stage = new Stage();
        var boards = Open(stage, 2);
        boards.MarkAllRead();
        stage.Model.Preferences = stage.Model.Preferences with { Tidings = new([Happening.Posted], [], []) };
        var raised = 0;
        stage.Model.Notices.Raised += _ => raised++;
        stage.Model.IsActive = false;
        stage.Server.Section = Section.Chat;
        stage.Tell(new ThreadChangedEvent("replied", "t", "A", "sujet", "Bob", 1, "p1", 101));
        stage.Thread.Advance(3);
        Check.That(raised == 0 && boards.Unread == 0 && boards.Threads[0].Summary is { Replies: 1, LastReply: "p1", LastReplyTime: 101 });
        stage.Tell(new ThreadChangedEvent("changed", "t", "A", "sujet", null, 0));
        stage.Thread.Advance(3);
        Check.That(raised == 0 && boards.Unread == 0 && boards.Threads[0].Summary is { Replies: 0, LastReply: null, LastReplyTime: null });
        // The next one is.
        stage.Tell(new ThreadChangedEvent("replied", "t", "A", "sujet", "Zoé", 1, "p3", stage.Clock.GetUtcNow().ToUnixTimeMilliseconds()));
        stage.Thread.Advance(3);
        Check.That(raised == 1 && boards.Unread == 1);
    }

    public void APrivateMessageIsReadWhenTheWindowComesBack()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Tell(new ConversationMessageEvent("a", "m1", "Alice", "un", false, 1_000, false, false, true, []));
        stage.Server.Section = Section.Messages;
        stage.Server.Messages.Selected = stage.Server.Messages.All[0];
        Check.Same(0, stage.Server.Messages.Unread);
        stage.Model.IsActive = false;
        stage.Tell(new ConversationMessageEvent("a", "m2", "Alice", "deux", false, 2_000, false, false, true, []));
        Check.Same(1, stage.Server.Messages.Unread);
        stage.Model.IsActive = true;
        Check.Same(0, stage.Server.Messages.Unread);
    }

    public void WhatIsRefusedComesBackBesideWhatWasTypedSince()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        chat.Draft = "premier";
        chat.Send.Execute(null);
        chat.Send.Execute(null);
        Check.Same(1, stage.Count<ChatSayCommand>());
        var said = (ulong)stage.Bridge.Sent.Count + stage.Server.Session;
        chat.Draft = "tapé depuis";
        stage.Tell(new RequestFailedEvent(said, "busy", ""));
        Check.Same("premier\ntapé depuis", chat.Draft);

        var boards = Open(stage, 0);
        boards.SelectedThread = boards.Threads[0];
        stage.Tell(new ThreadPostsEvent("t", [Of(0)], true, true, false));
        boards.Draft = "réponse";
        boards.SendReply.Execute(null);
        boards.SendReply.Execute(null);
        Check.Same(1, stage.Count<ThreadReplyCommand>());
        var asked = (ulong)stage.Bridge.Sent.Count + stage.Server.Session;
        boards.Draft = "réponse et la suite";
        stage.Tell(new RequestDoneEvent(asked));
        Check.Same("et la suite", boards.Draft);
    }
}
