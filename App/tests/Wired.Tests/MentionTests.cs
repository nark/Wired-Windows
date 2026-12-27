using Wired.Bridge;
using Wired.ViewModels;

namespace Wired.Tests;

/// <summary>What names the user, and what completes a nickname. The rule itself is tried with the library: here, what the program does of it.</summary>
internal sealed class MentionTests
{
    private static ChatMessageEvent Said(string text, uint chat = 1, long time = 0, bool isMention = true) => Stage.Said(text, chat: chat, time: time) with { Mention = isMention ? true : null, Message = $"m{chat}-{time}" };

    private static (Stage Stage, ChatModel Main, ChatModel Other, List<Notice> Raised) Begin()
    {
        var stage = new Stage();
        var main = stage.Online();
        stage.Tell(new ChatsEvent([new(1, "Main", true, false, false), new(2, "Other", true, false, false)]));
        var raised = new List<Notice>();
        stage.Model.Notices.Raised += raised.Add;
        return (stage, main, stage.Server.Chats[1], raised);
    }

    public void InTheChatOnScreenItOnlyStandsOut()
    {
        var (stage, main, _, raised) = Begin();
        using var _ = stage;
        stage.Tell(Said($"@{stage.Server.CurrentNick} tu viens ? https://example.org/{stage.Server.CurrentNick}"));
        stage.Thread.Advance(5);
        var line = main.Transcript.Lines[^1];
        Check.That(raised.Count == 0 && line.IsMention && line.Mark == 0 && !line.IsTinted && main.Mentions == 0 && !stage.Server.HasMentions);
        Check.That(line.Pieces[0] is { Text: var name, Style: TextStyle.Named } && name == "@" + stage.Server.CurrentNick && line.Pieces.Count(piece => piece.Style.HasFlag(TextStyle.Named)) == 1, "in the text, not in the address");
        Check.That(line.Spoken.StartsWith("Line_Mentions ", StringComparison.Ordinal) && line.ToString() == line.Spoken);
        // Seen once it is in view, by who looks.
        Check.That(main.Transcript.MentionsToSee.Single() == line);
        stage.Model.IsActive = false;
        main.Transcript.Seen(line);
        Check.Same(1, main.Transcript.MentionsToSee.Count);
        stage.Model.IsActive = true;
        main.Transcript.Seen(line);
        Check.Same(0, main.Transcript.MentionsToSee.Count);
        // Without a mention, nothing of all that.
        stage.Tell(Said("bonjour", isMention: false));
        Check.That(!main.Transcript.Lines[^1].IsMention && main.Transcript.MentionsToSee.Count == 0);
    }

    public void InAnActionTheNameAloneIsSetOff()
    {
        var (stage, main, _, _) = Begin();
        using var _ = stage;
        stage.Tell(Said($"attend {stage.Server.CurrentNick} **ici**") with { Action = true });
        var line = main.Transcript.Lines[^1];
        Check.Same($"Bob attend |{stage.Server.CurrentNick}| **ici**", string.Join('|', line.ActedPieces.Select(piece => piece.Text)).Replace("Bob |attend", "Bob attend", StringComparison.Ordinal));
        Check.That(line.ActedPieces.Single(piece => piece.Style.HasFlag(TextStyle.Named)).Text == stage.Server.CurrentNick && line.Acted == string.Concat(line.ActedPieces.Select(piece => piece.Text)));
        stage.Tell(Said("attend", isMention: false) with { Action = true });
        Check.Same("Bob attend", main.Transcript.Lines[^1].ActedPieces.Single().Text);
        // On the colour of a watched word, that colour stays.
        stage.Model.Preferences = stage.Model.Preferences with { WatchedWords = [new("jardin", WatchColor.Green)] };
        stage.Tell(Said($"{stage.Server.CurrentNick}, au jardin"));
        Check.That(main.Transcript.Lines[^1] is { IsMention: true, IsTinted: true, Mark: 1 + (int)WatchColor.Green });
    }

    /// <summary>The colours of links that Windows makes of its usual blue, which Paint.Mention takes: on a message, on the ground of the window, and on the disc of an icon.</summary>
    public void TheColourOfANameIsRead()
    {
        static Rgb Of(int rgb) => new((rgb >> 16) / 255.0, (rgb >> 8 & 255) / 255.0, (rgb & 255) / 255.0);
        foreach (var ground in new[] { 0xFBFBFB, 0xF3F3F3, 0xEAEAEA }) Check.That(Of(0x003E92).Contrast(Of(ground)) >= 4.5, $"{ground:X}");
        foreach (var ground in new[] { 0x2B2B2B, 0x202020, 0x323232 }) Check.That(Of(0x99EBFF).Contrast(Of(ground)) >= 4.5, $"{ground:X}");
    }

    public void ElsewhereItIsToldEvenInFront()
    {
        var (stage, main, other, raised) = Begin();
        using var _ = stage;
        stage.Tell(Said("un message", 2, isMention: false));
        stage.Thread.Advance(2);
        Check.That(raised.Count == 0 && other is { Unread: 1, Mentions: 0 });
        stage.Tell(Said("Me, tu viens ?", 2, 5));
        stage.Thread.Advance(2);
        Check.That(raised.Single() is { Title: "Notice_Mentioned(Bob)", Text: "Me, tu viens ?", HasSound: true, IsQuiet: false } notice && notice.Place == $"Other · {stage.Server.Name}");
        Check.That(other is { Unread: 2, Mentions: 1, HasMentions: true } && stage.Server is { ChatMentions: 1, HasMentions: true, Mentions: 1 });
        Check.Same("Talk_AccessibleMentions(Other,2,1)", other.AccessibleName);
        Check.That(stage.Server.AccessibleName.StartsWith("Server_AccessibleMentions(", StringComparison.Ordinal));
        // The click leads to the message, which was some way up.
        for (var number = 0; number < 200; number++) stage.Tell(Said($"suite {number}", 2, 10 + number, isMention: false));
        var withdrawn = new List<string>();
        stage.Model.Notices.Withdrawn += withdrawn.Add;
        Check.That(stage.Model.Open(raised[0].Target));
        Check.That(stage.Server.SelectedChat == other && other.Transcript.Wanted?.Text == "Me, tu viens ?" && other.Transcript.Lines.Contains(other.Transcript.Wanted!));
        Check.That(other is { Unread: 0, Mentions: 0 } && !stage.Server.HasMentions && withdrawn.Contains(raised[0].Key));
        // A message that is gone leads to its chat.
        stage.Server.SelectedChat = main;
        other.Transcript.Clear();
        Check.That(stage.Model.Open(raised[0].Target) && stage.Server.SelectedChat == other && other.Transcript.Wanted is null);
        Check.That(stage.Model.Open($"{stage.Server.Saved.Id:N}/mention/2/x/y") && stage.Model.Open($"{stage.Server.Saved.Id:N}/mention/9"));
    }

    public void OneNoticeForOneMessage()
    {
        var (stage, _, _, raised) = Begin();
        using var _ = stage;
        stage.Model.IsActive = false;
        void Choose(params Happening[] notified) { raised.Clear(); stage.Thread.Advance(90); stage.Model.Preferences = stage.Model.Preferences with { Tidings = new(notified, [], []), WatchedWords = [new("jardin")] }; }
        string Titles() { stage.Thread.Advance(2); return string.Join('|', raised.Select(notice => notice.Title)); }
        Choose(Happening.Mentioned, Happening.Watched, Happening.ChatSaid);
        stage.Tell(Said("Me, au jardin"));
        Check.Same("Notice_Mentioned(Bob)", Titles());
        // Not told of as a mention, it is still a message.
        Choose(Happening.ChatSaid);
        stage.Tell(Said("Me, encore"));
        Check.That(Titles().StartsWith("Bob — ", StringComparison.Ordinal) && raised[0].Text == "Me, encore");
        Choose(Happening.Watched);
        stage.Tell(Said("Me, rien"));
        stage.Tell(Said("au jardin", isMention: false));
        Check.That(Titles().StartsWith("Bob — ", StringComparison.Ordinal) && raised.Single().Text.StartsWith("au jardin", StringComparison.Ordinal));
        Choose();
        stage.Tell(Said("Me, silence"));
        Check.Same("", Titles());
        // Its own button of the taskbar, and a line in the main chat for one that comes elsewhere.
        var called = 0;
        stage.Model.Notices.Called += _ => called++;
        stage.Model.Preferences = stage.Model.Preferences with { Tidings = new([], [Happening.Mentioned], [Happening.Mentioned]) };
        stage.Tell(Said("Me, ici", 2));
        stage.Tell(Said("rien", 2, isMention: false));
        Check.That(called == 1 && stage.Server.Chats[0].Transcript.Lines[^1].Text == "Told_Mentioned(Bob,Other,Me, ici)");
    }

    public void SeveralComeUpSoonerThanMessages()
    {
        var (stage, _, _, raised) = Begin();
        using var _ = stage;
        stage.Tell(Said("Me un", 2));
        stage.Thread.Advance(2);
        stage.Tell(Said("Me deux", 2, 1));
        stage.Thread.Advance(2);
        stage.Thread.Advance(10);
        stage.Tell(Said("Me trois", 2, 2));
        stage.Thread.Advance(2);
        Check.That(raised.Count == 3 && raised[1].IsQuiet && !raised[2].IsQuiet && raised[2].Key == raised[0].Key && raised[2].Target != raised[0].Target);
    }

    public void FromOneMentionToTheNext()
    {
        var (stage, main, other, _) = Begin();
        using var _ = stage;
        Check.That(!stage.Server.GoToMention());
        stage.Tell(Said("Me 1", 1, 1));
        for (var number = 0; number < 300; number++) stage.Tell(Said($"suite {number}", 1, 10 + number, isMention: false));
        stage.Tell(Said("Me 2", 1, 900));
        stage.Tell(Said("Me 3", 2, 1));
        Check.That(!main.Transcript.Lines.Any(line => line.Text == "Me 1"), "it is out of the list");
        Check.That(stage.Server.GoToMention() && main.Transcript.Wanted?.Text == "Me 1" && main.Transcript.Lines.Contains(main.Transcript.Wanted));
        main.Transcript.Seen(main.Transcript.Wanted!);
        Check.That(stage.Server.GoToMention() && main.Transcript.Wanted?.Text == "Me 2");
        main.Transcript.Seen(main.Transcript.Wanted!);
        Check.That(stage.Server.GoToMention() && stage.Server.SelectedChat == other && other.Transcript.Wanted?.Text == "Me 3");
        other.Transcript.Seen(other.Transcript.Wanted!);
        Check.That(!stage.Server.GoToMention());
        // Taken away with the rest.
        stage.Tell(Said("Me 4", 1, 5_000));
        main.Transcript.Clear();
        Check.That(!stage.Server.GoToMention() && main.Transcript.MentionsToSee.Count == 0);
    }

    // The boards

    private static (Stage Stage, BoardsModel Boards, List<Notice> Raised) Boards()
    {
        var (stage, _, _, raised) = Begin();
        stage.Tell(new PrivilegesEvent(["wired.account.board.read_boards", "wired.account.board.add_posts"]));
        stage.Tell(new BoardsEvent([new("A", true, true), new("A/B", true, true)]));
        stage.Tell(new ThreadsEvent("A", [new("t", "A", "Semis", "Bob", false, 0, 1)], true, true, false));
        stage.Tell(new ThreadsEvent("A/B", [], true, true, false));
        var boards = stage.Server.Boards;
        boards.MarkAllRead();
        return (stage, boards, raised);
    }

    private static ThreadChangedEvent Replied(Stage stage, uint number, string text, bool? isMention = true) =>
        new("replied", "t", "A", "Semis", "Bob", number, $"p{number}", stage.Clock.GetUtcNow().ToUnixTimeMilliseconds() + number, false, null, $"p{number}", text, isMention);

    public void OnTheBoards()
    {
        var (stage, boards, raised) = Boards();
        using var _ = stage;
        stage.Tell(Replied(stage, 1, "rien", null));
        stage.Thread.Advance(2);
        Check.That(raised.Count == 0 && boards is { Unread: 1, Mentions: 0 });
        stage.Tell(Replied(stage, 2, "et toi, Me ?"));
        stage.Thread.Advance(2);
        Check.That(raised.Single() is { Title: "Notice_Mentioned(Bob)", Text: "et toi, Me ?", HasSound: true } first && first.Place == $"Semis · {stage.Server.Name}");
        Check.That(boards is { Mentions: 1, HasMentions: true } && boards.Boards[0].Mentions == 1 && boards.Boards[1].Mentions == 0 && stage.Server is { HasBoardMentions: true, HasMentions: true });
        // The first text of a thread too, on the servers that say it.
        var now = stage.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        stage.Tell(new ThreadChangedEvent("added", "u", "A/B", "Samedi", "Bob", 0, null, null, false, new("u", "A/B", "Samedi", "Bob", false, 0, now), null, "Me, tu viens ?", true));
        stage.Thread.Advance(2);
        Check.That(raised.Count == 2 && raised[1].Text == "Me, tu viens ?" && boards.Mentions == 2 && boards.Boards[0].Mentions == 2 && boards.Boards[1].Mentions == 1);
        // The click opens the post; read, nothing is left of it.
        stage.Model.Open(raised[0].Target);
        Check.That(stage.Server.Section == Section.Boards && boards.SelectedThread is { Id: "t", HasMention: true });
        var me = stage.Server.CurrentNick;
        PostModel? opened = null;
        boards.Opened += post => opened = post;
        stage.Tell(new ThreadPostsEvent("t", [new("", "Bob", "x", false, 0, []), new("p1", "Bob", "rien", false, 1, []), new("p2", "Bob", $"> {me}\n\net toi, {me} ?", false, 2, [], null, null, true)], true, true, false));
        Check.That(opened is { Id: "p2", IsMention: true } && boards.SelectedThread is { HasMention: false } && boards.Mentions == 1);
        Check.That(opened!.Blocks is [{ IsQuote: true } quote, { IsQuote: false } answer] && quote.Pieces.All(piece => !piece.Style.HasFlag(TextStyle.Named)) && answer.Pieces.Any(piece => piece.Text == me && piece.Style == TextStyle.Named));
        // The one on screen is read as it comes.
        stage.Tell(Replied(stage, 3, "Me encore"));
        stage.Thread.Advance(2);
        Check.That(raised.Count == 2 && boards.Mentions == 1);
        // To the one that is left, by the key.
        Check.That(stage.Server.GoToMention() && boards.SelectedThread?.Id == "u");
        stage.Tell(new ThreadPostsEvent("u", [new("", "Bob", "Me, tu viens ?", false, 0, [], null, null, true)], true, true, false));
        Check.That(!stage.Server.HasMentions && !stage.Server.GoToMention());
        // One that is not known any more leads to the boards.
        stage.Server.Section = Section.Chat;
        Check.That(stage.Model.Open($"{stage.Server.Saved.Id:N}/post/gone/p9") && stage.Server.Section == Section.Boards);
    }

    public void OnesOwnWordsAndCorrectionsNameNobody()
    {
        var (stage, boards, raised) = Boards();
        using var _ = stage;
        stage.Tell(Replied(stage, 1, "Me, noté pour moi") with { Nick = stage.Server.CurrentNick, Own = true });
        // A post that was changed is told as a new one, without one more reply.
        stage.Tell(Replied(stage, 1, "corrigé : Me"));
        stage.Thread.Advance(2);
        Check.That(raised.Count == 0 && boards.Mentions == 0);
        // Marked as read without being opened.
        stage.Tell(Replied(stage, 2, "Me !"));
        Check.Same(1, boards.Mentions);
        boards.MarkAllRead();
        Check.That(boards.Mentions == 0 && !stage.Server.HasMentions);
    }

    // Completing

    private static NickCompletion Completing(Stage stage, params string[] nicks) => new(stage.Bridge, stage.Texts, () => nicks);

    public void AListOpensAfterTheSign()
    {
        using var stage = new Stage();
        var list = Completing(stage, "Marc", "Léa", "Marie", "Luc");
        Check.That(!list.Update("bonjour", 7) && !list.IsOpen);
        Check.That(list.Update("bonjour @", 9) && list.Nicks.SequenceEqual(["Marc", "Léa", "Marie", "Luc"]) && list is { Selected: 0, Spoken: "Nicks_Spoken(Marc,1,4)" });
        list.Move(-1);
        Check.Same(3, list.Selected);
        list.Move(1);
        list.Move(2);
        Check.Same("Nicks_Spoken(Marie,3,4)", list.Spoken);
        // The one that was chosen stays so while the list gets shorter.
        Check.That(list.Update("bonjour @M", 10) && list.Nicks.SequenceEqual(["Marc", "Marie"]) && list.Selected == 1);
        Check.That(list.Choose("bonjour @M") is { Start: 8, Length: 2, Text: "@Marie ", Cursor: 15 } && !list.IsOpen);
        // Put away, it does not come back for the same word, unless it is asked for.
        list.Update("@M", 2);
        list.Dismiss();
        Check.That(!list.Update("@Ma", 3) && list.Update("@Ma", 3, isAsked: true) && list.IsOpen);
        list.Dismiss();
        Check.That(!list.Update("@Mar", 4) && !list.Update("bonjour", 7) && list.Update("@M", 2), "another word opens it again");
        // A click that comes after the text has changed.
        Check.That(list.Choose("@Mx") is null && !list.IsOpen && list.Choose("@Mx", 7) is null);
        // By Tab, without the sign.
        Check.That(!list.Update("bonjour l", 9) && list.Update("bonjour l", 9, isAsked: true) && list.Nicks.SequenceEqual(["Léa", "Luc"]));
        Check.That(list.Choose("bonjour l", 1) is { Start: 8, Length: 1, Text: "Luc ", Cursor: 12 });
        Check.That(!list.Update("bonjour ", 8, isAsked: true) && !list.Update("@M", 99) && !list.Update("", 0));
    }

    public void WhoIsProposed()
    {
        var (stage, boards, _) = Boards();
        using var _ = stage;
        stage.Tell(new ChatPeopleEvent(1, [new(9, "Zoé", "", false, 0), Stage.Me, Stage.Bob, new(4, "Ana", "", false, 0)]));
        stage.Tell(new ChatPersonEvent(1, "joined", new(12, "Eve", "", false, 0), false));
        Check.That(stage.Server.Chats[0].Completion!.Update("@", 1) && stage.Server.Chats[0].Completion!.Nicks.SequenceEqual(["Bob", "Ana", "Zoé", "Eve"]), "in the order they came, without oneself");
        stage.Model.Open($"{stage.Server.Saved.Id:N}/post/t/");
        stage.Tell(new ThreadPostsEvent("t", [new("", "Bob", "x", false, 0, []), new("p1", "Partie", "y", false, 1, []), new("p2", "Ana", "z", false, 2, []), new("p3", stage.Server.CurrentNick, "moi", true, 3, [])], true, true, false));
        Check.That(boards.Completion!.Update("@", 1) && boards.Completion.Nicks.SequenceEqual(["Ana", "Partie", "Bob", "Zoé", "Eve"]), "who writes there, the last first, then who is there");
        IComposer talk = new ConversationModel(stage.Server, new("c", "Bob", null, 0, []));
        Check.That(talk.Completion is null, "nobody is named in a private message");
    }
}

/// <summary>Searches limited to a folder, and the limits of the transfers.</summary>
internal sealed class FolderSearchTests
{
    private static FileEntry File(string path, string kind = "file") => new(path, path.Split('/')[^1], kind, 1, 0, true, true);

    private static (Stage Stage, FilesModel Files) Begin(string path = "/Album")
    {
        var stage = new Stage();
        stage.Online();
        stage.Tell(new PrivilegesEvent(["wired.account.file.search_files"]));
        stage.Server.Section = Section.Files;
        stage.Tell(new FilesEvent("/", [File("/Album", "folder")], true, true, false));
        if (path != "/") { stage.Server.Files.Go(path); stage.Tell(new FilesEvent(path, [], true, true, false)); }
        return (stage, stage.Server.Files);
    }

    public void InTheFolderOneWasIn()
    {
        var (stage, files) = Begin();
        using var _ = stage;
        files.Find("photo");
        Check.That(files is { HasSearchFolder: true, SearchFolder: "/Album", SearchFolderName: "File_InFolder(Album)", SearchesFolderOnly: false } && stage.Sent<FilesSearchCommand>() is { Text: "photo", Folder: null });
        files.SearchesFolderOnly = true;
        Check.That(stage.Sent<FilesSearchCommand>() is { Text: "photo", Folder: "/Album" } && files.Entries.Count == 0);
        // The answer of the search in the whole server comes late, and so does one that failed.
        stage.Tell(new FilesFoundEvent("photo", [File("/ailleurs/photo")], true, true, false));
        Check.That(files.Entries.Count == 0 && files.Shelf.IsLoading);
        stage.Tell(new FilesFoundEvent("photo", [File("/Album/photo 1")], true, false, false, "/Album"));
        stage.Tell(new FilesFoundEvent("photo", [File("/Album/photo 2")], false, true, false, "/Album"));
        Check.That(files.Entries.Count == 2 && files.FoundText == "File_Found(2)");
        // The folder stays while one looks for something else, and the choice is kept for the next time.
        files.Find("photos");
        Check.That(stage.Sent<FilesSearchCommand>() is { Text: "photos", Folder: "/Album" });
        files.Find("");
        Check.That(files is { IsSearching: false, HasSearchFolder: false, SearchesFolderOnly: true });
        files.Go("/");
        files.Find("photo");
        Check.That(!files.HasSearchFolder && stage.Sent<FilesSearchCommand>().Folder is null, "at the top, everywhere");
    }

    public void WhatTheServerCannotGive()
    {
        var (stage, files) = Begin();
        using var _ = stage;
        files.Find("a");
        stage.Tell(new FilesFoundEvent("a", [File("/a")], true, true, false, null, "reached"));
        Check.Same("File_FoundOne File_Limit", files.FoundText);
        files.SearchesFolderOnly = true;
        stage.Tell(new FilesFoundEvent("a", [], true, true, false, "/Album", "elsewhere"));
        Check.Same("File_Found(0) File_LimitElsewhere", files.FoundText);
        files.Find("ab");
        stage.Tell(new FilesFoundEvent("ab", [], true, true, false, "/Album"));
        Check.Same("", files.FoundText);
    }

    public void SpeedsAreNeverLost()
    {
        foreach (var bytes in new uint[] { 0, 1, 500, 999, 1_000, 1_499, 102_400, 2_000_000, uint.MaxValue }) Check.Same(bytes, SpeedLimit.Of(SpeedLimit.Shown(bytes)));
        Check.That(SpeedLimit.Of(0.0001) == 1 && SpeedLimit.Of(double.NaN) == 0 && SpeedLimit.Of(-5) == 0 && SpeedLimit.Of(1e18) == uint.MaxValue && SpeedLimit.Shown(500) == 0.5);
        using var stage = new Stage();
        stage.Online();
        // Another client, or the file of the server, may have set any number of bytes: what is not touched is not sent.
        stage.Tell(new SettingsEvent("X", "", 10, 10, 500, 102_400, false, [], false, []));
        var settings = stage.Server.Administration.Settings!;
        Check.That(settings is { DownloadSpeed: 0.5, UploadSpeed: 102.4 });
        settings.Downloads = 3;
        settings.Save(_ => { });
        Check.That(stage.Sent<SettingsSaveCommand>() is { Downloads: 3, Uploads: null, DownloadSpeed: null, UploadSpeed: null });
        settings.DownloadSpeed = 0.75;
        settings.Save(_ => { });
        Check.Same(750u, stage.Sent<SettingsSaveCommand>().DownloadSpeed);
    }

    private static Account Zoe(params uint[] limits) => new("zoe", false, "", "", "", [], 0, 0, 0, 0, "", 0, 0, 0, 0, [], [], [.. LimitChoice.Known.Zip(limits, (name, value) => new Limit(name, value))]);

    public void TheLimitsOfAnAccount()
    {
        using var stage = new Stage();
        stage.Online();
        var draft = new AccountDraft(stage.Server, Zoe(2, 0, 500, 102_400), false, []);
        Check.That(draft is { HasLimits: true, HasChanges: false, CanSave: false } && draft.Limits.Select(limit => limit.Typed).SequenceEqual(["2", "0", 0.5.ToString(null, System.Globalization.CultureInfo.CurrentCulture), 102.4.ToString(null, System.Globalization.CultureInfo.CurrentCulture)]));
        // It counts while it is typed, letter by letter.
        draft.Limits[0].Typed = "";
        draft.Limits[0].Typed = "5";
        Check.That(draft is { CanSave: true } && draft.Changes.Single().Text == "Change_Text(Limit_download_limit,2,5)");
        foreach (var wrong in new[] { "x", "-1", "99999999999", "1 k", "2" + System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator + "5" })
        {
            draft.Limits[0].Typed = wrong;
            Check.That(draft is { CanSave: false, Problem: "Limit_Wrong(Limit_download_limit)" }, wrong);
        }
        draft.Limits[0].Typed = "0";
        draft.Save(_ => { });
        Check.That(stage.Sent<AccountSaveCommand>().Account.Limits!.Select(limit => limit.Value).SequenceEqual([0u, 0u, 500u, 102_400u]), "the others to the byte");
        draft.Changes.Single().Undo.Execute(null);
        Check.That(!draft.HasChanges && draft.Limits[0].Typed == "2");
        // A new one has none, and a server that says nothing of them is told nothing.
        Check.That(new AccountDraft(stage.Server, Zoe(2, 1, 5, 6), true, []).Limits.All(limit => limit.Typed == "0"));
        var older = new AccountDraft(stage.Server, Zoe() with { Limits = null }, false, []) { FullName = "Zoé" };
        older.Save(_ => { });
        Check.That(!older.HasLimits && stage.Sent<AccountSaveCommand>().Account.Limits is null);
        // One that keeps them and does nothing of them says so.
        Check.Same("Limits_AboutUser", draft.LimitsAbout);
        stage.Tell(new ServerEvent("X", "", "1", "", 3, 5_000, 0, "c", true, 1, false, null, "3.4", "3.5"));
        Check.Same("Limits_NotKept", draft.LimitsAbout);
    }

    public void WaitingAndEndingAnUpload()
    {
        using var stage = new Stage();
        stage.Online();
        TransferEvent Told(string state, uint position = 0, ulong done = 0, double speed = 0) => new(1, true, "a", state, position, done, 1_000, speed, "C:\\a", "/a");
        stage.Server.Transfers.Upload("C:\\a", "/", false);
        stage.Tell(Told("queued", 4));
        var transfer = stage.Server.Transfers.All.Single();
        Check.That(transfer is { Detail: "Transfer_Queued(4)", IsUncertain: true, CanGiveUp: true } && transfer.Pause.CanExecute(null) && transfer.Cancel.CanExecute(null));
        // Given up while it waits; a place told on the way changes nothing any more.
        transfer.Pause.Execute(null);
        stage.Tell(Told("queued", 3));
        stage.Tell(Told("cancelled"));
        Check.That(transfer is { IsPaused: true, Detail: "Transfer_Paused" } && stage.Sent<TransferCancelCommand>().Discard is null);
        stage.Server.Transfers.Upload("C:\\b", "/", false);
        stage.Tell(Told("running", done: 1_000) with { Transfer = 2 });
        Check.That(stage.Server.Transfers.All.First(one => one.Id == 2).Detail.StartsWith("Transfer_Finishing(", StringComparison.Ordinal));
    }
}
