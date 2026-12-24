using Wired.Bridge;
using Wired.ViewModels;
using Wired.ViewModels.Demo;

namespace Wired.Tests;

internal sealed class ReactionTests
{
    private static ChatMessageEvent Said(string text, string? id) => Stage.Said(text) with { Message = id };

    public void ReactionsUnderAMessage()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        stage.Tell(Said("Du pain ?", "m1"));
        stage.Tell(Said("Un vieux serveur", null));
        Check.That(chat.Transcript.Lines[^1].Reactions is null, "no number, no reaction");
        var reactions = chat.Transcript.Lines[^2].Reactions!;
        Check.That(reactions is { HasAny: false, CanReact: false }, "this account may not");
        reactions.Toggle("👍");
        Check.Same(0, stage.Count<ChatReactCommand>());
        stage.Tell(new PrivilegesEvent(["wired.account.chat.add_reactions"]));
        reactions.Toggle("👍");
        Check.That(stage.Sent<ChatReactCommand>() is { Message: "m1", Emoji: "👍", Add: true } && !reactions.HasAny, "the server decides");
        stage.Tell(new ChatReactionsEvent(1, "m1", [new("👍", 2, true, ["Me", "Bob"])]));
        Check.That(reactions.All.Single() is { Text: "👍 2", IsOwn: true, People: "Me, Bob" });
        reactions.Toggle("👍");
        Check.That(!stage.Sent<ChatReactCommand>().Add);
        // What others do: the count is that of the server.
        stage.Tell(new ChatReactionChangedEvent(1, "m1", "👍", 1, false, ""));
        stage.Tell(new ChatReactionChangedEvent(1, "m1", "🎉", 1, true, "Zoé"));
        Check.Same("👍 1 🎉 1", string.Join(' ', reactions.All.Select(chip => chip.Text)));
        stage.Tell(new ChatReactionChangedEvent(1, "m1", "👍", 0, false, ""));
        stage.Tell(new ChatReactionChangedEvent(1, "unknown", "👍", 4, true, "x"));
        Check.Same("🎉", reactions.All.Single().Emoji);
        string? told = null;
        stage.Model.Told += (text, _) => told = text;
        reactions.Toggle("🎉");
        stage.Answer("invalid_message");
        Check.Same("Reason_invalid_message", told);
    }

    public void OnlyAnEmojiIsAReaction()
    {
        Check.Same("🎉", ReactionsModel.EmojiIn(" 🎉 "));
        Check.Same("👨‍👩‍👧", ReactionsModel.EmojiIn("👨‍👩‍👧"));
        foreach (var text in new[] { "", " ", "oui", "7", "🎉 oui" }) Check.Same(null, ReactionsModel.EmojiIn(text));
        Check.That(ReactionsModel.Usual.All(emoji => ReactionsModel.EmojiIn(emoji) == emoji), "each of the usual ones can be sent");
    }
}

internal sealed class PrivateChatTests
{
    private static Chat Private(uint id, bool joined = true, bool gone = false) => new(id, "", joined, false, gone, null, true);
    private static readonly Chat Main = new(1, "Main", true, false, false);

    private static Stage Ready(out ChatModel main)
    {
        var stage = new Stage();
        main = stage.Online();
        stage.Tell(new PrivilegesEvent(["wired.account.chat.create_chats", "wired.account.chat.create_public_chats"]));
        return stage;
    }

    public void APrivateChatWithSomeone()
    {
        using var stage = Ready(out var main);
        var bob = main.People.Single(person => person.Nick == "Bob");
        Check.That(bob.CanBeInvited && !main.People.Single(person => person.Nick == "Me").CanBeInvited && !main.CanInvite);
        stage.Server.CreatePrivate(bob);
        stage.Tell(new ChatsEvent([Main, Private(9)]));
        stage.Tell(new ChatPeopleEvent(9, [Stage.Me]));
        stage.Answer();
        var made = stage.Server.SelectedChat!;
        Check.That(made is { Id: 9, IsPrivate: true, Name: "Chat_Private", CanInvite: true });
        Check.That(stage.Sent<ChatInviteCommand>() is { Chat: 9, User: 2 });
        Check.Same("Bob", made.Guests("").Single().Nick);
        stage.Tell(new ChatPersonEvent(9, "joined", Stage.Bob, false));
        Check.That(made.Name == "Chat_PrivateWith(Bob)" && made.Guests("").Count == 0);
        stage.Tell(Stage.Said("entre nous", chat: 9) with { Message = "m" });
        Check.That(made.Transcript.Lines[^1].Reactions is null, "the servers keep none there");
        // Over: its messages stay until they are closed.
        stage.Tell(new ChatsEvent([Main, Private(9, joined: false, gone: true)]));
        Check.That(made.Standing == "Chat_PrivateGone" && made.CanClose && made.Transcript.Lines.Count > 0);
    }

    /// <summary>A server that starts again gives the same numbers to other chats.</summary>
    public void ANumberGivenAgainIsAnotherChat()
    {
        using var stage = Ready(out _);
        stage.Tell(new ChatsEvent([Main, Private(9)]));
        var former = stage.Server.Chats[1];
        stage.Server.SelectedChat = former;
        stage.Tell(Stage.Said("pour Bob seulement", chat: 9));
        stage.Tell(new ChatsEvent([Main, Private(9, joined: false, gone: true)]));
        Check.That(stage.Server.Chats[1] == former, "over, its messages stay");
        stage.Tell(new ChatsEvent([Main, Private(9)]));
        var now = stage.Server.Chats[1];
        Check.That(now != former && now.Transcript.IsEmpty && stage.Server.SelectedChat == now);
        stage.Tell(new ChatsEvent([Main, new(9, "Atelier", false, false, false)]));
        Check.That(stage.Server.Chats[1] is { IsPrivate: false, Name: "Atelier" } other && other != now);
    }

    public void AnInvitationWaitsForItsAnswer()
    {
        using var stage = Ready(out _);
        stage.Tell(new ChatInvitationEvent(9, 2, "Bob"));
        stage.Tell(new ChatInvitationEvent(10, 3, ""));
        Check.That(stage.Server is { HasInvitation: true, HasNews: true, Invitation.Text: "Invitation_Text(Bob)" });
        var first = stage.Server.Invitation!;
        first.Decline.Execute(null);
        first.Accept.Execute(null);
        Check.That(stage.Count<ChatAnswerCommand>() == 1 && !stage.Sent<ChatAnswerCommand>().Accept, "one answer");
        stage.Server.Section = Section.Boards;
        stage.Server.Invitation!.Accept.Execute(null);
        stage.Tell(new ChatsEvent([Main, Private(10)]));
        stage.Answer();
        Check.That(!stage.Server.HasInvitation && stage.Server is { Section: Section.Chat, SelectedChat.Id: 10 });
        // One that waits goes with the connection.
        stage.Tell(new ChatInvitationEvent(11, 2, "Bob"));
        stage.Tell(new ConnectionEvent("waiting", "x", 1, 2, "lost"));
        Check.That(!stage.Server.HasInvitation);
    }
}

internal sealed class ModerationTests
{
    public void OnlyThoseWhoMayAndNeverOnOneself()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        var (me, bob) = (chat.People.Single(person => person.IsSelf), chat.People.Single(person => !person.IsSelf));
        Check.That(!bob.CanBeKicked(chat) && !bob.CanBeBanned && !bob.CanBeDisconnected);
        stage.Tell(new PrivilegesEvent(["wired.account.chat.kick_users", "wired.account.user.ban_users", "wired.account.user.disconnect_users"]));
        Check.That(bob.CanBeKicked(chat) && bob.CanBeBanned && bob.CanBeDisconnected && !me.CanBeKicked(chat) && !me.CanBeBanned && !me.CanBeDisconnected);
        var act = new ModerationAct(stage.Server, bob, chat, ModerationKind.Ban);
        // He leaves, and his number goes to someone else: the act is about the one who was shown.
        bob.Update(new Person(2, "Zoé", "", false, 0));
        string? told = "?";
        act.Do("  trop de bruit ", BanLength.Day, problem => told = problem);
        var end = DateTimeOffset.FromUnixTimeMilliseconds(stage.Sent<PersonBanCommand>().Until!.Value) - stage.Clock.GetUtcNow();
        Check.That(stage.Sent<PersonBanCommand>() is { Nick: "Bob", Reason: "trop de bruit" } && end == TimeSpan.FromDays(1));
        stage.Answer("user_not_found");
        Check.Same("Reason_user_not_found", told);
        act.Do(new string('x', 900), BanLength.Endless, _ => { });
        Check.That(stage.Sent<PersonBanCommand>() is { Until: null, Reason.Length: ModerationAct.LongestReason });
        new ModerationAct(stage.Server, chat.People[0], chat, ModerationKind.Kick).Do("", BanLength.Hour, _ => { });
        Check.Same(1u, stage.Sent<PersonKickCommand>().Chat);
    }
}

internal sealed class SettingsTests
{
    public void OneNameForAllTheServers()
    {
        using var stage = new Stage(store: new DemoStore());
        Check.That(stage.Model.Save(new ServerDraft { Address = "one.example", Nick = " Rosa " }));
        Check.That(stage.Model.Preferences.Nick == "Rosa" && stage.Store.Servers[^1].Nick.Length == 0, "the first name given is the one used everywhere");
        Check.Same("Rosa", stage.Model.NewDraft().UsualNick);
        var server = stage.Model.Servers[^1];
        server.Connect.Execute(null);
        stage.Model.Preferences = stage.Model.Preferences with { Nick = "Rose", Picture = [1, 2] };
        Check.That(stage.Sent<IdentitySetCommand>().Nick == "Rose" && stage.Sent<IdentityPictureCommand>().Data!.Length == 2);
        var count = stage.Count<IdentitySetCommand>();
        stage.Model.Preferences = stage.Model.Preferences with { HasSound = true };
        Check.That(stage.Count<IdentitySetCommand>() == count && stage.Count<IdentityPictureCommand>() == 1, "nothing is told for a sound");
        // The first server of the demonstration has a name of its own: it keeps it.
        Check.Same("Rose", stage.Store.Preferences.Nick);
    }

    public void APasswordThatMustChange()
    {
        using var stage = new Stage();
        stage.Online();
        Check.That(!stage.Server.MustChangePassword);
        var about = new ServerEvent("X", "", "1", "", 3, 5_000, 0, "c", true, 1, true);
        stage.Tell(about);
        Check.That(stage.Server is { MustChangePassword: true, HasNews: true });
        stage.Tell(about with { PasswordMustChange = false });
        Check.That(stage.Server.MustChangePassword, "a server that tells of itself again does not change that");
        string? told = "?";
        stage.Server.ChangePassword("neuf", problem => told = problem);
        stage.Answer("permission_denied");
        Check.That(told == "Reason_permission_denied" && stage.Server.MustChangePassword);
        stage.Server.ChangePassword("neuf", problem => told = problem);
        stage.Answer();
        Check.That(told is null && !stage.Server.MustChangePassword && System.Text.Encoding.UTF8.GetString(stage.Store.Read(stage.Server.Saved.SecretName)!) == "neuf");
    }

    public void TheApplicationComesBackAsItWas()
    {
        var store = new DemoStore();
        using (var stage = new Stage(store: store))
        {
            stage.Model.Move(stage.Model.Servers[2], -1);
            stage.Model.Move(stage.Model.Servers[0], -1);
            stage.Model.Selected = stage.Model.Servers[1];
            stage.Model.Leaving(new(10, 20, 900, 700, false));
        }
        using var again = new Stage(store: store);
        Check.That(again.Model.Servers[1].Name == "Atelier" && again.Model.Selected == again.Model.Servers[1] && again.Model.Preferences.Window is { Width: 900 });
        again.Model.Leaving(null);
        Check.That(store.Preferences.Window is { Width: 900 }, "put away, it does not say where it was");
    }

    public void WithoutTheLibraryNothingLeadsNowhere()
    {
        var store = new DemoStore();
        using var model = new AppModel(new DemoBridge { Answers = false }, store, store, store, store, new KeyTexts(), new HandThread()) { Obstacle = Obstacle.Missing };
        Check.That(!model.CanConnect && !model.Save(new ServerDraft { Address = "h" }) && store.Servers.Count == 4);
        model.Servers[0].Connect.Execute(null);
        Check.Same(ServerState.Offline, model.Servers[0].State);
    }
}

internal sealed class LateBridgeTests
{
    public void WhatIsAskedWaitsForTheLibrary()
    {
        var (late, real, store) = (new LateBridge(), new DemoBridge(), new DemoStore());
        var thread = new HandThread();
        using var model = new AppModel(late, store, store, store, store, new KeyTexts(), thread);
        model.Start();
        thread.Run();
        var garden = model.Servers[0];
        Check.Same(ServerState.Connecting, garden.State);
        // One changes one's mind before it is there.
        model.Servers[1].Disconnect.Execute(null);
        late.Give(real);
        thread.Run();
        Check.That(garden.IsOnline && garden.Chats[0].People.Count == 6 && model.Servers[1].State == ServerState.Offline);
        garden.Chats[0].Draft = "bonjour";
        garden.Chats[0].Send.Execute(null);
        thread.Run();
        Check.That(garden.Chats[0].Transcript.Lines.Any(line => line.Text == "bonjour" && line.IsOwn) && garden.Chats[0].Draft.Length == 0);
        // Those opened afterwards go straight to it.
        model.Servers[1].Connect.Execute(null);
        thread.Run();
        Check.That(model.Servers[1].IsOnline);
    }

    public void TheLibraryNeverComes()
    {
        var (late, store) = (new LateBridge(), new DemoStore());
        var thread = new HandThread();
        using var model = new AppModel(late, store, store, store, store, new KeyTexts(), thread);
        model.Start();
        model.Obstacle = Obstacle.Missing;
        Check.That(!model.CanConnect && model.Servers.All(server => server.State == ServerState.Offline));
        late.Dispose();
        var tardy = new DemoBridge();
        late.Give(tardy);
        Check.Same(0, tardy.Sent.Count);
    }
}

internal sealed class PostTests
{
    private static BoardsModel Open(Stage stage, params string[] rights)
    {
        stage.Online();
        stage.Tell(new PrivilegesEvent(["wired.account.board.add_reactions", .. rights]));
        stage.Server.Section = Section.Boards;
        stage.Tell(new BoardsEvent([new("News", true, true)]));
        var boards = stage.Server.Boards;
        boards.SelectedBoard = boards.Boards[0];
        var time = stage.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        stage.Tell(new ThreadsEvent("News", [new("t1", "News", "Un", "Me", true, 1, time - 5_000, time - 1_000), new("t2", "News", "Deux", "Bob", false, 0, time - 9_000)], true, true, false));
        boards.SelectedThread = boards.Threads[0];
        stage.Tell(new ThreadPostsEvent("t1", [new("", "", "début\n\n[a](attachment://1)", true, 0, []), new("p", "Bob", "réponse", false, 1, [])], true, true, false));
        return boards;
    }

    public void OnesOwnPostsCanBeChanged()
    {
        using var stage = new Stage();
        var boards = Open(stage, "wired.account.board.edit_own_threads_and_posts", "wired.account.board.delete_all_threads_and_posts");
        var (first, reply) = (boards.Posts[0], boards.Posts[1]);
        Check.That(first is { CanEdit: true, CanDelete: true, HasSubject: true, EditedText: "début" } && reply is { CanEdit: false, CanDelete: true, HasSubject: false });
        first.Edit("Une", "début, corrigé", _ => { });
        Check.That(stage.Sent<ThreadEditCommand>() is { Thread: "t1", Post: null, Subject: "Une", Text: "début, corrigé\n\n[a](attachment://1)" }, "its file stays named");
        string? told = "?";
        reply.Delete(problem => told = problem);
        Check.That(stage.Sent<ThreadDeleteCommand>() is { Thread: "t1", Post: "p" });
        stage.Answer();
        Check.That(told is null && stage.Count<ThreadOpenCommand>() == 2);
        // Changed by its author: the server tells of it as of a reply, but it is not one more.
        boards.SelectedThread = null;
        stage.Clock.Advance(TimeSpan.FromSeconds(5));
        stage.Tell(new ThreadChangedEvent("replied", "t1", "News", "Un", "Bob", 1));
        Check.That(!boards.Threads.Single(thread => thread.Id == "t1").IsUnread);
        stage.Tell(new ThreadChangedEvent("replied", "t1", "News", "Un", "Bob", 2));
        Check.That(boards.Threads.Single(thread => thread.Id == "t1").IsUnread);
    }

    public void ReactionsAreAskedForWhatIsOnScreen()
    {
        using var stage = new Stage();
        var boards = Open(stage);
        Check.Same(0, stage.Count<ThreadReactionsCommand>());
        boards.Posts[1].Show();
        boards.Posts[1].Show();
        Check.That(stage.Count<ThreadReactionsCommand>() == 1 && stage.Sent<ThreadReactionsCommand>() is { Thread: "t1", Post: "p" });
        // The server may write the numbers in another case.
        stage.Tell(new ThreadReactionsEvent("T1", [new("🌱", 1, false, ["Bob"])], "P"));
        stage.Tell(new ThreadReactionChangedEvent("t1", "👏", 1, true, "Zoé"));
        Check.That(boards.Posts[1].Reactions.All.Single().Emoji == "🌱" && boards.Posts[0].Reactions.All.Single().Emoji == "👏");
        boards.Posts[1].Reactions.Toggle("🌱");
        Check.That(stage.Sent<ThreadReactCommand>() is { Emoji: "🌱", Post: "p" });
        // After a cut, they are asked for again.
        stage.Tell(new ConnectionEvent("waiting", "x", 1, 2, "lost"));
        stage.Tell(new ConnectionEvent("online", "x", 0, 0));
        stage.Tell(new PrivilegesEvent(["wired.account.board.add_reactions"]));
        stage.Tell(new ThreadPostsEvent("t1", [new("", "", "début\n\n[a](attachment://1)", true, 0, []), new("p", "Bob", "réponse", false, 1, [])], true, true, false));
        Check.Same(2, stage.Count<ThreadReactionsCommand>());
    }

    public void ReadAndUnreadByHand()
    {
        using var stage = new Stage();
        var boards = Open(stage);
        var other = boards.Threads.Single(thread => thread.Id == "t2");
        boards.SetUnread(other, isUnread: true);
        Check.That(other.IsUnread && boards.Unread >= 1);
        stage.Tell(new ThreadsEvent("News", [new("t2", "News", "Deux", "Bob", false, 0, 1)], true, true, false));
        Check.That(boards.Threads.Single().IsUnread, "however old, and read again from the server");
        boards.MarkAllRead();
        Check.That(boards.Unread == 0 && boards.Threads.All(thread => !thread.IsUnread));
    }

    public void AFolderGoesWhenTheAccountMayMakeSome()
    {
        using var stage = new Stage();
        stage.Online();
        var folder = Directory.CreateTempSubdirectory("wired-tests-");
        try
        {
            var files = stage.Server.Files;
            stage.Tell(new PrivilegesEvent(["wired.account.transfer.upload_files", "wired.account.transfer.upload_anywhere"]));
            string? told = null;
            stage.Model.Told += (text, _) => told = text;
            Check.That(files.CanUpload && !files.CanUploadFolder);
            files.Upload([folder.FullName]);
            Check.That(told == "Reason_permission_denied" && stage.Count<TransferUploadCommand>() == 0);
            stage.Tell(new PrivilegesEvent(["wired.account.transfer.upload_files", "wired.account.transfer.upload_anywhere", "wired.account.file.create_directories"]));
            files.Upload([folder.FullName]);
            Check.That(stage.Sent<TransferUploadCommand>() is { Whole: true, Folder: "/" });
            stage.Tell(new TransferEvent(5, true, "Album", "finished", 0, 30, 30, 0, "", "/Album", null, 3, 2, 1));
            Check.That(stage.Server.Transfers.All.Single().Detail.StartsWith("Transfer_WholeSentPart(2", StringComparison.Ordinal));
        }
        finally { folder.Delete(); }
    }
}

internal sealed class SearchTests
{
    private static FileEntry File(string path) => new(path, path.Split('/')[^1], "file", 10, 0, true, true, 1_000);

    public void AFileFoundAndItsFolder()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Server.Section = Section.Files;
        var files = stage.Server.Files;
        stage.Tell(new FilesEvent("/", [File("/a.txt")], true, true, false));
        files.Find("photo");
        Check.That(!files.CanSearch && !files.IsSearching, "this account may not");
        stage.Tell(new PrivilegesEvent(["wired.account.file.search_files", "wired.account.transfer.download_files", "wired.account.transfer.upload_files", "wired.account.transfer.upload_anywhere"]));
        files.Find(" photo ");
        Check.That(stage.Sent<FilesSearchCommand>().Text == "photo" && files.Entries.Count == 0 && files.Shelf.Text == "Shelf_Loading" && !files.CanUpload);
        stage.Tell(new FilesFoundEvent("other", [File("/x")], true, true, false));
        // The folder changes meanwhile: the results stay.
        stage.Tell(new FilesEvent("/", [File("/b.txt")], true, true, false));
        stage.Tell(new FilesFoundEvent("photo", [File("/Été/photo.jpg")], true, true, false));
        Check.That(files.Entries.Single() is { Place: "/Été", DetailText: "/Été", CanPreview: true });
        files.ShowPlace(files.Entries[0]);
        Check.That(!files.IsSearching && files.Path == "/Été" && stage.Sent<FilesListCommand>().Path == "/Été");
        // Begun while the folder was still coming: it is asked for again on the way back.
        var lists = stage.Count<FilesListCommand>();
        files.Find("rien");
        files.Find("");
        Check.That(stage.Count<FilesListCommand>() == lists + 1);
        files.Find("rien");
        stage.Tell(new FilesFoundEvent("rien", [], true, true, false));
        Check.That(files.Shelf.Text!.StartsWith("File_NotFoundFor(", StringComparison.Ordinal));
        files.Find("");
        Check.That(!files.IsSearching);
    }

    public void APreviewIsGivenOnce()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Server.Section = Section.Files;
        var files = stage.Server.Files;
        stage.Tell(new FilesEvent("/", [File("/a.txt"), File("/b.zip"), File("/c.png") with { Size = 50_000_000 }], true, true, false));
        Check.Same("a.txt", string.Join(' ', files.Entries.Where(file => file.CanPreview).Select(file => file.Name)));
        var told = new List<string>();
        void Keep(byte[]? data, string? problem) => told.Add(problem ?? $"{data!.Length}");
        files.Preview(files.Entries[0], Keep);
        stage.Tell(new FilesPreviewedEvent("/other", [1]));
        stage.Tell(new FilesPreviewedEvent("/a.txt", [1, 2]));
        stage.Answer();
        files.Preview(files.Entries[0], Keep);
        stage.Answer("permission_denied");
        files.Preview(files.Entries[0], Keep);
        stage.Tell(new ConnectionEvent("waiting", "x", 1, 2, "lost"));
        Check.Same("2|Reason_permission_denied|Reason_not_connected", string.Join('|', told));
    }

    public void APostFoundOpensItsThread()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Tell(new PrivilegesEvent(["wired.account.board.search_boards"]));
        stage.Server.Section = Section.Boards;
        var boards = stage.Server.Boards;
        stage.Tell(new BoardsEvent([new("News", true, true), new("Old", true, true)]));
        boards.Find("ail");
        stage.Tell(new BoardsFoundEvent("ail", [new("Old", "T9", "Semis", "Bob", 1, "de l’ail")]));
        Check.That(boards.IsSearching && boards.Hits.Single().Subject == "Semis");
        boards.Open(boards.Hits[0]);
        Check.That(boards.SelectedBoard?.Path == "Old" && boards.SelectedThread is null, "its threads are read first");
        stage.Tell(new ThreadsEvent("Old", [new("t8", "Old", "Autre", "Bob", false, 0, 2), new("t9", "Old", "Semis", "Bob", false, 0, 1)], true, true, false));
        Check.Same("t9", boards.SelectedThread?.Id);
        boards.Find("");
        Check.That(!boards.IsSearching && boards.SelectedThread is not null);
    }
}

internal sealed class DemonstrationTests
{
    public void TheNewScreensInTheDemonstration()
    {
        using var stage = new Stage(answers: true);
        stage.Model.Start();
        stage.Thread.Run();
        var server = stage.Server;
        var liked = server.Chats[0].Transcript.Lines.First(line => line.Reactions is { HasAny: true }).Reactions!;
        Check.That(liked.All.Count == 2 && liked.CanReact);
        liked.Toggle("🍵");
        stage.Thread.Run();
        Check.That(liked.All.Single(chip => chip.IsOwn).Count == 3);
        liked.Toggle("❤️");
        stage.Thread.Run();
        Check.That(liked.All.Single(chip => chip.IsOwn) is { Emoji: "❤️", Count: 2 }, "another takes the place of the first");

        server.CreatePrivate(server.Chats[0].People.Single(person => person.Nick == "Oskar"));
        stage.Thread.Run();
        for (var step = 0; step < 8; step++) stage.Thread.Advance(0.5);
        Check.That(server.SelectedChat is { IsPrivate: true, Name: "Chat_PrivateWith(Oskar)" } && server.SelectedChat.Transcript.Lines[^1].Nick == "Oskar");
        for (var step = 0; step < 60; step++) stage.Thread.Advance(0.5);
        Check.That(server.HasInvitation);
        server.Invitation!.Accept.Execute(null);
        stage.Thread.Run();
        Check.That(server.SelectedChat is { IsPrivate: true, Name: "Chat_PrivateWith(Théo)" });

        server.Section = Section.Boards;
        stage.Thread.Run();
        var boards = server.Boards;
        boards.SelectedBoard = boards.Boards.First(board => board.Name == "Jardin");
        stage.Thread.Run();
        string? problem = "?";
        boards.Start("Mon plan", "Premier jet", boards.NewFiles(), told => problem = told);
        stage.Thread.Run();
        boards.SelectedThread = boards.Threads.Single(thread => thread.Subject == "Mon plan");
        stage.Thread.Run();
        boards.Posts[0].Edit("Mon beau plan", "Au propre", told => problem = told);
        stage.Thread.Run();
        Check.That(problem is null && boards.Posts[0].Text == "Au propre" && boards.SelectedThread!.Subject == "Mon beau plan");
        boards.Posts[0].Delete(_ => { });
        stage.Thread.Run();
        Check.That(boards.Threads.All(thread => thread.Subject != "Mon beau plan") && boards.SelectedThread is null);
    }
}
