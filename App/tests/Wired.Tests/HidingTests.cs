using System.Text.Json;
using Wired.Bridge;
using Wired.ViewModels;

namespace Wired.Tests;

/// <summary>What people the user does not want to see write is nowhere, and comes back whole. And what is told of them to those who look after a server.</summary>
internal sealed class HidingTests
{
    private static readonly Person Rude = new(7, "Rude", "", false, 0);
    private static readonly Concerned HimHere = new("Rude", User: 7);

    private static ChatModel Begin(Stage stage)
    {
        var main = stage.Online();
        stage.Tell(new ServerEvent("X", "", "1", "", 3, 5_000, 0, "c", true, 1, false, null, "3.6", "3.6", Reports: true));
        stage.Tell(new ChatPersonEvent(1, "joined", Rude, false));
        return main;
    }

    private static string Texts(ChatModel chat) => string.Join('|', chat.Transcript.Lines.Where(line => line.Said is not null).Select(line => line.Text));

    /// <summary>The cases of WiredSwift (Tests/WiredSwiftTests/Fixtures/hidden-people.json): the contract between the clients.</summary>
    public void TheRuleIsThatOfAllTheClients()
    {
        var path = Path.Combine(Repository.Root, "App", "tests", "Wired.Tests", "Fixtures", "hidden-people.json");
        if (!File.Exists(path)) throw new SkippedException("hidden-people.json is not here");
        using var cases = JsonDocument.Parse(File.ReadAllText(path));
        var count = 0;
        foreach (var one in cases.RootElement.GetProperty("cases").EnumerateArray())
        {
            string? Of(string name) => one.TryGetProperty(name, out var value) ? value.GetString() : null;
            var people = new HiddenPeople();
            people.Hide(Of("hidden")!, Of("hiddenOrigin"));
            Check.Same(one.GetProperty("hides").GetBoolean(), people.Hides(Of("nick")!, Of("origin")), one.ToString());
            count++;
        }
        Check.That(count > 10, $"{count}");
    }

    public void AnAccountOrANumberFollowsWhoChangesTheirName()
    {
        var people = new HiddenPeople();
        Check.That(!people.Hide("me", ownNick: " Me"));
        Check.That(people.Hide("Me", origin: "Elsewhere", ownNick: "Me"));
        people.Hide("Rude", login: "rude", user: 7);
        people.Hide("Visitor", login: "guest");
        Check.That(people.Hides("Other", login: "rude") && !people.Hides("Other", login: "guest") && !people.Hides("Other", "There", "rude"));
        Check.That(people.Hides("Polite", user: 7));
        people.Forget(7);
        Check.That(!people.Hides("Polite", user: 7) && people.Hides("rude"));
        people.Follow(8, "RUDE");
        people.Follow(8, "Polite");
        Check.That(people.Hides("Polite", user: 8));
        // Shown by the name they have now.
        people.Show("Polite", user: 8);
        Check.That(!people.Hides("Rude") && !people.Hides("Polite", user: 8) && people.People.Count == 2);
    }

    public void WhatTheyWriteInAChatGoesAndComesBackInItsPlace()
    {
        using var stage = new Stage();
        var main = Begin(stage);
        stage.Tell(Stage.Said("one", time: 1));
        stage.Tell(Stage.Said("two", Rude, time: 2));
        stage.Tell(Stage.Said("three", time: 3));
        stage.Server.Hide(HimHere);
        Check.Same("one|three", Texts(main));
        stage.Tell(Stage.Said("four", Rude, time: 4));
        stage.Tell(Stage.Said("five", time: 5));
        Check.Same("one|three|five", Texts(main));
        // They stay in the list, are not written to, and are proposed nowhere.
        var there = main.People.Single(person => person.Id == 7);
        Check.That(there is { IsHidden: true, CanBeWritten: false, CanBeInvited: false } && there.AccessibleName.EndsWith(", Hiding_Hidden", StringComparison.Ordinal), there.AccessibleName);
        // Another nickname changes nothing while they are there.
        stage.Tell(new ChatPersonEvent(1, "changed", Rude with { Nick = "Polite" }, false));
        stage.Tell(Stage.Said("six", Rude with { Nick = "Polite" }, time: 6));
        Check.Same("one|three|five", Texts(main));
        stage.Tell(new ChatTypingChangedEvent(1, 7, "Polite", true));
        Check.That(!main.HasTyping && main.TypingText.Length == 0);
        // Gone, what was said under that nickname does not come back. The next with their number is somebody else.
        stage.Tell(new ChatPersonEvent(1, "left", Rude with { Nick = "Polite" }, false));
        stage.Tell(new ChatPersonEvent(1, "joined", new(7, "Ann", "", false, 0), false));
        stage.Tell(Stage.Said("seven", new(7, "Ann", "", false, 0), time: 7));
        Check.Same("one|three|five|seven", Texts(main));
        stage.Server.ShowAgain(new("Rude"));
        Check.Same("one|two|three|four|five|six|seven", Texts(main));
        Check.Same(1, main.Transcript.Lines.Count(line => line.Kind == LineKind.Day));
    }

    public void NothingTellsOfThem()
    {
        using var stage = new Stage();
        var main = Begin(stage);
        stage.Server.Hide(HimHere);
        stage.Model.IsActive = false;
        List<string> told = [];
        stage.Model.Notices.Raised += notice => told.Add(notice.Title + notice.Text);
        stage.Tell(Stage.Said("Me, look", Rude, time: 2) with { Mention = true });
        stage.Tell(new ChatInvitationEvent(9, 7, "Rude"));
        stage.Thread.Advance(3);
        Check.Same("0 0 0 False", $"{main.Unread} {main.Mentions} {told.Count} {stage.Server.HasInvitation}");
        Check.Same(0, main.Transcript.MentionsToSee.Count);
        // Shown again: it was never read.
        stage.Server.ShowAgain(HimHere);
        Check.Same("1 1 True", $"{main.Unread} {main.Mentions} {stage.Server.HasInvitation}");
        stage.Server.Hide(HimHere);
        Check.Same("0 0 False", $"{main.Unread} {main.Mentions} {stage.Server.HasInvitation}");
        // Another's counts as ever.
        stage.Tell(Stage.Said("hello", time: 3));
        Check.Same(1, main.Unread);
    }

    public void AConversationWaitsWithoutAWord()
    {
        using var stage = new Stage();
        Begin(stage);
        stage.Tell(new ConversationEvent("a", "Rude", "connected", "rude", 7));
        stage.Tell(new ConversationMessageEvent("a", "m1", "Rude", "first", false, 1_000, false, false, true, []));
        stage.Tell(new ConversationEvent("b", "Bob", "connected", "bob", 2));
        stage.Tell(new ConversationMessageEvent("b", "m2", "Bob", "hello", false, 2_000, false, false, true, []));
        var messages = stage.Server.Messages;
        Check.Same("Bob Rude 2", $"{string.Join(' ', messages.All.Select(talk => talk.Nick))} {messages.Unread}");
        messages.Selected = messages.All[1];
        stage.Server.Hide(stage.Server.About(messages.All[1])!);
        Check.Same("Bob 1 True", $"{string.Join(' ', messages.All.Select(talk => talk.Nick))} {messages.Unread} {messages.Selected is null}");
        stage.Tell(new ConversationMessageEvent("a", "m3", "Rude", "second", false, 3_000, false, false, true, []));
        Check.Same(1, messages.Unread);
        // Under another nickname, by their account.
        stage.Tell(new ConversationEvent("a", "Polite", "connected", "rude", 7));
        Check.Same(1, messages.All.Count);
        stage.Server.ShowAgain(new("Rude"));
        Check.Same(2, messages.All.Count);
        Check.Same("first|second", string.Join('|', messages.All[0].Transcript.Lines.Where(line => line.Said is not null).Select(line => line.Text)));
    }

    private static BoardsModel Boards(Stage stage)
    {
        Begin(stage);
        stage.Tell(new PrivilegesEvent(["wired.account.board.read_boards", "wired.account.board.add_threads", "wired.account.board.add_posts", "wired.account.board.search_boards"]));
        stage.Server.Section = Section.Boards;
        stage.Tell(new BoardsEvent([new("Alpha", true, true), new("Shared", true, false, "Workshop", true), new("Shared/Tools", true, false, "Workshop", true)]));
        stage.Tell(new ThreadsEvent("Alpha", [new("A1", "Alpha", "ours", "Bob", false, 1, 5, 6, "P1"), new("A2", "Alpha", "theirs", "Rude", false, 0, 7)], true, true, false));
        stage.Tell(new ThreadsEvent("Shared/Tools", [new("S1", "Shared/Tools", "far", "Rude", false, 0, 5, Author: "Workshop")], true, true, false));
        var boards = stage.Server.Boards;
        boards.SelectedBoard = boards.Boards.First(board => board.Path == "Alpha");
        stage.Tell(new ThreadsEvent("Alpha", [new("A1", "Alpha", "ours", "Bob", false, 1, 5, 6, "P1"), new("A2", "Alpha", "theirs", "Rude", false, 0, 7)], true, true, false));
        return boards;
    }

    public void ThreadsAndAnswersGoAndComeBack()
    {
        using var stage = new Stage();
        var boards = Boards(stage);
        string Shown() => string.Join(' ', boards.Threads.Select(thread => thread.Id).Order(StringComparer.Ordinal));
        Check.Same("A1 A2 3", $"{Shown()} {boards.Unread}");
        boards.SelectedThread = boards.Threads.First(thread => thread.Id == "A1");
        stage.Tell(new ThreadPostsEvent("A1", [new("", "", "text", false, 5, []), new("P1", "Ann", "yes", false, 6, []), new("P2", "Rude", "no", false, 8, [])], true, true, false));
        Check.Same(3, boards.Posts.Count);
        stage.Server.Hide(new("Rude"));
        Check.Same("A1", Shown());
        Check.Same("|P1", string.Join('|', boards.Posts.Select(post => post.Id)));
        // The one of the other server is somebody else.
        Check.That(!stage.Server.IsHidden(new("Rude", "Workshop")));
        boards.MarkAllRead();
        // Their answer makes nothing unread; that of another does.
        stage.Tell(new ThreadChangedEvent("replied", "A1", "Alpha", "ours", "Rude", 2, "P3", 90_000));
        Check.Same(0, boards.Unread);
        stage.Tell(new ThreadChangedEvent("replied", "A1", "Alpha", "ours", "Ann", 3, "P4", 91_000));
        Check.That(boards.SelectedThread is not null);
        stage.Server.ShowAgain(new("Rude"));
        Check.Same("A1 A2", Shown());
        stage.Server.Hide(new("Rude", "Workshop"));
        boards.SelectedBoard = boards.Boards.First(board => board.Path == "Shared/Tools");
        stage.Tell(new ThreadsEvent("Shared/Tools", [new("S1", "Shared/Tools", "far", "Rude", false, 0, 5, Author: "Workshop")], true, true, false));
        Check.Same("", Shown());
    }

    public void ASearchDoesNotFindThem()
    {
        using var stage = new Stage();
        var boards = Boards(stage);
        boards.Find("word");
        stage.Thread.Advance(2);
        stage.Tell(new BoardsFoundEvent("word", [new("Alpha", "A1", "ours", "Rude", 1, "word"), new("Alpha", "A1", "ours", "Bob", 1, "word"), new("Shared/Tools", "S1", "far", "Rude", 1, "word", Author: "Workshop")]));
        Check.Same(3, boards.Hits.Count);
        stage.Server.Hide(new("Rude"));
        Check.Same(2, boards.Hits.Count);
        stage.Server.Hide(new("Rude", "Workshop"));
        Check.Same(1, boards.Hits.Count);
    }

    public void ACardOfTheirsSaysWhy()
    {
        using var stage = new Stage();
        Boards(stage);
        var thread = "11111111-1111-1111-1111-111111111111";
        stage.Tell(new ThreadsEvent("Alpha", [new(thread, "Alpha", "theirs", "Rude", false, 0, 7)], true, true, false));
        stage.Tell(Stage.Said($"theirs — wired3:///?board=Alpha&thread={thread}"));
        var card = stage.Server.Chats[0].Transcript.Lines.SelectMany(line => line.Parts.OfType<SharedCard>()).Single();
        stage.Tell(new ThreadPostsEvent(thread, [new("", "", "text", false, 7, [])], true, true, false));
        stage.Answer();
        Check.Same(CardState.Thread, card.State);
        stage.Server.Hide(new("Rude"));
        Check.Same($"{CardState.Hidden} Hiding_Card  False", $"{card.State} {card.Heading} {card.Detail} {card.CanOpen}");
        // Nor is the title said aloud, or copied.
        Check.That(stage.Server.Chats[0].Transcript.Lines.All(line => !line.Spoken.Contains("theirs", StringComparison.Ordinal)));
        stage.Server.ShowAgain(new("Rude"));
        stage.Tell(new ThreadPostsEvent(thread, [new("", "", "text", false, 7, [])], true, true, false));
        stage.Answer();
        Check.Same(CardState.Thread, card.State);
    }

    public void ReactionsOfTheirsAreNotCounted()
    {
        var hidden = false;
        var model = new ReactionsModel(new KeyTexts(), () => true, (_, _, _) => { }) { Hides = nick => hidden && nick == "Rude" };
        model.Apply([new("👍", 2, false, ["Rude", "Bob"]), new("👎", 1, false, ["Rude"])]);
        Check.Same(2, model.All.Count);
        hidden = true;
        model.HideAgain();
        Check.Same("👍 1 Bob", string.Join('|', model.All.Select(chip => $"{chip.Emoji} {chip.Count} {chip.People}")));
    }

    public void TheSettingsShowThemByServerAndGiveThemBack()
    {
        using var stage = new Stage();
        var main = Begin(stage);
        stage.Tell(Stage.Said("two", Rude, time: 2));
        stage.Server.Hide(HimHere);
        stage.Server.Hide(new("Paul", "Workshop"));
        var group = stage.Model.Hidden.Single();
        Check.Same("Rude|Paul · Workshop", string.Join('|', group.People.Select(row => row.Name)));
        // Kept for the next time.
        Check.Same(2, stage.Store.Preferences.HiddenPeople.Single().Value.Count);
        using (var again = new Stage(store: stage.Store)) Check.That(again.Server.IsHidden(new("Rude")));
        group.People[0].Show();
        Check.Same("two", Texts(main));
        group.People[1].Show();
        Check.Same(0, stage.Model.Hidden.Count);
        Check.Same(0, stage.Store.Preferences.HiddenPeople.Count);
    }

    public void WhatWasKeptOfTheChatsHidesThemToo()
    {
        using var stage = new Stage();
        stage.Model.Preferences = stage.Model.Preferences with { KeepsChats = true };
        var main = Begin(stage);
        stage.Store.SaveChatDay(stage.Server.Saved.Id, "chat-1", new(2026, 12, 21), [new("Bob", "a lemon", false, false, 1_000), new("Rude", "a rotten lemon", false, false, 1_001)]);
        var archive = new ArchiveModel(stage.Model, stage.Server, 1);
        stage.Thread.Run();
        Check.Same(2, archive.Lines.Count);
        stage.Server.Hide(HimHere);
        archive.Again();
        stage.Thread.Run();
        Check.Same(1, archive.Lines.Count);
        archive.Find("rotten");
        stage.Thread.Run();
        Check.Same(0, archive.Days.Count);
        stage.Server.ChatSearch.Find("lemon");
        stage.Thread.Advance(2);
        Check.Same("a lemon", string.Join('|', stage.Server.ChatSearch.Hits.Select(hit => hit.Text)));
        // Nor does the quick search find them, or what they said.
        stage.Tell(Stage.Said("lemon again", Rude, time: 5));
        var provider = new LiveSearchProvider(stage.Model);
        IReadOnlyList<SearchResult> kept = [];
        provider.Kept(new SearchQuery("rotten"), () => false, given => kept = given);
        stage.Thread.Run();
        Check.Same("0 0 0", $"{kept.Count} {provider.Local(new SearchQuery("rude")).Count(result => result.Section == SearchSection.People)} {provider.Local(new SearchQuery("lemon again")).Count(result => result.Section == SearchSection.Chats)}");
        stage.Server.ShowAgain(HimHere);
        stage.Thread.Advance(2);
        Check.Same(3, stage.Server.ChatSearch.Hits.Count);
        Check.That(main is not null);
    }

    // Reports

    public void AReportHoldsWhatIsNeededAndNoMore()
    {
        using var stage = new Stage();
        var main = Begin(stage);
        stage.Tell(Stage.Said("mean words", Rude, time: 2));
        stage.Tell(Stage.Said("mine", Stage.Me, time: 3, own: true));
        var lines = main.Transcript.Lines.Where(line => line.Said is not null).ToList();
        Check.That(stage.Server.About(main, lines[1]) is null && stage.Server.About(main.People.First(person => person.IsSelf)) is null);
        var draft = new ReportDraft(stage.Server, stage.Server.About(main, lines[0])!) { Comment = " Every day. ", AlsoHides = true };
        Check.Same("Report_Title(Rude) mean words True Report_About", $"{draft.Title} {draft.Quote} {draft.CanHide} {draft.Explanation}");
        Check.That(!draft.CanSend);
        draft.Reason = ReportReason.HateOrViolence;
        string? problem = "";
        draft.Send(told => problem = told);
        Check.Same(new ReportSendCommand("hate_or_violence", "Rude", 7, 1, Quote: "mean words", Comment: "Every day."), stage.Sent<ReportSendCommand>());
        // Refused, nobody is hidden and all that was written stays.
        stage.Answer("permission_denied");
        Check.Same("Report_TooMany False", $"{problem} {stage.Server.IsHidden(HimHere)}");
        draft.Send(told => problem = told);
        stage.Answer("timeout");
        Check.Same("Report_NotSent", problem);
        draft.Send(told => problem = told);
        stage.Answer();
        Check.That(problem is null && stage.Server.IsHidden(HimHere));
    }

    public void WhereNobodyReceivesItItIsCopied()
    {
        using var stage = new Stage();
        Begin(stage);
        var draft = new ReportDraft(stage.Server, new("Rude", "Workshop", Thread: "T", Quote: "one\ntwo")) { Reason = ReportReason.Spam, Comment = "Look" };
        string? problem = null;
        draft.Send(told => problem = told);
        Check.Same("Workshop", stage.Sent<ReportSendCommand>().Author);
        stage.Answer("user_not_found");
        Check.Same("Report_NotReceived False False", $"{problem} {draft.IsReceived} {draft.CanSend}");
        Check.Same("Rude · Workshop — Report_Spam\n\n> one\n> two\n\nLook", draft.Copied);
        stage.Tell(new ServerEvent("X", "", "1", "", 3, 5_000, 0, "c", true, 1, false));
        Check.That(!new ReportDraft(stage.Server, HimHere).IsReceived);
    }

    /// <summary>Whoever looks after the server alone would write to themselves.</summary>
    public void WhoReceivesTheReportsAloneIsToldSo()
    {
        using var stage = new Stage();
        Begin(stage);
        stage.Tell(new PrivilegesEvent(["wired.account.user.ban_users"]));
        var draft = new ReportDraft(stage.Server, new("Rude", "Workshop", Thread: "T")) { Reason = ReportReason.Spam, Comment = "Look" };
        string? problem = null;
        draft.Send(told => problem = told);
        stage.Answer("user_not_found");
        Check.Same("Report_OnlyYou Report_OnlyYou False True", $"{problem} {draft.Explanation} {draft.CanSend} {draft.IsForOneself}");
    }

    public void AThreadOrAPostIsQuotedWithTheNamesOfItsPictures()
    {
        using var stage = new Stage();
        var boards = Boards(stage);
        boards.SelectedThread = boards.Threads.First(thread => thread.Id == "A2");
        stage.Tell(new ThreadPostsEvent("A2", [new("", "", "bad", false, 7, []), new("P1", "Rude", "worse", false, 8, [new("f1", "me.png", "image/png", 10, "", false), new("f2", "a.zip", "application/zip", 10, "", false)])], true, true, false));
        var thread = stage.Server.About(boards.SelectedThread!)!;
        Check.Same("Rude A2 True theirs/bad", $"{thread.Nick} {thread.Thread} {thread.Post is null} {thread.Quote.Replace('\n', '/')}");
        var post = stage.Server.About(boards.Posts[1])!;
        Check.Same("A2 P1 worse/[picture: me.png]/[file: a.zip]", $"{post.Thread} {post.Post} {post.Quote.Replace('\n', '/')}");
        Check.Same(thread, stage.Server.About(boards.Posts[0]));
    }
}
