using Wired.Bridge;
using Wired.ViewModels;
using Wired.ViewModels.Demo;

namespace Wired.Tests;

internal sealed class DemonstrationLanguageTests
{
    /// <summary>Whichever the language, the same servers, boards and files.</summary>
    public void InBothLanguages()
    {
        try
        {
            foreach (var isInEnglish in new[] { false, true })
            {
                DemoBridge.IsInEnglish = isInEnglish;
                using var stage = new Stage(answers: true);
                stage.Model.Start();
                stage.Thread.Run();
                var server = stage.Server;
                Check.Same(isInEnglish ? "Shared Garden Lounge" : "Jardin partagé Salon", $"{server.Name} {server.Chats[0].Name}");
                server.Section = Section.Boards;
                stage.Thread.Run();
                server.Boards.SelectedBoard = server.Boards.Boards.First(board => board.Name == (isInEnglish ? "Garden" : "Jardin"));
                stage.Thread.Run();
                Check.Same(2, server.Boards.Threads.Count);
                server.Section = Section.Files;
                stage.Thread.Run();
                Check.That(server.Files.Entries.Any(file => file.Name == (isInEnglish ? "Read me.txt" : "Lisez-moi.txt")));
            }
        }
        finally { DemoBridge.IsInEnglish = false; }
    }
}

internal sealed class HistoryTests
{
    private static readonly long Noon = new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

    public void ThePublicChatsAreKeptOnlyWhenAskedFor()
    {
        var store = new DemoStore();
        using (var stage = new Stage(store: store))
        {
            stage.Online();
            stage.Tell(Stage.Said("personne ne garde ceci"));
            stage.Model.Preferences = stage.Model.Preferences with { KeepsChats = true };
            stage.Tell(Stage.Said("gardé"));
            stage.Tell(Stage.Said("le mien", Stage.Me, own: true));
            stage.Tell(new ChatsEvent([new(1, "Main", true, false, false), new(9, "", true, false, false, null, true)]));
            stage.Tell(Stage.Said("en privé", chat: 9));
            stage.Thread.Advance(6);
        }
        var server = store.Servers[0].Id;
        Check.Same("gardé|le mien", string.Join('|', store.ChatDay(server, "chat-1", store.ChatDays(server, "chat-1").Single()).Select(line => line.Text)));
        Check.Same(0, store.ChatDays(server, "chat-9").Count);

        // The next time it is there, above what is said now; and the days before, one at a time.
        store.SaveChatDay(server, "chat-1", new(2026, 12, 20), [new("Bob", "dimanche", false, false, Noon - 3 * 86_400_000), new("Bob", "un fichier", false, false, Noon - 3 * 86_400_000 + 1, ["a.txt"])]);
        using var again = new Stage(store: store);
        var chat = again.Online();
        again.Tell(Stage.Said("aujourd’hui"));
        string Told() => string.Join('|', chat.Transcript.Lines.Select(line => line.Kind == LineKind.Day ? "—" : line.Text));
        Check.Same("—|dimanche|un fichier|—|gardé|le mien|aujourd’hui", Told());
        Check.That(!chat.Transcript.CanLoadOlder && chat.Transcript.Lines[2] is { JoinsAbove: true, Note: "Chat_KeptFiles(a.txt)" } && chat.Transcript.Lines[5].IsOwn);
        // Those one asked for stay as long as the chat did not go a thousand messages further.
        for (var index = 0; index < 900; index++) again.Tell(Stage.Said($"{index}", time: index));
        while (chat.Transcript.CanLoadOlder) chat.Transcript.LoadOlder();
        Check.Same("dimanche", chat.Transcript.Lines[1].Text);
        again.Model.ForgetChats();
        Check.Same(0, store.ChatDays(server, "chat-1").Count);
    }

    public void KeptChatsAreSealedByDay()
    {
        var folder = Directory.CreateTempSubdirectory("wired-tests-");
        try
        {
            var files = new HistoryFiles(folder.FullName, new Turned());
            var (server, day) = (Guid.NewGuid(), new DateOnly(2026, 12, 24));
            files.SaveChatDay(server, "chat-1", day, [new("Bob", "un secret", false, false, 1)]);
            files.Save(server, new("c", "Bob", null, 0, []));
            var path = Directory.GetFiles(folder.FullName, "*.day", SearchOption.AllDirectories).Single();
            Check.That(!File.ReadAllText(path).Contains("secret", StringComparison.Ordinal) && Path.GetFileName(path) == "2026-12-24.day");
            Check.That(files.ChatDays(server, "chat-1").Single() == day && files.ChatDay(server, "chat-1", day).Single().Text == "un secret");
            File.WriteAllText(path, "abîmé");
            Check.Same(0, files.ChatDay(server, "chat-1", day).Count);
            files.ForgetChats();
            Check.That(files.ChatDays(server, "chat-1").Count == 0 && files.Conversations(server).Count == 1, "the private messages stay");
        }
        finally { folder.Delete(recursive: true); }
    }

    private sealed class Turned : ISealer
    {
        public byte[]? Seal(string purpose, ReadOnlySpan<byte> content) { var turned = content.ToArray(); Array.Reverse(turned); return turned; }
        public byte[]? Open(string purpose, byte[] closed) => Seal(purpose, closed);
    }

    public void SmileysAndWatchedWords()
    {
        foreach (var (typed, sent) in new[] { ("salut :)", "salut 😊"), (":D\n<3", "😀\n❤️"), ("http://a:)b", "http://a:)b"), ("`:)`", "`:)`"), ("c++ +1", "c++ 👍") }) Check.Same(sent, Smileys.Replace(typed));
        using var stage = new Stage();
        var chat = stage.Online();
        chat.Draft = "oui :)";
        chat.Send.Execute(null);
        Check.Same("oui 😊", stage.Sent<ChatSayCommand>().Text);
        stage.Model.Preferences = stage.Model.Preferences with { ReplacesSmileys = false, WatchedWords = [new("Jardin", WatchColor.Green), new("samedi matin", WatchColor.Red)] };
        chat.Draft = "oui :)";
        chat.Send.Execute(null);
        Check.Same("oui :)", stage.Sent<ChatSayCommand>().Text);
        foreach (var (text, isMarked) in new[] { ("au jardin !", true), ("samedi matin ?", true), ("samedi", false), ("jardinage", false) })
        {
            stage.Tell(Stage.Said(text));
            Check.That(chat.Transcript.Lines[^1].IsTinted == isMarked && chat.Transcript.Lines[^1].Mark == (!isMarked ? 0 : 1 + (int)(text.Contains("jardin", StringComparison.Ordinal) ? WatchColor.Green : WatchColor.Red)), text);
        }
        stage.Tell(Stage.Said("mon jardin", Stage.Me, own: true));
        Check.That(!chat.Transcript.Lines[^1].IsTinted);
    }
}

internal sealed class ManagementTests
{
    public void APausedTransferAndOneGivenUp()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Server.Section = Section.Files;
        stage.Tell(new FilesEvent("/", [new("/a", "a", "file", 10, 0, true, true)], true, true, false));
        stage.Server.Files.Download(stage.Server.Files.Entries, "C:\\D");
        TransferEvent Told(string state, ulong number = 5) => new(number, false, "a", state, 0, 5, 10, 0, "x", "/a");
        stage.Tell(Told("running"));
        var transfer = stage.Server.Transfers.All.Single();
        transfer.Pause.Execute(null);
        Check.Same(null, stage.Sent<TransferCancelCommand>().Discard);
        stage.Tell(Told("cancelled"));
        Check.That(transfer is { IsPaused: true, CanRetry: true, Detail: "Transfer_Paused" });
        transfer.Retry.Execute(null);
        stage.Tell(Told("running", 6));
        stage.Server.Transfers.All.Single().Cancel.Execute(null);
        Check.That(stage.Sent<TransferCancelCommand>() is { Transfer: 6, Discard: true });
        stage.Tell(Told("cancelled", 6));
        Check.That(!stage.Server.Transfers.HasAny, "given up, it leaves nothing");
    }

    public void OnlyWhatChangedOfAFileIsSent()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Tell(new PrivilegesEvent(["wired.account.file.get_info", "wired.account.file.set_comment", "wired.account.file.set_type", "wired.account.file.set_permissions"]));
        FileCard? card = null;
        var file = new FileModel(stage.Server, new("/D", "D", "folder", 0, 0, true, true));
        stage.Server.Files.Look(file, found => card = found);
        stage.Tell(new FilesInfoEvent(file.Entry, "avant", "", "", null, 2));
        var details = card!.Details;
        Check.That(details is { CanComment: true, CanLabel: false, CanChangeKind: true, CanChangeRights: false });
        string? told = "?";
        details.Save(" avant ", 5, "folder", null, problem => told = problem);
        Check.That(told is null && stage.Count<FilesCommentCommand>() + stage.Count<FilesLabelCommand>() + stage.Count<FilesKindCommand>() == 0);
        told = "?";
        details.Save("après", 5, "dropbox", BoardsModel.UsualRights("me"), problem => told = problem);
        stage.Answer();
        Check.That(told == "?" && stage.Sent<FilesKindCommand>().Kind == "dropbox" && stage.Count<FilesSetRightsCommand>() == 0);
        stage.Answer("permission_denied");
        Check.That(told == "Reason_permission_denied" && stage.Count<FilesSetRightsCommand>() == 0, "it stops at the first refusal");
    }

    public void AnnouncementsAreAConversation()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Tell(new BroadcastEvent(Stage.Bob, "Maintenance ce soir", 1_766_000_000_000));
        var announcements = stage.Server.Messages.All.Single();
        Check.That(announcements is { IsAnnouncements: true, CanWrite: false, CanAttach: false, Title: "Announcements_Title", Preview: "Maintenance ce soir", Unread: 1 });
        Check.Same("Bob", announcements.Transcript.Lines[^1].Nick);
        stage.Tell(new PrivilegesEvent(["wired.account.message.broadcast"]));
        stage.Server.Messages.ShowAnnouncements();
        announcements.Draft = "C’est fini";
        announcements.Send.Execute(null);
        Check.That(stage.Sent<BroadcastSendCommand>().Text == "C’est fini" && stage.Count<ConversationSendCommand>() == 0);
        // The next session of the bridge has nothing to do with it.
        stage.Server.Disconnect.Execute(null);
        stage.Server.Connect.Execute(null);
        Check.That(!stage.Bridge.Sent.Select(sent => sent.Command).OfType<ConversationRestoreCommand>().Any());
    }

    public void BoardsAndTheirOrder()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Server.Section = Section.Boards;
        var boards = stage.Server.Boards;
        stage.Tell(new BoardsEvent([new("A", true, true), new("A/B", true, true), new("A/B/C", true, true), new("D", true, true)]));
        var b = boards.Boards.Single(board => board.Path == "A/B");
        Check.That(b.Parent == "A" && !boards.CanRename && !boards.CanMoveBoards);
        Check.Same("|D", string.Join('|', boards.PlacesFor(b)));
        boards.Rename(b, "Z", _ => { });
        Check.That(stage.Sent<BoardRenameCommand>() is { Path: "A/B", To: "A/Z" });
        boards.Move(b, "", _ => { });
        Check.Same("B", stage.Sent<BoardMoveCommand>().To);
        Check.That(boards.Problem("a/b") is not null && boards.Problem(" ") is not null && boards.Problem("Été") is null);
        Rights? rights = null;
        boards.ReadRights(b, (found, _) => rights = found);
        stage.Tell(new BoardRightsEvent("A/B", BoardsModel.UsualRights("admin")));
        Check.Same("admin", rights?.Owner);

        boards.SelectedBoard = boards.Boards[0];
        stage.Tell(new ThreadsEvent("A", [new("1", "A", "b", "x", false, 5, 10, 40), new("2", "A", "a", "x", false, 1, 30, 35), new("3", "A", "c", "x", false, 9, 20, 25)], true, true, false));
        string Shown() => string.Concat(boards.Threads.Select(thread => thread.Id));
        Check.Same("123", Shown());
        foreach (var (order, wanted) in new[] { (ThreadOrder.Newest, "231"), (ThreadOrder.Subject, "213"), (ThreadOrder.MostAnswered, "312"), (ThreadOrder.LastAnswer, "123") }) { boards.Order = order; Check.Same(wanted, Shown()); }
        stage.Clock.Advance(TimeSpan.FromSeconds(1));
        stage.Tell(new ThreadChangedEvent("replied", "3", "A", null, "Bob", 10));
        Check.Same("312", Shown());
        stage.Tell(new ThreadChangedEvent("deleted", "1"));
        Check.Same("32", Shown());
    }

    private static readonly string[] All = ["wired.account.account.list_accounts", "wired.account.account.read_accounts", "wired.account.account.edit_users", "wired.account.account.create_users", "wired.account.account.delete_users", "wired.account.log.view_log", "wired.account.chat.set_topic"];
    private static Account Account(string name, params string[] privileges) => new(name, false, "", "", "", [], 0, 0, 0, 0, "", 0, 0, 0, 0, privileges, ["wired.account.chat.set_topic", "wired.account.user.ban_users", "wired.account.future.new_thing"]);

    public void AccountsAsThoseInChargeSeeThem()
    {
        using var stage = new Stage();
        stage.Online();
        var model = stage.Server.Administration;
        Check.That(!model.IsAllowed);
        stage.Tell(new PrivilegesEvent(All));
        Check.Same("Dashboard Log Accounts", string.Join(' ', model.Parts));
        stage.Server.Section = Section.Administration;
        model.Part = AdministrationPart.Accounts;
        Check.Same(1, stage.Count<AccountsListCommand>());
        stage.Tell(new AccountsEvent([Account("zoe", "wired.account.chat.set_topic"), Account("guest")], [Account("amis") with { IsGroup = true }]));
        Check.Same("guest zoe amis", string.Join(' ', model.Accounts.Select(account => account.Name)));
        var zoe = model.Accounts[1];
        Check.That(model.CanEdit(zoe) && model.CanDelete(zoe) && !model.CanDelete(model.Accounts[0]) && !model.CanEdit(model.Accounts[2]));
        model.Search = "zo";
        Check.Same(1, model.Accounts.Count);
        Check.That(model.AccountShelf.Text is null);
        // Nothing fits: it says so, and gives the way back.
        model.Search = "zzz";
        Check.That(model.Accounts.Count == 0 && model.Shelf is { Text: "Filter_Hides(zzz,3)", HasWay: true }, model.Shelf.Text);
        model.Shelf.TakeWay();
        Check.That(model is { Search: "", Accounts.Count: 3, Shelf.HasText: false });
        model.Search = "zo";

        AccountDraft? draft = null;
        model.Edit(zoe, (found, _) => draft = found);
        stage.Tell(new AccountEvent(zoe.Account));
        stage.Answer();
        var choices = draft!.Privileges.SelectMany(group => group.Choices).ToDictionary(choice => choice.Name.Split('.')[^1]);
        Check.That(choices["set_topic"] is { IsOn: true, CanGive: true } && choices["ban_users"] is { IsOn: false, CanGive: false }, "one cannot give what one does not have");
        choices["set_topic"].IsOn = false;
        draft.FullName = "Zoé";
        draft.Save(_ => { });
        Check.That(stage.Sent<AccountSaveCommand>() is { Former: "zoe", Password: null, Account: { FullName: "Zoé", Privileges.Count: 0 } });
        model.Create(isGroup: false, (found, _) => draft = found);
        stage.Tell(new AccountEvent(Account("guest", "wired.account.chat.set_topic")));
        stage.Answer();
        Check.That(draft is { IsNew: true, Name: "" } && draft.Problem is not null && draft.Privileges.SelectMany(group => group.Choices).Count(choice => choice.IsOn) == 1, "as a visitor, to begin with");
        // The rights go while one looks: the section closes.
        stage.Tell(new PrivilegesEvent([]));
        Check.Same(Section.Chat, stage.Server.Section);
    }

    /// <summary>A group gives all its rights: a server refuses those that one does not have.</summary>
    public void AGroupAboveOnesOwnRightsIsSaid()
    {
        using var stage = new Stage();
        stage.Online();
        var model = stage.Server.Administration;
        stage.Tell(new ServerEvent("X", "", "1", "", 3, 5_000, 0, "c", true, 1, false, null, "3.6", "3.6"));
        stage.Tell(new PrivilegesEvent(All));
        stage.Server.Section = Section.Administration;
        model.Part = AdministrationPart.Accounts;
        var zoe = Account("zoe", "wired.account.chat.set_topic") with { Known = [.. All, "wired.account.user.ban_users", "wired.account.user.cannot_set_nick"] };
        stage.Tell(new AccountsEvent([zoe], [Account("amis", "wired.account.chat.set_topic") with { IsGroup = true }, Account("chefs", "wired.account.user.ban_users") with { IsGroup = true }]));
        AccountDraft? draft = null;
        string? refused = null;
        model.Edit(model.Accounts.First(account => account.Name == "zoe"), (found, _) => draft = found);
        stage.Tell(new AccountEvent(zoe));
        stage.Answer();
        // Keeping one's nickname is no power: who edits accounts gives it.
        var choices = draft!.Privileges.SelectMany(group => group.Choices).ToDictionary(choice => choice.Name.Split('.')[^1]);
        Check.That(choices["cannot_set_nick"].CanGive && !choices["ban_users"].CanGive);
        foreach (var (group, gives, expected) in new[] { ("chefs", "wired.account.user.ban_users", "Account_GroupAbove(chefs)"), ("amis", "wired.account.chat.set_topic", "Reason_permission_denied"), ("", "", "Reason_permission_denied") })
        {
            draft.MainGroup = group;
            if (group.Length > 0) { stage.Tell(new AccountEvent(Account(group, gives) with { IsGroup = true })); stage.Answer(); }
            draft.Save(problem => refused = problem);
            stage.Answer("permission_denied");
            Check.Same(expected, refused, group);
        }
    }

    public void TheLogIsFollowedWhileOneLooks()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Tell(new PrivilegesEvent(All));
        stage.Server.Section = Section.Administration;
        var model = stage.Server.Administration;
        model.Part = AdministrationPart.Log;
        stage.Tell(new LogEvent([new(1, 1, "un"), new(2, 3, "deux")], true));
        stage.Tell(new LogEvent([new(3, 1, "trois")], false));
        Check.Same("trois deux un", string.Join(' ', model.Log.Select(line => line.Text)));
        Check.Same("Log_Error", model.Log[1].LevelText);
        for (var index = 0; index < 6_000; index++) stage.Tell(new LogEvent([new(index, 1, "x")], false));
        Check.Same(5_000, model.Log.Count);
        model.Part = AdministrationPart.Accounts;
        Check.Same(1, stage.Count<LogCloseCommand>());
    }

    public void OnlyTheSettingsThatChangedAreSent()
    {
        using var stage = new Stage(answers: true);
        stage.Model.Start();
        stage.Thread.Run();
        var model = stage.Server.Administration;
        stage.Server.Section = Section.Administration;
        model.Part = AdministrationPart.Settings;
        stage.Thread.Run();
        var draft = model.Settings!;
        (draft.Name, draft.UploadSpeed, draft.Downloads) = ("Le Jardin", 500, double.NaN);
        string? told = "?";
        draft.Save(problem => told = problem);
        stage.Thread.Run();
        Check.That(told is null && stage.Sent<SettingsSaveCommand>() is { Name: "Le Jardin", Description: null, UploadSpeed: 500_000, DownloadSpeed: null, Downloads: 0, Trackers: null, IsTracker: null, Banner: null });
        Check.Same("Le Jardin", model.Settings!.Name);
        foreach (var part in new[] { AdministrationPart.Accounts, AdministrationPart.Bans, AdministrationPart.Acts, AdministrationPart.Log }) { model.Part = part; stage.Thread.Run(); Check.That(model.Shelf.HasContent, $"{part}"); }
    }
}
