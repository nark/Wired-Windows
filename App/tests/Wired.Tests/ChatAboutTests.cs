using System.Text.Json;
using Wired.Bridge;
using Wired.ViewModels;
using Wired.ViewModels.Demo;

namespace Wired.Tests;

/// <summary>Chat about a thread, a post, a file or a folder: the link said, as every Wired client reads it, and the cards it becomes.</summary>
internal sealed class ChatAboutTests
{
    private const string Thread = "1F2E3D4C-0000-4000-8000-000000000001", Post = "9A8B7C6D-0000-4000-8000-000000000002", Board = "Old Macs/Classic";

    /// <summary>The cases of WiredSwift (Tests/WiredSwiftTests/Fixtures/links.json): the contract between the clients.</summary>
    private static JsonElement Cases()
    {
        var path = Path.Combine(Repository.Root, "App", "tests", "Wired.Tests", "Fixtures", "links.json");
        return File.Exists(path) ? JsonDocument.Parse(File.ReadAllText(path)).RootElement : throw new SkippedException("links.json is not here");
    }

    private static string? Of(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public void LinksAreReadAsByEveryClient()
    {
        var count = 0;
        foreach (var item in Cases().GetProperty("links").EnumerateArray())
        {
            var text = Of(item, "text")!;
            var link = SharedLink.Parse(text);
            count++;
            if (item.GetProperty("target").ValueKind == JsonValueKind.Null) { Check.That(link is null, text); continue; }
            Check.That(link is not null, text);
            var target = item.GetProperty("target");
            Check.Same(Of(item, "server"), link!.Server);
            Check.Same(Of(target, "board"), link.Board);
            Check.Same(Of(target, "thread"), link.Thread);
            Check.Same(Of(target, "post"), link.Post);
            Check.Same(Of(target, "path"), link.Path);
            Check.Same(Of(item, "string"), link.ToString());
        }
        Check.That(count > 10);
    }

    public void LinesAreWrittenAsByEveryClient()
    {
        foreach (var item in Cases().GetProperty("lines").EnumerateArray())
            Check.Same(Of(item, "line"), SharedLink.Line(Of(item, "title"), SharedLink.Parse(Of(item, "link")!)!));
    }

    public void MessagesAreCutAsByEveryClient()
    {
        foreach (var item in Cases().GetProperty("pieces").EnumerateArray())
        {
            var found = SharedLink.Pieces(Of(item, "message")!);
            var wanted = item.GetProperty("pieces").EnumerateArray().ToList();
            Check.Same(wanted.Count, found.Count);
            foreach (var (piece, expected) in found.Zip(wanted))
            {
                Check.Same(Of(expected, "text"), piece.Text);
                Check.Same(Of(expected, "title"), piece.Title);
                Check.Same(Of(expected, "link"), piece.Link?.ToString());
            }
        }
    }

    public void WhatIsSharedGoesByItsTitle()
    {
        var texts = new KeyTexts();
        Check.Same("Have a look Mac SE", SharedLink.ByTitle($"Have a look\nMac SE — wired3:///?board=Restoration&thread={Thread}", texts));
        Check.Same("a.pdf", SharedLink.ByTitle("wired3:///Archives/a.pdf", texts));
        // Another server: said as it is.
        Check.Same($"X — wired3://example.org/?thread={Thread}", SharedLink.ByTitle($"X — wired3://example.org/?thread={Thread}", texts));
        Check.Same("Hello world photo.jp…", SharedLink.Excerpt("**Hello** world\n> quoted\n[photo.jpg](attachment://123)\nand more text", 20));
    }

    private static ChatModel Boards(Stage stage)
    {
        var main = stage.Online();
        stage.Tell(new PrivilegesEvent(["wired.account.board.read_boards", "wired.account.transfer.download_files", "wired.account.file.get_info"]));
        stage.Tell(new BoardsEvent([new(Board, true, true)]));
        stage.Tell(new ThreadsEvent(Board, [new(Thread, Board, "Mac SE", "Bob", false, 2, 1_000)], true, true, false));
        return main;
    }

    private static SharedCard CardOf(ChatModel chat)
    {
        var line = chat.Transcript.Lines.Last(line => line.Said is not null);
        Check.That(line.HasParts);
        return line.Parts.OfType<SharedCard>().Single();
    }

    /// <summary>The pictures of the website show it: the demonstration answers what the card asks.</summary>
    public void TheDemonstrationSharesAThreadInItsChat()
    {
        var (store, thread) = (new DemoStore(), new HandThread());
        using var model = new AppModel(new DemoBridge { IsQuiet = true }, store, store, store, store, new KeyTexts(), thread);
        model.Start();
        thread.Run();
        var card = model.Servers[0].Chats[0].Transcript.Lines.SelectMany(line => line.Parts.OfType<SharedCard>()).Single();
        thread.Run();
        Check.That(card is { State: CardState.Thread, HasTrail: true, HasDetail: true } && card.Replies.Length > 0 && card.Heading.Contains("Théo", StringComparison.Ordinal), $"{card.State} {card.Heading}");
    }

    public void AThreadSaidInAChatIsACard()
    {
        using var stage = new Stage();
        var main = Boards(stage);
        stage.Tell(Stage.Said($"Look\nMac SE — wired3:///?board=Old%20Macs/Classic&thread={Thread}"));
        var line = main.Transcript.Lines.Last(line => line.Said is not null);
        // The words in the bubble, the thread as a card, and the address nowhere.
        Check.Same("Look", string.Concat(line.Pieces.Select(piece => piece.Text)));
        var card = CardOf(main);
        Check.That(card.IsLoading);
        Check.Same(Thread, stage.Sent<ThreadOpenCommand>().Thread);
        stage.Tell(new ThreadPostsEvent(Thread, [new("", "", "**Hello** world\n> quoted", false, 1_000, []), new(Post, "Léa", "Yes", false, 2_000, [])], true, true, false));
        stage.Answer();
        Check.Same(CardState.Thread, card.State);
        Check.Same("Old Macs › Classic › Mac SE", card.Trail);
        Check.That(card.Heading.StartsWith("Card_ThreadBy(Bob,", StringComparison.Ordinal), card.Heading);
        Check.Same("Hello world", card.Detail);
        Check.Same("Board_Replies(2)", card.Replies);
        Check.That(card.CanOpen);
        Check.Same($"wired3://{stage.Server.Address}/?board=Old%20Macs/Classic&thread={Thread}", card.LinkText);
        // Opened: the boards, on that thread.
        card.Open();
        Check.Same(Section.Boards, stage.Server.Section);
        Check.Same(Thread, stage.Server.Boards.SelectedThread?.Id);
    }

    public void APostThatIsGoneOrABoardThatIsNotReadIsSaidSo()
    {
        using var stage = new Stage();
        var main = Boards(stage);
        stage.Tell(Stage.Said($"Mac SE — wired3:///?board=Old%20Macs/Classic&thread={Thread}&post={Post}"));
        var gone = CardOf(main);
        stage.Tell(new ThreadPostsEvent(Thread, [new("", "", "Hello", false, 1_000, [])], true, true, false));
        stage.Answer();
        Check.Same(CardState.Gone, gone.State);
        Check.Same("Card_PostGone", gone.Heading);
        Check.Same("Mac SE", gone.Detail);
        Check.That(!gone.CanOpen);
        stage.Tell(Stage.Said($"Secret — wired3:///?board=Staff&thread={Thread.Replace('1', '2')}"));
        var closed = CardOf(main);
        Check.Same(CardState.NotAllowed, closed.State);
        Check.Same("Card_NotAllowedBoard", closed.Detail);
    }

    public void AFileIsFoundInItsFolderWhenItsInformationIsRefused()
    {
        using var stage = new Stage();
        var main = Boards(stage);
        stage.Tell(Stage.Said("wired3:///Archives/a%20b.pdf"));
        var card = CardOf(main);
        Check.Same("a b.pdf", card.Heading);
        Check.Same("/Archives/a b.pdf", stage.Sent<FilesDetailsCommand>().Path);
        stage.Answer("permission_denied");
        Check.Same("/Archives", stage.Sent<FilesListCommand>().Path);
        stage.Tell(new FilesEvent("/Archives", [new("/Archives/a b.pdf", "a b.pdf", "file", 2_048, 0, true, false)], true, true, false));
        stage.Answer();
        Check.Same(CardState.File, card.State);
        Check.That(card.Detail.EndsWith(" · /Archives", StringComparison.Ordinal), card.Detail);
        Check.That(card.CanDownload);
        card.Download("C:\\Downloads");
        Check.Same("/Archives/a b.pdf", stage.Sent<TransferDownloadCommand>().Path);
        // Not there at all.
        stage.Tell(Stage.Said("wired3:///Archives/c.pdf"));
        var gone = CardOf(main);
        stage.Answer("file_not_found");
        Check.Same(CardState.Gone, gone.State);
        Check.Same("Card_FileGone", gone.Heading);
    }

    public void ChatSaysTheWordsThenTheLineWhereItWasAsked()
    {
        using var stage = new Stage();
        var main = Boards(stage);
        var about = new ChatAbout(stage.Server, new SharedItem(SharedKind.File, "a.pdf", SharedLink.ToFile("/Archives/a.pdf"))) { Comment = " Have a look " };
        // The main chat alone: by the name of what it is.
        Check.That(about.Places is [{ Kind: ChatAboutKind.PublicChat, Chat: 1, Label: "Chat_PublicChat" }, { Kind: ChatAboutKind.NewPrivateChat }, { Kind: ChatAboutKind.PrivateMessage }]);
        Check.Same("Chat_AboutFile", about.Title);
        Check.Same("Chat_FileNotSent", about.Explanation);
        string? told = "nothing yet";
        about.Send(problem => told = problem);
        Check.Same("Have a look\na.pdf — wired3:///Archives/a.pdf", stage.Sent<ChatSayCommand>().Text);
        stage.Answer();
        Check.That(told is null);
        Check.Same(Section.Chat, stage.Server.Section);
        Check.That(stage.Server.SelectedChat == main);
    }

    public void TheAuthorIsAskedFirst()
    {
        using var stage = new Stage();
        Boards(stage);
        var about = new ChatAbout(stage.Server, new SharedItem(SharedKind.Post, "Mac SE", SharedLink.ToThread(Board, Thread, Post), "Bob"));
        Check.Same("Chat_AboutPost", about.Title);
        Check.That(about.Invited is [{ Nick: "Bob" }] && about.Recipient?.Nick == "Bob" && !about.CanInvite);
        about.Place = about.Places.First(place => place.Kind == ChatAboutKind.NewPrivateChat);
        Check.That(about.ShowsInvited && about.CanSend);
        about.Uninvite(about.Invited[0]);
        Check.That(!about.CanSend);
        about.Place = about.Places.First(place => place.Kind == ChatAboutKind.PrivateMessage);
        Check.That(about.ShowsRecipient && about.CanSend);
        about.Send(_ => { });
        Check.Same(2u, stage.Sent<ConversationOpenCommand>().User);
        stage.Tell(new ConversationEvent("c", "Bob", "connected", null, 2));
        stage.Answer();
        Check.Same($"Mac SE — wired3:///?board=Old%20Macs/Classic&thread={Thread}&post={Post}", stage.Sent<ConversationSendCommand>().Text);
    }

    /// <summary>A new private chat: the server gives a message only to those there, so it waits in the field for the invited.</summary>
    private static (Stage Stage, ChatModel Chat) Invited()
    {
        var stage = new Stage();
        Boards(stage);
        var about = new ChatAbout(stage.Server, new SharedItem(SharedKind.Thread, "Mac SE", SharedLink.ToThread(Board, Thread, null), "Bob"));
        about.Place = about.Places.First(place => place.Kind == ChatAboutKind.NewPrivateChat);
        string? told = "nothing yet";
        about.Send(problem => told = problem);
        stage.Tell(new ChatsEvent([new(1, "Main", true, false, false), new(2, "Other", false, false, false), new(3, "", true, false, false, null, true)]));
        stage.Tell(new ChatPeopleEvent(3, [Stage.Me]));
        stage.Answer();
        Check.That(told is null);
        var chat = stage.Server.Chats.First(chat => chat.Id == 3);
        Check.Same(2u, stage.Sent<ChatInviteCommand>().User);
        Check.That(stage.Server.SelectedChat == chat);
        return (stage, chat);
    }

    public void ANewPrivateChatWaitsForTheInvitedThenSpeaks()
    {
        var (stage, chat) = Invited();
        using var _ = stage;
        var line = $"Mac SE — wired3:///?board=Old%20Macs/Classic&thread={Thread}";
        Check.Same(line, chat.Draft);
        stage.Thread.Advance(5);
        Check.Same(0, stage.Count<ChatSayCommand>());
        stage.Tell(new ChatPeopleEvent(3, [Stage.Me, Stage.Bob]));
        stage.Thread.Advance(1);
        Check.Same(line, stage.Sent<ChatSayCommand>().Text);
        Check.Same(3u, stage.Sent<ChatSayCommand>().Chat);
        stage.Answer();
        Check.Same("", chat.Draft);
    }

    public void NobodyCameOrTheWordsChangedTheyStayInTheField()
    {
        var (stage, chat) = Invited();
        using (stage)
        {
            // Said no: everyone has answered, and nobody is there to read.
            stage.Tell(new ChatDeclinedEvent(3, "Bob"));
            stage.Thread.Advance(1);
            Check.Same(0, stage.Count<ChatSayCommand>());
            Check.That(chat.Draft.Length > 0);
        }
        var (again, other) = Invited();
        using (again)
        {
            other.Draft += " and more";
            again.Tell(new ChatPeopleEvent(3, [Stage.Me, Stage.Bob]));
            again.Thread.Advance(1);
            Check.Same(0, again.Count<ChatSayCommand>());
        }
        var (late, waiting) = Invited();
        using (late)
        {
            // Nobody answered in time.
            late.Thread.Advance(91);
            Check.Same(0, late.Count<ChatSayCommand>());
            Check.That(waiting.Draft.Length > 0);
        }
    }

    public void APrivateMessageListShowsTheTitle()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Tell(new ConversationMessageEvent("c", "m", "Bob", "wired3:///Archives/a.pdf", false, 1_000, false, false, true, []));
        Check.Same("a.pdf", stage.Server.Messages.All[0].Preview);
    }
}
