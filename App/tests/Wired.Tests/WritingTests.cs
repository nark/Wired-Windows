using Wired.Bridge;
using Wired.ViewModels;
using Wired.ViewModels.Demo;

namespace Wired.Tests;

/// <summary>The writing bar, the emojis, the absent, what is joined at the start, the history.</summary>
internal sealed class WritingTests
{
    private static string Seen(Writing.Written made) => $"{made.Text[..made.Start]}<{made.Text.Substring(made.Start, made.Length)}>{made.Text[(made.Start + made.Length)..]}";

    public void MarksAroundWhatIsSelected()
    {
        Check.Same("un **<deux>** trois", Seen(Writing.Wrap("un deux trois", 3, 4, "**", "x")));
        Check.Same("un **<deux>** trois", Seen(Writing.Wrap("un deux trois", 3, 5, "**", "x")));
        Check.Same("un <deux> trois", Seen(Writing.Wrap("un **deux** trois", 5, 4, "**", "x")));
        Check.Same("un **<texte>**", Seen(Writing.Wrap("un ", 3, 0, "**", "texte")));
        // Italic inside bold is put, not taken off.
        Check.Same("***<deux>***", Seen(Writing.Wrap("**deux**", 2, 4, "*", "x")));
        Check.Same("*<texte>*", Seen(Writing.Wrap("", 9, 9, "*", "texte")));
        Check.Same("un [deux](<https://>) trois", Seen(Writing.Link("un deux trois", 3, 4, "nom")));
        Check.Same("[<nom>](https://example.org)", Seen(Writing.Link("https://example.org", 0, 19, "nom")));
        Check.Same("![<image>](https://example.org/a.png)", Seen(Writing.Link("https://example.org/a.png", 0, 25, "image", isPicture: true)));
        Check.Same("a\n<> b\n> c>\nd", Seen(Writing.Lines("a\nb\nc\nd", 2, 3, "> ")));
        Check.Same("a\n<b\nc>\nd", Seen(Writing.Lines("a\n> b\n> c\nd", 2, 7, "> ")));
        Check.Same("<- >", Seen(Writing.Lines("", 0, 0, "- ")));
        Check.Same("a\n<- >", Seen(Writing.Lines("a\n", 2, 0, "- ")));
    }

    public void EmojisAreFoundInBothLanguages()
    {
        foreach (var (word, emoji) in new[] { ("cœur", "❤️"), ("coeur", "❤️"), ("heart", "❤️"), ("feu", "🔥"), ("fire", "🔥"), ("etoile", "⭐"), ("cafe", "☕"), ("chat", "🐱"), ("drapeau", "🏁"), ("pouce", "👍") })
            Check.That(Emojis.Find(word).Any(found => found.Text == emoji), $"{word}: {string.Concat(Emojis.Find(word).Select(found => found.Text))}");
        Check.That(Emojis.Find("").Count == 0 && Emojis.Find("zzzz").Count == 0 && Emojis.Kinds.Count == 9 && Emojis.Kinds.All(kind => kind.All.Count > 80));
        // Every usual one is known by its words, and each can be sent.
        Check.That(ReactionsModel.Usual.All(emoji => Emojis.Of(emoji).Words != emoji), string.Concat(ReactionsModel.Usual.Where(emoji => Emojis.Of(emoji).Words == emoji)));
        foreach (var emoji in Emojis.Kinds.SelectMany(kind => kind.All)) Check.That(System.Text.Encoding.UTF8.GetByteCount(emoji.Text) <= 32 && emoji.Words.Length > 0, emoji.Text);
    }

    public void TheAbsentStandUnderThePresent()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        var told = 0;
        void Told() => told++;
        chat.AbsentChanged += Told;
        stage.Tell(new AbsentEvent([new("zoe", "Zoé"), new("bob", "Bob")]));
        Check.That(told > 0 && chat.Absent is [{ Nick: "Zoé", User: null, Login: "zoe" }], "someone of that name is there");
        stage.Tell(new ChatPersonEvent(1, "left", Stage.Bob, false));
        Check.Same("Bob Zoé", string.Join(' ', chat.Absent.Select(person => person.Nick)));
        chat.WriteTo(chat.Absent[0]);
        Check.That(stage.Sent<ConversationOpenAccountCommand>() is { Login: "bob" });
        chat.AbsentChanged -= Told;
        stage.Tell(new ConnectionEvent("waiting", "x", 1, 3, "closed"));
        Check.Same(0, chat.Absent.Count);
    }

    public void ChatsAreJoinedWithTheConnection()
    {
        var store = new DemoStore();
        using (var stage = new Stage(store: store))
        {
            stage.Online();
            var other = stage.Server.Chats[1];
            Check.That(!stage.Server.Chats[0].CanJoinAtStart && other is { CanJoinAtStart: true, JoinsAtStart: false } && stage.Count<ChatJoinCommand>() == 0);
            other.JoinsAtStart = true;
        }
        using var again = new Stage(store: store);
        again.Online();
        Check.That(again.Count<ChatJoinCommand>() == 1 && again.Sent<ChatJoinCommand>().Chat == 2);
        // Told of again, or left meanwhile: not a second time.
        again.Tell(new ChatsEvent([new(1, "Main", true, false, false), new(2, "Other", false, false, false)]));
        Check.Same(1, again.Count<ChatJoinCommand>());
        again.Tell(new ConnectionEvent("waiting", "x", 1, 3, "closed"));
        again.Tell(new ConnectionEvent("online", "x", 0, 0));
        again.Tell(new ChatsEvent([new(1, "Main", true, false, false), new(2, "Other", false, false, false)]));
        Check.Same(2, again.Count<ChatJoinCommand>());
        again.Server.Chats[1].JoinsAtStart = false;
        Check.Same(0, again.Model.Preferences.JoinedAtStart.Count);
    }

    public void TheHistoryDayByDay()
    {
        var store = new DemoStore();
        using var stage = new Stage(store: store);
        stage.Model.Preferences = stage.Model.Preferences with { KeepsChats = true };
        stage.Online();
        var server = stage.Server.Saved.Id;
        for (var day = 1; day <= 3; day++) store.SaveChatDay(server, "chat-2", new(2026, 12, day), [new("Zoé", $"jour {day}", false, false, 1_000 * day), new("Bob", day == 2 ? "le citron" : "rien", false, false, 1_001 * day)]);
        var archive = new ArchiveModel(stage.Model, stage.Server, 2);
        stage.Thread.Run();
        Check.That(archive.Room is { Chat: 2, Name: "Other" } && archive.Days.Count == 3 && archive.Day!.Day == new DateOnly(2026, 12, 3) && archive.Lines.Count == 2 && archive.Text is null, $"{archive.Days.Count} {archive.Room}");
        archive.Find("citron");
        stage.Thread.Run();
        Check.That(archive.Days is [{ Found: 1 }] && archive.Lines[1] is { IsFound: true } found && found.Pieces.Any(piece => piece.Style.HasFlag(TextStyle.Found)) && !archive.Lines[0].IsFound);
        archive.Find("introuvable");
        stage.Thread.Run();
        Check.That(archive is { Days.Count: 0, Lines.Count: 0, Text: "Archive_NotFound(introuvable)" }, archive.Text);
        archive.Find("");
        archive.Room = archive.Rooms.First(room => room.Chat == 1 && room.Server == stage.Server);
        stage.Thread.Run();
        Check.Same("Archive_None", archive.Text);
    }

    public void WidthsAreKept()
    {
        using var stage = new Stage();
        Check.That(stage.Model.WidthOf("chats") is null);
        stage.Model.KeepWidth("chats", 243.4);
        Check.That(stage.Model.WidthOf("chats") == 243 && stage.Store.Preferences.Widths.Count == 1);
        stage.Model.KeepWidth("chats", null);
        Check.Same(0, stage.Store.Preferences.Widths.Count);
    }

    public void FilesOfAPostAreChanged()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Tell(new PrivilegesEvent(["wired.account.board.read_boards", "wired.account.board.edit_own_threads_and_posts", "wired.account.attachment.upload"]));
        stage.Server.Section = Section.Boards;
        stage.Tell(new BoardsEvent([new("A", true, true)]));
        stage.Tell(new ThreadsEvent("A", [new("t", "A", "sujet", "Me", true, 0, 1, Emojis: ["👍"])], true, true, false));
        var boards = stage.Server.Boards;
        boards.SelectedBoard = boards.Boards[0];
        Check.That(boards.Threads[0] is { Emojis: "👍", HasEmojis: true });
        boards.SelectedThread = boards.Threads[0];
        Attachment one = new("11", "a.png", "image/png", 5, "x", false), two = new("22", "b.txt", "text/plain", 5, "y", false);
        stage.Tell(new ThreadPostsEvent("t", [new("", "", "texte\n\n![a.png](attachment://11)\n[b.txt](attachment://22)", true, 1, [one, two])], true, true, false));
        var post = boards.Posts[0];
        // Only the text: nothing is said of the files.
        post.Edit("sujet", "autre", _ => { }, post.Raw.Attachments);
        Check.That(stage.Sent<ThreadEditCommand>() is { Keep: null, Files: null } same && same.Text.Contains("attachment://11", StringComparison.Ordinal) && same.Text.Contains("attachment://22", StringComparison.Ordinal));
        post.Edit("sujet", "autre", _ => { }, [two]);
        Check.That(stage.Sent<ThreadEditCommand>() is { Keep: ["22"] } less && !less.Text.Contains("attachment://11", StringComparison.Ordinal) && less.Text.Contains("attachment://22", StringComparison.Ordinal));
        // None is left: an empty list, which is not nothing.
        post.Edit("sujet", "autre", _ => { }, []);
        Check.That(stage.Sent<ThreadEditCommand>() is { Keep.Count: 0, Text: "autre" });
        // Reactions of others show in the list, and are news.
        stage.Server.Section = Section.Chat;
        boards.MarkAllRead();
        stage.Tell(new ThreadReactionChangedEvent("t", "🎉", 1, true, "Bob"));
        Check.That(boards.Threads[0] is { Emojis: "👍🎉", IsUnread: true } && boards.Unread == 1);
        stage.Tell(new ThreadReactionChangedEvent("t", "👍", 0, false, "Bob"));
        Check.Same("🎉", boards.Threads[0].Emojis);
    }
}
