using Wired.Bridge;
using Wired.ViewModels;
using Wired.ViewModels.Demo;

namespace Wired.Tests;

internal sealed class TranscriptTests
{
    private static string Shape(ChatModel chat) => string.Join(' ', chat.Transcript.Lines.Select(line => line.Kind switch
    {
        LineKind.Day => "day", LineKind.Unread => "new", LineKind.Notice => "notice", LineKind.Action => "action",
        _ => (line.IsOwn ? "own" : "their") + (line.JoinsAbove ? "^" : "") + (line.JoinsBelow ? "v" : ""),
    }));

    public void MessagesOfOnePersonTouch()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        stage.Tell(Stage.Said("1"));
        stage.Tell(Stage.Said("2", time: 60_000));
        stage.Tell(Stage.Said("3", time: 120_000));
        // Too late, another person, another name, and what one says oneself.
        stage.Tell(Stage.Said("4", time: 900_000));
        stage.Tell(Stage.Said("5", by: Stage.Bob with { Nick = "Bobby" }, time: 900_000));
        stage.Tell(Stage.Said("6", by: Stage.Me, time: 900_000, own: true));
        stage.Tell(Stage.Said("7", by: Stage.Me, time: 901_000, own: true));
        Check.Same("day theirv their^v their^ their their ownv own^", Shape(chat));
        var lines = chat.Transcript.Lines;
        Check.Same("False False False True", string.Join(' ', lines.Skip(1).Take(3).Select(line => line.ShowsPortrait).Prepend(lines[0].ShowsPortrait)));
        Check.That(lines[1].ShowsHeading && !lines[2].ShowsHeading && !lines[^1].ShowsPortrait);
        // Something between two of them: they no longer touch.
        stage.Tell(new ChatPersonEvent(1, "joined", new(9, "Zoé", "", false, 0), false));
        stage.Tell(Stage.Said("8", by: Stage.Me, time: 902_000, own: true));
        Check.That(Shape(chat).EndsWith("ownv own^ notice own", StringComparison.Ordinal), Shape(chat));
    }

    public void DaysAreNamed()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        const long day = 86_400_000;
        foreach (var (text, time) in new[] { ("a", -400 * day), ("b", -20 * day), ("c", -day), ("d", 0L), ("e", 1L) }) stage.Tell(Stage.Said(text, time: time));
        var days = chat.Transcript.Lines.Where(line => line.Kind == LineKind.Day).Select(line => line.Text).ToList();
        Check.Same(4, days.Count);
        Check.That(days[0].Contains("2025", StringComparison.Ordinal) && !days[1].Contains("2026", StringComparison.Ordinal), string.Join(" | ", days));
        Check.Same("Day_Yesterday Day_Today", string.Join(' ', days.Skip(2)));
        // Midnight goes by while the window is open.
        stage.Thread.Advance(24 * 3_600);
        Check.Same("Day_Yesterday", chat.Transcript.Lines.Last(line => line.Kind == LineKind.Day).Text);
    }

    public void PeopleWhoComeTogetherShareALine()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        foreach (var id in new uint[] { 10, 11, 12, 13, 14, 15 }) stage.Tell(new ChatPersonEvent(1, "joined", new(id, $"P{id}", "", false, 0), false));
        Check.Same(2, chat.Transcript.Lines.Count);
        Check.Same("Chat_joined_many(List_And(P10, P11, P12,List_Others(3)))", chat.Transcript.Lines[1].Text);
        stage.Tell(new ChatPersonEvent(1, "left", new(10, "P10", "", false, 0), false));
        Check.Same("Chat_left(P10)", chat.Transcript.Lines[^1].Text);
        stage.Tell(new ChatPersonEvent(1, "left", new(9, "Me", "", false, 0), true));
        Check.Same(3, chat.Transcript.Lines.Count, "one's own former session is not news");
        stage.Tell(new ChatPersonEvent(1, "kicked", Stage.Bob, false, "Me", "noise"));
        Check.Same("Chat_kicked_by(Bob,Me) — noise", chat.Transcript.Lines[^1].Text);
    }

    public void PeopleStayInOrder()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        foreach (var (id, nick) in new[] { (5u, "zoé"), (6u, "Anna"), (7u, "élise") }) stage.Tell(new ChatPersonEvent(1, "joined", new(id, nick, "", false, 0), false));
        Check.Same("Me Bob zoé Anna élise", string.Join(' ', chat.People.Select(person => person.Nick)));
        stage.Tell(new ChatPersonEvent(1, "changed", Stage.Bob with { Nick = "Zut", Idle = true }, false));
        Check.Same("Me Zut zoé Anna élise", string.Join(' ', chat.People.Select(person => person.Nick)));
        Check.Same("Chat_Renamed(Bob,Zut)", chat.Transcript.Lines[^1].Text);
        // Twice there, once in the list.
        stage.Tell(new ChatPersonEvent(1, "joined", new(6, "Anna", "", false, 0), false));
        Check.Same(5, chat.People.Count);
    }

    public void ALongChatDoesNotFillTheMemory()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        for (var index = 0; index < 5_000; index++) stage.Tell(Stage.Said($"{index}"));
        Check.That(chat.Transcript.Count is >= Transcript.Maximum and <= Transcript.Maximum * 11 / 10 + 3 && chat.Transcript.Lines.Count <= Transcript.Page * 5 + 2);
        Check.Same("4999", chat.Transcript.Lines[^1].Text);
        Check.That(chat.Transcript.Lines[0].Kind == LineKind.Day && !chat.Transcript.Lines[1].JoinsAbove);
    }

    public void TheMarkOfWhatIsNew()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        stage.Tell(Stage.Said("read"));
        stage.Model.IsActive = false;
        stage.Tell(Stage.Said("1"));
        stage.Tell(Stage.Said("2"));
        Check.Same("day their new theirv their^", Shape(chat));
        stage.Model.IsActive = true;
        Check.That(chat.Unread == 0 && Shape(chat).Contains("new", StringComparison.Ordinal), "read, one still sees where one was");
        stage.Model.IsActive = false;
        stage.Tell(Stage.Said("3"));
        Check.Same("day theirv their^v their^ new their", Shape(chat));
        stage.Tell(Stage.Said("mine", by: Stage.Me, own: true));
        Check.That(!Shape(chat).Contains("new", StringComparison.Ordinal));
    }

    public void AScreenReaderHearsWhoSaysWhat()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        stage.Tell(Stage.Said("salut"));
        stage.Tell(Stage.Said("oui", by: Stage.Me, own: true));
        Check.That($"{chat.Transcript.Lines[1]}".StartsWith("Line_Spoken(Bob,", StringComparison.Ordinal) && $"{chat.Transcript.Lines[2]}".StartsWith("Line_Spoken(Line_You,", StringComparison.Ordinal));
    }
}

/// <summary>A list asked once to go to its end stops short of it.</summary>
internal sealed class EndFollowerTests
{
    public void TheEndIsAskedForUntilItIsThere()
    {
        var follower = new EndFollower();
        Check.That(follower.Added(isOwn: false));
        // Each measure makes the list longer than it had said.
        foreach (var end in new double[] { 400, 620, 710, 724 }) Check.That(follower.Moved(end - 90, end, isTouched: false));
        Check.That(!follower.Moved(724, 724, isTouched: false) && follower.IsFollowing);
        // The window gets smaller, a picture arrives: nobody's hand did it.
        Check.That(follower.Moved(724, 1_000, isTouched: false));
        // The list corrects its measures downwards: it moves up by itself.
        Check.That(follower.Moved(600, 900, isTouched: false) && follower.IsFollowing);
    }

    public void SomeoneReadingBackIsLeftThere()
    {
        var follower = new EndFollower();
        follower.Moved(1_000, 1_000, isTouched: false);
        Check.That(!follower.Moved(500, 1_000, isTouched: true) && !follower.IsFollowing);
        Check.That(!follower.Added(isOwn: false) && follower.HasNews);
        Check.That(!follower.Moved(500, 1_120, isTouched: false));
        // What one says oneself brings one to the end, wherever one was.
        Check.That(follower.Added(isOwn: true) && follower.Moved(500, 1_120, isTouched: false));
        Check.That(!follower.Moved(1_120, 1_120, isTouched: false) && !follower.HasNews);
        follower.Moved(700, 1_120, isTouched: true);
        follower.Added(isOwn: false);
        follower.Moved(1_110, 1_120, isTouched: true);
        Check.That(follower.IsFollowing && !follower.HasNews, "back at the end by hand");
    }

    /// <summary>The wheel was just used at the end when a message arrives: nobody went away.</summary>
    public void AMessageUnderAHandAtRest()
    {
        var follower = new EndFollower();
        follower.Moved(1_000, 1_000, isTouched: true);
        follower.Added(isOwn: false);
        Check.That(follower.Moved(1_000, 1_080, isTouched: true) && follower.IsFollowing);
    }

    public void AListThatNeverSettlesDoesNotHoldTheWindow()
    {
        var follower = new EndFollower();
        follower.Added(isOwn: true);
        var asked = 0;
        while (follower.Moved(50, 100, isTouched: false) && asked < 1_000) asked++;
        Check.That(asked < 100);
        Check.That(follower.Added(isOwn: false) && follower.Moved(50, 100, isTouched: false), "and it tries again with the next message");
    }
}

internal sealed class MessageTextTests
{
    private static string Written(string text) => string.Concat(MessageText.Pieces(text).Select(piece =>
    {
        var marks = (piece.Style.HasFlag(TextStyle.Bold) ? "b" : "") + (piece.Style.HasFlag(TextStyle.Italic) ? "i" : "") + (piece.Style.HasFlag(TextStyle.Strike) ? "s" : "") + (piece.Style.HasFlag(TextStyle.Code) ? "c" : "");
        return $"[{marks}{(marks.Length > 0 ? ":" : "")}{piece.Text}{(piece.Link is { } link ? $"→{link}" : "")}]";
    }));

    public void MarksOfAChat()
    {
        foreach (var (text, wanted) in new[]
        {
            ("rien", "[rien]"), ("un **mot** ici", "[un ][b:mot][ ici]"), ("*a* _b_ ~~c~~ `d*e*`", "[i:a][ ][i:b][ ][s:c][ ][c:d*e*]"),
            ("**gras et *les deux***", "[b:gras et ][bi:les deux]"), ("2 * 3 * 4", "[2 * 3 * 4]"), ("mon_nom_long", "[mon_nom_long]"), ("**pas fini", "[**pas fini]"), ("****", "[****]"),
            ("```\nif (a) {\n```", "[c:if (a) {]"), ("", "[]"),
        }) Check.Same(wanted, Written(text), text);
    }

    public void Addresses()
    {
        foreach (var (text, wanted) in new[]
        {
            ("voir https://a.org/b_c_d.", "[voir ][https://a.org/b_c_d→https://a.org/b_c_d][.]"),
            ("(https://a.org/x)", "[(][https://a.org/x→https://a.org/x][)]"), ("https://a.org/x_(y)", "[https://a.org/x_(y)→https://a.org/x_(y)]"),
            ("[le plan](https://a.org/p)", "[le plan→https://a.org/p]"),
            // A title that hides where one goes: the true address shows.
            ("[https://banque.fr](https://voleur.org/)", "[https://voleur.org/→https://voleur.org/]"), ("[banque.fr](https://voleur.org/)", "[https://voleur.org/→https://voleur.org/]"),
            ("javascript:alert(1) file:///c:/x", "[javascript:alert(1) file:///c:/x]"), ("[x](javascript:alert(1))", "[[x](javascript:alert(1))]"), ("https://", "[https://]"),
        }) Check.Same(wanted, Written(text), text);
        Check.Same(null, MessageText.LinkTo("file:///c:/windows/system32/cmd.exe"));
        Check.Same(null, MessageText.LinkTo("ms-settings:privacy"));
    }

    public void NothingThatWasTypedIsLostAndNothingTakesLong()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (var part in new[] { "**a", "*", "_", "~~", "`", "[a](", "https://a.b/(", "```", "** *_" })
        {
            var text = string.Concat(Enumerable.Repeat(part, 15_000 / part.Length));
            Check.That(MessageText.Pieces(text).Count > 0);
        }
        Check.That(watch.Elapsed < TimeSpan.FromSeconds(4), $"{watch.Elapsed}");
    }

    public void QuotesAndEmoji()
    {
        var blocks = MessageText.Blocks("> cité\n> encore\n\nréponse\n>fin");
        Check.Same("True:cité\nencore|False:réponse|True:fin", string.Join('|', blocks.Select(block => $"{block.IsQuote}:{string.Concat(block.Pieces.Select(piece => piece.Text))}")));
        Check.That(MessageText.Quoting("a\n\nb", "Bob", DateTimeOffset.UnixEpoch).EndsWith("\n> a\n>\n> b\n\n", StringComparison.Ordinal));
        foreach (var text in new[] { "🍵", "👍🏽", "👨‍👩‍👧", "❤️", " 🙂🙂🙂 " }) Check.That(MessageText.IsShortEmoji(text), text);
        foreach (var text in new[] { "", "a", "🙂🙂🙂🙂", "🙂 non", "123", "#" }) Check.That(!MessageText.IsShortEmoji(text), text);
    }
}

internal sealed class CommandTests
{
    public void CommandsAreSuggestedThenLeaveOneAlone()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        string Words() => string.Join(' ', chat.Suggestions.Select(suggestion => suggestion.Word));
        chat.Draft = "/";
        Check.Same("/me /nick /status /topic /stats /clear /afk /help", Words(), "not the one the account may not use");
        chat.Draft = "/st";
        Check.Same("/status /stats", Words());
        Check.Same("/status ", chat.Suggestions[0].Completed);
        chat.Draft = "/status occupé";
        Check.That(!chat.HasSuggestions);
        chat.Draft = "/help";
        Check.That(!chat.HasSuggestions);
        chat.Draft = "bonjour /me";
        Check.That(!chat.HasSuggestions);
    }

    /// <summary>An account may keep its nickname: the one that shows is the one the others see.</summary>
    public void TheNicknameIsTheOneInUse()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        void Say(string text) { chat.Draft = text; chat.Send.Execute(null); }
        bool Tells(string text) => chat.Transcript.Lines.Any(line => line.Text == text);
        Check.Same("Me", stage.Server.CurrentNick);
        Check.That(chat.Transcript.Lines.All(line => !line.Text.StartsWith("Nick_Kept", StringComparison.Ordinal)), "nobody keeps it: nothing to say");
        // Refused: said, with the one that stays.
        string? problem = null;
        stage.Server.Rename("Rosalie", null, told => problem = told);
        stage.Answer("permission_denied");
        Check.Same("Nick_Kept(Me) Me", $"{problem} {stage.Server.CurrentNick}");
        stage.Server.Rename("\u200B", null, told => problem = told);
        stage.Answer("invalid_message");
        Check.Same("Nick_Unseen(Me) Me", $"{problem} {stage.Server.CurrentNick}");
        // A status goes with the nickname in use: with another one it would be refused too.
        Say("/status au jardin");
        Check.That(stage.Sent<IdentitySetCommand>() is { Nick: "Me", Status: "au jardin" });
        stage.Answer();
        // Changed from elsewhere.
        stage.Tell(new ChatPersonEvent(1, "changed", Stage.Me with { Nick = "Myself" }, false));
        Check.Same("Myself", stage.Server.CurrentNick);
        // Connected with an account that keeps its own: said once, not at each connection.
        stage.Tell(new PrivilegesEvent(["wired.account.user.cannot_set_nick"]));
        for (var time = 0; time < 2; time++) stage.Tell(new ChatPeopleEvent(1, [Stage.Me with { Nick = "Workshop desk" }, Stage.Bob]));
        Check.That(Tells("Nick_Kept(Workshop desk)") && chat.Transcript.Lines.Count(line => line.Text.StartsWith("Nick_Kept", StringComparison.Ordinal)) == 1);
        // The nicknames a server gives to who has none.
        stage.Tell(new ChatPersonEvent(1, "joined", new(7, "User 7", "", false, 0), false));
        stage.Tell(new ChatPersonEvent(1, "joined", new(8, "?", "", false, 0, Author: "The Workshop"), false));
        Check.Same("Workshop desk|Bob|User 7|? · The Workshop", string.Join('|', chat.People.Select(person => person.Name)));
        stage.Server.Hide(new("?", "The Workshop"));
        Check.That(chat.People.Single(person => person.IsHidden).Nick == "?");
    }

    public void WhatEachOneAsks()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        void Say(string text) { chat.Draft = text; chat.Send.Execute(null); }
        Say("/me salue");
        Check.Same("salue", stage.Sent<ChatMeCommand>().Text);
        Say("/nick Rosalie");
        Check.That(stage.Sent<IdentitySetCommand>() is { Nick: "Rosalie", Status: "" });
        stage.Answer();
        Say("/status au jardin");
        Check.That(stage.Sent<IdentitySetCommand>() is { Nick: "Rosalie", Status: "au jardin" }, "the nickname just chosen stays");
        Say("/topic Semis");
        Check.Same("Semis", stage.Sent<ChatTopicCommand>().Text);
        Say("/afk");
        Check.Same(1, stage.Count<IdleSetCommand>());

        var asked = stage.Bridge.Sent.Count;
        Say("/help");
        Check.That(chat.Transcript.Lines[^1] is { Kind: LineKind.Notice } && chat.Transcript.Lines[^1].Text.Contains("/topic", StringComparison.Ordinal));
        Say("/clear");
        Check.That(chat.Transcript.IsEmpty && chat.ShowsWelcome);
        Say("/fais le café");
        Check.That(chat.SendProblem == "Command_Unknown(/fais)" && chat.Draft == "/fais le café");
        Say("/me");
        Check.Same("Command_NeedsText(/me)", chat.SendProblem);
        Check.Same(asked, stage.Bridge.Sent.Count, "nothing of these goes to the server");
    }

    public void OthersAreToldThatOneWrites()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        string Told() => string.Join(' ', stage.Bridge.Sent.Select(sent => sent.Command).OfType<ChatTypingCommand>().Select(command => command.Typing));
        chat.Draft = "/me";
        Check.Same("", Told(), "a command is nobody's business");
        chat.Draft = "B";
        chat.Draft = "Bo";
        Check.Same("True", Told());
        stage.Thread.Advance(4);
        chat.Draft = "Bon";
        Check.Same("True True", Told());
        chat.Draft = "";
        Check.Same("True True False", Told());
        chat.Draft = "x";
        chat.Send.Execute(null);
        Check.Same("True True False True False", Told());
    }

    public void WhoIsWriting()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        stage.Tell(new ChatTypingChangedEvent(1, 2, "Bob", true));
        Check.Same("Chat_Typing(Bob)", chat.TypingText);
        stage.Tell(new ChatTypingChangedEvent(1, 3, "Eve", true));
        Check.Same("Chat_TypingTwo(Bob,Eve)", chat.TypingText);
        stage.Tell(Stage.Said("voilà"));
        Check.Same("Chat_Typing(Eve)", chat.TypingText);
        // Someone who leaves without a word does not write for ever.
        stage.Thread.Advance(7);
        Check.That(!chat.HasTyping);
    }

    public void LeavingAndComingBack()
    {
        using var stage = new Stage();
        stage.Online();
        var (main, other) = (stage.Server.Chats[0], stage.Server.Chats[1]);
        Check.That(other.CanJoin && other.Standing == "Chat_NotIn");
        // Choosing a chat is wanting to be in it.
        stage.Server.SelectedChat = other;
        Check.Same(2u, stage.Sent<ChatJoinCommand>().Chat);
        stage.Tell(new ChatsEvent([new(1, "Main", true, false, false), new(2, "Other", true, false, false)]));
        Check.That(other.CanWrite && other.Standing is null);
        other.Leave.Execute(null);
        stage.Answer();
        Check.Same(main, stage.Server.SelectedChat);
        stage.Tell(new ChatsEvent([new(1, "Main", true, false, false), new(2, "Other", false, false, false)]));
        Check.Same(1, stage.Count<ChatJoinCommand>(), "left by choice, it is not joined again");
        // Refused: said, and not tried again by itself.
        stage.Tell(new ChatsEvent([new(1, "Main", true, false, false), new(2, "Other", false, false, false, "permission_denied")]));
        Check.Same("Chat_NotIn Reason_permission_denied", other.Standing);
        // Deleted: what was said stays until one closes it, and it does not come back.
        stage.Tell(new ChatsEvent([new(1, "Main", true, false, false), new(2, "Other", false, false, true)]));
        Check.That(other.CanClose && !other.CanJoin);
        stage.Server.CloseChat(other);
        stage.Tell(new ChatsEvent([new(1, "Main", true, false, false), new(2, "Other", false, false, true)]));
        Check.Same(1, stage.Server.Chats.Count);
    }
}

internal sealed class ConversationTests
{
    private static ConversationMessageEvent Message(string id, string text, long time = 0, bool own = false, bool offline = false, bool readable = true) =>
        new("c1", id, own ? "Me" : "Bob", text, own, new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds() + time, offline, offline, readable, []);

    public void SomeoneIsWrittenTo()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        stage.Server.WriteTo(chat.People.First(person => person.Nick == "Bob"));
        Check.Same(2u, stage.Sent<ConversationOpenCommand>().User);
        stage.Tell(new ConversationEvent("c1", "Bob", "connected", "bob", 2));
        stage.Answer();
        Check.Same(Section.Messages, stage.Server.Section);
        var talk = stage.Server.Messages.Selected!;
        Check.That(talk is { Nick: "Bob", IsConnected: true, CanWrite: true, Standing: null });
        talk.Draft = "Salut";
        talk.Send.Execute(null);
        Check.That(stage.Sent<ConversationSendCommand>() is { Conversation: "c1", Text: "Salut" });
        stage.Tell(Message("m1", "Salut", own: true));
        Check.Same("Salut", talk.Preview);
        Check.That(talk.Transcript.Lines[^1].IsOwn && stage.Store.Conversations(stage.Server.Saved.Id).Single().Messages.Count == 1);
    }

    /// <summary>The rules of the other clients: after a cut nobody is absent before the people are known, and the conversation stays the same.</summary>
    public void FoundAgainAfterAReconnection()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Tell(Message("m1", "avant"));
        stage.Tell(new ConversationEvent("c1", "Bob", "connected", "bob", 2));
        var talk = stage.Server.Messages.All.Single();
        stage.Server.Section = Section.Messages;
        stage.Server.Messages.Selected = talk;
        stage.Tell(new ConnectionEvent("waiting", "x", 1, 2, "lost"));
        Check.That(talk.Presence == Presence.Unknown && !talk.CanWrite && talk.Standing is null && talk.Placeholder == "Talk_NotConnected");
        stage.Online();
        // The person is looked for since the conversation is on screen, and one may write meanwhile.
        Check.That(stage.Count<ConversationFindCommand>() > 0 && talk.CanWrite);
        stage.Tell(new ConversationEvent("c1", "Bob", "connected", "bob", 57));
        Check.That(talk.IsConnected && stage.Server.Messages.All.Single() == talk && talk.Transcript.Lines.Count(line => line.Said is not null) == 1);
        stage.Tell(new ConversationEvent("c1", "Bob", "absent", "bob"));
        Check.Same("Conversation_Away(Bob)", talk.Standing);
        Check.That(talk.CanWrite);
        // Without an account nothing can be left.
        stage.Tell(new ConversationEvent("c2", "Passant", "absent"));
        Check.Same(1, stage.Server.Messages.All.Count, "nothing was said in it: it is not shown");
        stage.Tell(Message("m9", "je passais") with { Conversation = "c2", Nick = "Passant" });
        stage.Tell(new ConversationEvent("c2", "Passant", "absent"));
        var guest = stage.Server.Messages.All.Single(talk => talk.Id == "c2");
        Check.That(guest is { CanWrite: false, Standing: "Conversation_Gone(Passant)" });
    }

    public void AMessageLeftWhileAwayIsConfirmedOnceSaved()
    {
        using var stage = new Stage();
        stage.Online();
        string? told = null;
        stage.Model.Told += (text, _) => told = text;
        stage.Store.CanSave = false;
        stage.Tell(Message("m1", "tu es là ?", offline: true));
        Check.That(stage.Count<MessageSavedCommand>() == 0 && told == "App_MessageNotSaved");
        // The server sends it again: one line, saved this time.
        stage.Store.CanSave = true;
        stage.Tell(Message("m1", "tu es là ?", offline: true));
        Check.Same("m1", stage.Sent<MessageSavedCommand>().Message);
        var talk = stage.Server.Messages.All.Single();
        Check.Same("Day Unread Message", string.Join(' ', talk.Transcript.Lines.Select(line => line.Kind)));
        // One that cannot be read stays on the server.
        stage.Tell(Message("m2", "", offline: true, readable: false));
        Check.Same(1, stage.Count<MessageSavedCommand>());
        Check.Same("Conversation_Unreadable", talk.Preview);
    }

    public void ALateMessageTakesItsPlace()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Tell(Message("m1", "aujourd’hui"));
        stage.Tell(Message("m2", "hier", time: -86_400_000, offline: true));
        var talk = stage.Server.Messages.All.Single();
        Check.Same("Day_Yesterday hier Day_Today aujourd’hui", string.Join(' ', talk.Transcript.Lines.Where(line => line.Kind != LineKind.Unread).Select(line => line.Text)));
        Check.Same(2, talk.Unread);
    }

    public void KeptFromOneDayToTheNext()
    {
        var store = new DemoStore();
        using (var stage = new Stage(store: store))
        {
            stage.Online();
            stage.Tell(Message("m1", "à demain"));
            stage.Tell(new ConversationEvent("c1", "Bob", "connected", "bob", 2));
        }
        using var next = new Stage(store: store);
        var talk = next.Server.Messages.All.Single();
        Check.That(talk is { Nick: "Bob", Login: "bob", Unread: 1, CanWrite: false } && talk.Transcript.Lines.Count == 2 && next.Server.HasUnread);
        next.Server.Connect.Execute(null);
        Check.That(next.Sent<ConversationRestoreCommand>() is { Id: "c1", Login: "bob" });
        next.Server.Messages.Remove(talk);
        Check.That(store.Conversations(next.Server.Saved.Id).Count == 0 && next.Server.Messages.Text == "Conversation_None");
    }

    public void PeopleToWriteTo()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Tell(new AbsentEvent([new("lou", "Lou"), new("bo", "Boris")]));
        Check.Same("Bob Boris Lou", string.Join(' ', stage.Server.Messages.Recipients("").Select(person => person.Nick)));
        Check.Same("Bob Boris", string.Join(' ', stage.Server.Messages.Recipients(" bO ").Select(person => person.Nick)));
        stage.Server.Messages.Start(stage.Server.Messages.Recipients("lou").Single(), _ => { });
        Check.That(stage.Sent<ConversationOpenAccountCommand>() is { Login: "lou", Nick: "Lou" });
    }

    public void SealedFiles()
    {
        var folder = Directory.CreateTempSubdirectory("wired-tests-");
        try
        {
            var server = Guid.NewGuid();
            var files = new HistoryFiles(folder.FullName, new TurnedAround());
            var kept = new StoredConversation("../../c1", "Bob", "bob", 2, [new("m1", "Bob", "secret é", false, 5, true, true, [new("i", "a.txt", "text/plain", 3, "", false)])]);
            Check.That(files.Save(server, kept));
            var read = new HistoryFiles(folder.FullName, new TurnedAround()).Conversations(server).Single();
            Check.That(read is { Id: "../../c1", Nick: "Bob", Login: "bob", Unread: 2 });
            Check.Same("secret é", read.Messages.Single().Text);
            var path = folder.GetFiles("*", SearchOption.AllDirectories).Single();
            Check.That(path.Directory!.Parent!.FullName == folder.FullName && !path.Name.Contains("c1", StringComparison.Ordinal));
            File.WriteAllText(path.FullName, "damaged");
            Check.Same(0, files.Conversations(server).Count);
            Check.That(File.Exists(path.FullName), "one that does not open is not deleted");
            Check.That(!new HistoryFiles(folder.FullName, new NoSeal()).Save(server, kept));
            files.SaveMarks(server, new ReadMarks(3, new() { ["t"] = 4 }));
            Check.Same(4, files.Marks(server)!.Threads["t"]);
            files.Forget(server);
            Check.That(files.Marks(server) is null && files.Conversations(server).Count == 0);
        }
        finally { folder.Delete(recursive: true); }
    }

    /// <summary>Not a protection: something that Windows need not do in these tests.</summary>
    private sealed class TurnedAround : ISealer
    {
        public byte[]? Seal(string purpose, ReadOnlySpan<byte> content) { var copy = content.ToArray(); Array.Reverse(copy); return copy; }
        public byte[]? Open(string purpose, byte[] closed) { var copy = (byte[])closed.Clone(); Array.Reverse(copy); return copy; }
    }

    private sealed class NoSeal : ISealer
    {
        public byte[]? Seal(string purpose, ReadOnlySpan<byte> content) => null;
        public byte[]? Open(string purpose, byte[] closed) => null;
    }
}

internal sealed class BoardTests
{
    private static readonly long Noon = new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
    private static ThreadSummary Thread(string id, string subject = "Sujet", uint replies = 0, long time = -1_000, long? last = null, bool own = false) => new(id, "News", subject, "Bob", own, replies, Noon + time, last is null ? null : Noon + last);

    private static BoardsModel Open(Stage stage)
    {
        stage.Online();
        stage.Server.Section = Section.Boards;
        return stage.Server.Boards;
    }

    public void TheyLoadWhenTheyAreShownAndSaySo()
    {
        using var stage = new Stage();
        stage.Online();
        var boards = stage.Server.Boards;
        Check.Same(0, stage.Count<BoardsOpenCommand>());
        stage.Server.Section = Section.Boards;
        Check.That(stage.Count<BoardsOpenCommand>() == 1 && boards.BoardShelf.Text == "Shelf_Loading");
        stage.Answer("permission_denied");
        Check.That(boards.BoardShelf is { Text: "Reason_permission_denied", CanRetry: true });
        boards.BoardShelf.Load();
        stage.Tell(new BoardsEvent([]));
        Check.Same("Board_None", boards.BoardShelf.Text);
        stage.Tell(new BoardsEvent([new("News/Old", true, false), new("News", true, true), new("Hidden", false, false)]));
        Check.That(boards.BoardShelf.Text is null && string.Join(' ', boards.Boards.Select(board => $"{board.Name}{board.Level}")) == "News0 Old1");

        boards.SelectedBoard = boards.Boards[0];
        Check.That(stage.Sent<BoardThreadsCommand>().Board == "News" && boards.ThreadShelf.Text == "Shelf_Loading");
        stage.Tell(new ThreadsEvent("News", [], true, true, false));
        Check.Same("Board_NoThread", boards.ThreadShelf.Text);
        stage.Tell(new ThreadsEvent("News", [Thread("t1"), Thread("t2", "Autre", last: -10)], true, true, false));
        Check.Same("Autre Sujet", string.Join(' ', boards.Threads.Select(thread => thread.Subject)));
        boards.SelectedThread = boards.Threads[1];
        Check.That(stage.Sent<ThreadOpenCommand>().Thread == "t1" && boards.PostShelf.Text == "Shelf_Loading");
        stage.Tell(new ThreadPostsEvent("t1", [new("", "", "début", false, 0, []), new("p", "Eve", "suite", false, Noon, [])], true, true, false));
        Check.That(boards.PostShelf.Text is null && boards.Posts[0].Nick == "Bob" && boards.Posts[1].Nick == "Eve");
    }

    public void SeenWithoutAConnectionThenWithOne()
    {
        using var stage = new Stage();
        var boards = stage.Server.Boards;
        stage.Server.Section = Section.Boards;
        Check.Same("Talk_NotConnected", boards.BoardShelf.Text);
        stage.Online();
        Check.Same(1, stage.Count<BoardsOpenCommand>(), "asked for by itself once connected");
        stage.Tell(new BoardsEvent([new("News", true, true)]));
        boards.SelectedBoard = boards.Boards[0];
        stage.Tell(new ThreadsEvent("News", [Thread("t1")], true, true, false));
        stage.Tell(new ConnectionEvent("waiting", "x", 1, 2, "lost"));
        Check.That(boards.Threads.Count == 1 && boards.ThreadShelf.Text is null, "what was read stays");
        stage.Online();
        Check.Same(2, stage.Count<BoardThreadsCommand>());
    }

    public void AReplyIsKeptUntilItIsTakenThenShown()
    {
        using var stage = new Stage();
        var boards = Open(stage);
        stage.Tell(new BoardsEvent([new("News", true, true)]));
        boards.SelectedBoard = boards.Boards[0];
        stage.Tell(new ThreadsEvent("News", [Thread("t1")], true, true, false));
        boards.SelectedThread = boards.Threads[0];
        stage.Tell(new ThreadPostsEvent("t1", [new("", "", "début", false, 0, [])], true, true, false));
        var shown = 0;
        boards.OwnReplyShown += () => shown++;
        boards.Draft = "ma réponse";
        boards.SendReply.Execute(null);
        Check.That(boards.Draft == "ma réponse" && !boards.SendReply.CanExecute(null), "not twice");
        stage.Answer("permission_denied");
        Check.That(boards.Draft == "ma réponse" && boards.ReplyProblem == "Reason_permission_denied");
        boards.SendReply.Execute(null);
        stage.Answer();
        Check.Same("", boards.Draft);
        var first = boards.Posts[0];
        stage.Tell(new ThreadPostsEvent("t1", [new("", "", "début", false, 0, []), new("p", "Me", "ma réponse", true, Noon, [])], true, true, false));
        Check.That(shown == 1 && boards.Posts.Count == 2 && ReferenceEquals(first, boards.Posts[0]), "the page does not start again");
        boards.Quote(boards.Posts[0]);
        Check.That(boards.Draft.StartsWith("> Bob", StringComparison.Ordinal) && boards.Draft.Contains("> début", StringComparison.Ordinal));
    }

    public void WhatIsNewInTheBoards()
    {
        using var stage = new Stage();
        var boards = Open(stage);
        stage.Tell(new BoardsEvent([new("News", true, true), new("Other", true, true)]));
        boards.SelectedBoard = boards.Boards[0];
        // As on the Mac: the first time, everything is to be read.
        stage.Tell(new ThreadsEvent("News", [Thread("t1"), Thread("t2")], true, true, false));
        stage.Tell(new ThreadsEvent("Other", [], true, true, false));
        Check.Same(2, boards.Unread);
        boards.MarkAllRead();
        Check.Same(0, boards.Unread);
        stage.Thread.Advance(60);
        stage.Tell(new ThreadChangedEvent("replied", "t1", "News", null, "Bob", 1));
        Check.That(boards.Threads.Single(thread => thread.Id == "t1").IsUnread && boards.Boards[0].Unread == 1 && stage.Server.HasBoardUnread);
        // One's own reply, from here or from another computer, is not.
        stage.Tell(new ThreadChangedEvent("replied", "t2", "News", null, "Me", 1));
        Check.Same(1, boards.Unread);
        boards.SelectedThread = boards.Threads.Single(thread => thread.Id == "t1");
        stage.Tell(new ThreadPostsEvent("t1", [new("", "", "x", false, 0, [])], true, true, false));
        Check.Same(0, boards.Unread);
        stage.Tell(new ThreadChangedEvent("added", "t9", "Other", "Neuf", "Bob", 0, Summary: Thread("t9") with { Board = "Other" }));
        Check.Same(1, boards.Boards[1].Unread);
        stage.Tell(new ThreadChangedEvent("deleted", "t1", "News"));
        Check.That(boards.SelectedThread is null && boards.Threads.Count == 1);
    }

    public void TheDemonstrationHasEverything()
    {
        using var stage = new Stage(answers: true, store: new DemoStore().WithMessages(new HandClock()));
        stage.Model.Start();
        stage.Thread.Run();
        var server = stage.Server;
        Check.That(server.IsOnline && server.Messages.All.Count == 2 && server.Messages.Unread == 1);
        server.Section = Section.Messages;
        server.Messages.Selected = server.Messages.All.Single(talk => talk.Nick == "Lou");
        stage.Thread.Run();
        Check.That(server.Messages.Selected.Standing is not null && server.Messages.Selected.CanWrite);
        server.Section = Section.Boards;
        stage.Thread.Run();
        server.Boards.SelectedBoard = server.Boards.Boards.First(board => board.Name == "Jardin");
        stage.Thread.Run();
        server.Boards.SelectedThread = server.Boards.Threads[0];
        stage.Thread.Run();
        Check.That(server.Boards.Posts.Count > 1);
        server.Boards.Draft = "Merci !";
        server.Boards.SendReply.Execute(null);
        stage.Thread.Run();
        Check.Same("Merci !", server.Boards.Posts[^1].Text);
        PersonCard? card = null;
        server.AskAbout(server.Chats[0].People.First(person => !person.IsSelf), found => card = found);
        stage.Thread.Run();
        Check.That(card is { Lines.Count: > 4 });
    }
}
