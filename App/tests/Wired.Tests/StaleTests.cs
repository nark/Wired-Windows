using Wired.Bridge;
using Wired.ViewModels;

namespace Wired.Tests;

/// <summary>What changes while one looks elsewhere is there when one comes back.</summary>
internal sealed class StaleTests
{
    private static readonly long Noon = new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
    private static ThreadSummary Thread(string id) => new(id, "News", id, "Bob", false, 0, Noon - 1_000);
    private static Post Post(string id, string text) => new(id, "Bob", text, false, Noon, []);

    private static BoardsModel Open(Stage stage, params Post[] posts)
    {
        stage.Online();
        stage.Tell(new PrivilegesEvent(["wired.account.board.read_boards", "wired.account.board.add_reactions", "wired.account.chat.add_reactions"]));
        stage.Server.Section = Section.Boards;
        var boards = stage.Server.Boards;
        stage.Tell(new BoardsEvent([new("News", true, true)]));
        boards.SelectedBoard = boards.Boards[0];
        stage.Tell(new ThreadsEvent("News", [Thread("t1"), Thread("t2")], true, true, false));
        Read(stage, "t1", posts);
        return boards;
    }

    private static void Read(Stage stage, string thread, params Post[] posts)
    {
        var boards = stage.Server.Boards;
        if (boards.SelectedThread?.Id != thread) boards.SelectedThread = boards.Threads.Single(item => item.Id == thread);
        Answer(stage, thread, posts);
    }

    private static void Answer(Stage stage, string thread, params Post[] posts) { stage.Tell(new ThreadPostsEvent(thread, posts, true, true, false)); stage.Answer(); }
    private static string Shown(BoardsModel boards) => string.Join('|', boards.Posts.Select(post => post.Text));

    /// <summary>Wherever one is when the reply comes, the thread asks for its posts, and they are there on the way back.</summary>
    public void AReplyWhileOneIsElsewhere()
    {
        foreach (var (where, leave, come) in new (string, Action<Stage>, Action<Stage>)[]
        {
            ("another thread", stage => Read(stage, "t2", Post("", "autre")), stage => stage.Server.Boards.SelectedThread = stage.Server.Boards.Threads.Single(item => item.Id == "t1")),
            ("another board", stage => stage.Server.Boards.SelectedBoard = null, stage =>
            {
                stage.Server.Boards.SelectedBoard = stage.Server.Boards.Boards[0];
                stage.Tell(new ThreadsEvent("News", [Thread("t1"), Thread("t2")], true, true, false));
                stage.Server.Boards.SelectedThread = stage.Server.Boards.Threads.Single(item => item.Id == "t1");
            }),
            ("another section", stage => stage.Server.Section = Section.Chat, stage => stage.Server.Section = Section.Boards),
            ("another server", stage => stage.Model.Selected = stage.Model.Servers[1], stage => stage.Model.Selected = stage.Model.Servers[0]),
            ("another window", stage => stage.Model.IsActive = false, stage => stage.Model.IsActive = true),
        })
        {
            using var stage = new Stage();
            var boards = Open(stage, Post("", "début"));
            leave(stage);
            var before = stage.Count<ThreadOpenCommand>();
            stage.Tell(new ThreadChangedEvent("replied", "t1", "News", null, "Bob", 1));
            come(stage);
            Check.That(stage.Count<ThreadOpenCommand>() > before && stage.Sent<ThreadOpenCommand>().Thread == "t1", $"{where}: read again");
            Answer(stage, "t1", Post("", "début"), Post("p", "la réponse"));
            Check.Same("début|la réponse", Shown(boards), where);
        }
    }

    public void APostChangedOrTakenAway()
    {
        using var stage = new Stage();
        var boards = Open(stage, Post("", "début"), Post("p", "faux"));
        stage.Server.Section = Section.Chat;
        // Neither says that there is one more: the page asks all the same.
        var before = stage.Count<ThreadOpenCommand>();
        stage.Tell(new ThreadChangedEvent("changed", "t1", "News", null, null, 0));
        Check.Same(before + 1, stage.Count<ThreadOpenCommand>());
        stage.Server.Section = Section.Boards;
        Answer(stage, "t1", Post("", "début"), Post("p", "juste"));
        Check.Same("début|juste", Shown(boards));
        Answer(stage, "t1", Post("", "début") with { Attachments = [new("i", "a.txt", "text/plain", 1, "", false)] });
        Check.That(boards.Posts.Single().HasAttachments, "a file added, the same text");
    }

    /// <summary>It was asked for again, and the answer did not come: the old posts are not taken for the new ones.</summary>
    public void AReadingThatFails()
    {
        using var stage = new Stage();
        var boards = Open(stage, Post("", "début"));
        stage.Server.Section = Section.Chat;
        stage.Tell(new ThreadChangedEvent("replied", "t1", "News", null, "Bob", 1));
        stage.Answer("busy");
        Check.That(boards.PostShelf is { HasContent: true, Problem: "Reason_busy" }, "what was read stays, and it is said");
        var before = stage.Count<ThreadOpenCommand>();
        stage.Server.Section = Section.Boards;
        Check.Same(before + 1, stage.Count<ThreadOpenCommand>());
    }

    /// <summary>A server that told nothing: after a while elsewhere, one does not trust what is on screen.</summary>
    public void NothingWasTold()
    {
        using var stage = new Stage();
        Open(stage, Post("", "début"));
        var before = stage.Count<ThreadOpenCommand>();
        stage.Server.Section = Section.Chat;
        stage.Thread.Advance(5);
        stage.Server.Section = Section.Boards;
        Check.Same(before, stage.Count<ThreadOpenCommand>(), "a glance elsewhere costs nothing");
        stage.Model.Selected = stage.Model.Servers[1];
        stage.Thread.Advance(40);
        stage.Model.Selected = stage.Model.Servers[0];
        Check.Same(before + 1, stage.Count<ThreadOpenCommand>());
        Check.Same("début", Shown(stage.Server.Boards), "and what was there stays meanwhile");
    }

    /// <summary>Lost, then back: also while the window is behind another one, where one may still see it.</summary>
    public void AfterAReconnection()
    {
        foreach (var isActive in new[] { true, false })
        {
            using var stage = new Stage();
            var boards = Open(stage, Post("", "début"));
            stage.Model.IsActive = isActive;
            var before = (stage.Count<ThreadOpenCommand>(), stage.Count<BoardThreadsCommand>());
            stage.Tell(new ConnectionEvent("waiting", "x", 1, 30, "lost"));
            stage.Tell(new ConnectionEvent("online", "x", 2, 0));
            stage.Tell(new PrivilegesEvent(["wired.account.board.read_boards"]));
            Check.That((stage.Count<ThreadOpenCommand>(), stage.Count<BoardThreadsCommand>()) == (before.Item1 + 1, before.Item2 + 1), $"active: {isActive}");
            Answer(stage, "t1", Post("", "début"), Post("p", "pendant la coupure"));
            Check.Same("début|pendant la coupure", Shown(boards));
        }
    }

    public void ReactionsWhileOneIsElsewhere()
    {
        using var stage = new Stage();
        var boards = Open(stage, Post("", "début"));
        var post = boards.Posts[0];
        post.Show();
        stage.Server.Section = Section.Chat;
        stage.Tell(new ThreadReactionChangedEvent("t1", "👍", 1, true, "Bob"));
        stage.Server.Section = Section.Boards;
        Check.Same("👍", boards.Posts[0].Reactions.All.Single().Emoji);
        // To another thread and back: they are asked for again with the post.
        Read(stage, "t2", Post("", "autre"));
        var before = stage.Count<ThreadReactionsCommand>();
        Read(stage, "t1", Post("", "début"));
        boards.Posts[0].Show();
        Check.Same(before + 1, stage.Count<ThreadReactionsCommand>());

        // In a chat, those given during a cut.
        stage.Tell(Stage.Said("bonjour") with { Message = "m1" });
        stage.Tell(new ConnectionEvent("waiting", "x", 1, 30, "lost"));
        stage.Tell(new ConnectionEvent("online", "x", 2, 0));
        stage.Tell(new ChatsEvent([new(1, "Main", true, false, false)]));
        Check.Same("m1", stage.Sent<ChatReactionsCommand>().Message);
        stage.Tell(new ChatReactionsEvent(1, "m1", [new("🎉", 2, false, ["Bob"])]));
        Check.Same("🎉 2", stage.Server.Chats[0].Transcript.Lines[^1].Reactions!.All.Single().Text);
    }

    public void WhatIsSaidWhileOneIsElsewhere()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Tell(new ChatsEvent([new(1, "Main", true, false, false), new(9, "", true, false, false, null, true)]));
        stage.Tell(new ConversationMessageEvent("c", "m0", "Bob", "avant", false, Noon, false, false, true, []));
        stage.Server.Section = Section.Files;
        stage.Model.Selected = stage.Model.Servers[1];
        for (var number = 1; number <= 300; number++)
        {
            stage.Tell(Stage.Said($"{number}", chat: 9));
            stage.Tell(new ConversationMessageEvent("c", $"m{number}", "Bob", $"{number}", false, Noon + number, false, false, true, []));
        }
        // One that waited on the server comes late: in its place, and nothing is lost.
        stage.Tell(new ConversationMessageEvent("c", "late", "Bob", "en retard", false, Noon + 5, false, true, true, []));
        stage.Model.Selected = stage.Model.Servers[0];
        foreach (var talk in new Talk[] { stage.Server.Chats.Single(chat => chat.Id == 9), stage.Server.Messages.All.Single() })
        {
            Check.Same("300", talk.Transcript.LastSaid!.Text);
            Check.That(talk.Unread >= 300, $"{talk.Unread}");
            while (talk.Transcript.CanLoadOlder) talk.Transcript.LoadOlder();
            Check.That(talk.Transcript.Lines.Count(line => line.Said is not null) is 300 or 302, $"{talk.Transcript.Lines.Count(line => line.Said is not null)}");
        }
    }
}
