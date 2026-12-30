using Wired.Bridge;
using Wired.ViewModels;
using Wired.ViewModels.Demo;

namespace Wired.Tests;

/// <summary>A long chat shows its last page; the rest comes when one goes up.</summary>
internal sealed class LongChatTests
{
    private static readonly long Noon = new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
    private static List<string> Said(ChatModel chat) => [.. chat.Transcript.Lines.Where(line => line.Said is not null).Select(line => line.Text)];

    /// <summary>The headings are in order, one for each day, and no message is lost nor told twice.</summary>
    private static void IsWhole(ChatModel chat, int last, int count)
    {
        var said = Said(chat);
        Check.Same(string.Join(' ', Enumerable.Range(last - count + 1, count)), string.Join(' ', said));
        var lines = chat.Transcript.Lines;
        Check.That(lines[0].Kind == LineKind.Day);
        for (var index = 1; index < lines.Count; index++)
        {
            Check.That(lines[index].Kind != LineKind.Day || lines[index - 1].Kind != LineKind.Day, "two headings together");
            Check.That(lines[index].JoinsAbove == lines[index].Continues(lines[index - 1]), $"line {index}");
        }
    }

    public void SixtyThenTheRest()
    {
        foreach (var count in new[] { 30, 80, 250, 1_000 })
        {
            using var stage = new Stage();
            var chat = stage.Online();
            for (var index = 0; index < count; index++) stage.Tell(Stage.Said($"{index}"));
            // To another chat, and back: one page, at its end.
            chat.Transcript.Rest();
            var shown = Said(chat).Count;
            Check.That(shown <= Transcript.Page * 3 / 2 && Said(chat)[^1] == $"{count - 1}", $"{count}: {shown}");
            var first = chat.Transcript.Lines[1];
            while (chat.Transcript.CanLoadOlder)
            {
                var before = chat.Transcript.Lines.Count;
                chat.Transcript.LoadOlder();
                Check.That(chat.Transcript.Lines.Count - before is > 0 and <= Transcript.Page + 1, "a page at a time");
                Check.That(chat.Transcript.Lines.Contains(first), "what was under the eyes is the same line");
            }
            IsWhole(chat, count - 1, count);
        }
    }

    public void NothingIsTakenFromWhoReadsBack()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        for (var index = 0; index < 250; index++) stage.Tell(Stage.Said($"{index}"));
        chat.Transcript.IsReadingBack = true;
        var first = chat.Transcript.Lines[1];
        for (var index = 250; index < 600; index++) stage.Tell(Stage.Said($"{index}"));
        Check.Same(first, chat.Transcript.Lines[1]);
        chat.Transcript.IsReadingBack = false;
        stage.Tell(Stage.Said("600"));
        Check.That(chat.Transcript.Lines.Count <= Transcript.Page * 4 + 3, $"{chat.Transcript.Lines.Count}");
        while (chat.Transcript.CanLoadOlder) chat.Transcript.LoadOlder();
        IsWhole(chat, 600, 601);
    }

    public void TheDaysOnTheDiskFollow()
    {
        var store = new DemoStore();
        store.SavePreferences(new() { KeepsChats = true });
        var server = store.Servers[0].Id;
        // Three days of a hundred messages, then a short one.
        for (var day = 0; day < 4; day++) store.SaveChatDay(server, "chat-1", new(2026, 12, 18 + day), [.. Enumerable.Range(day * 100, day == 3 ? 5 : 100).Select(number => new KeptLine("Bob", $"{number}", false, false, Noon - (5 - day) * 86_400_000L + number))]);
        using var stage = new Stage(store: store);
        var chat = stage.Online();
        Check.That(Said(chat) is { Count: >= 58 and <= 60 } shown && shown[^1] == "304", string.Join(' ', Said(chat)));
        while (chat.Transcript.CanLoadOlder) chat.Transcript.LoadOlder();
        IsWhole(chat, 304, 305);
        Check.Same(4, chat.Transcript.Lines.Count(line => line.Kind == LineKind.Day));
        stage.Tell(Stage.Said("305"));
        chat.Transcript.Rest();
        while (chat.Transcript.CanLoadOlder) chat.Transcript.LoadOlder();
        IsWhole(chat, 305, 306);
        chat.Draft = "/clear";
        chat.Send.Execute(null);
        Check.That(chat.Transcript is { IsEmpty: true, CanLoadOlder: false, FillsItself: false });
    }

    /// <summary>The wheel was turning when one went to another server: what the list does there is not its doing.</summary>
    public void AnotherChatOpensAtItsEnd()
    {
        var follower = new EndFollower();
        follower.Moved(9_000, 9_000, isTouched: true);
        follower.GoToEnd();
        Check.That(follower.Moved(300, 2_000, isTouched: true) && follower.IsFollowing);
        follower.Moved(2_000, 2_000, isTouched: false);
        follower.Moved(1_000, 2_000, isTouched: true);
        follower.Added(isOwn: false);
        follower.Added(isOwn: false, isSaid: false);
        follower.Added(isOwn: false);
        Check.Same(2, follower.Unseen);
        // A page more above: the list is where it was, further from its top.
        Check.That(!follower.Moved(2_500, 3_500, isTouched: false) && !follower.IsFollowing);
        follower.GoToEnd();
        Check.Same(0, follower.Unseen);
    }
}

internal sealed class FavouriteTests
{
    private static ServerDraft Draft(Stage stage) => stage.Model.DraftOf(stage.Server);

    /// <summary>A change to a server does not cut the connection, unless it is needed for it.</summary>
    public void AChangeDoesNotCutTheConnection()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        stage.Tell(Stage.Said("bonjour"));
        var (session, sent) = (stage.Server.Session, stage.Bridge.Sent.Count);
        foreach (var change in new Action<ServerDraft>[] { draft => draft.Name = "Autre", draft => draft.ConnectsAtStart = !draft.ConnectsAtStart, draft => { } })
        {
            var draft = Draft(stage);
            change(draft);
            Check.That(stage.Model.Save(draft));
            Check.That(stage.Server.Session == session && stage.Server.IsOnline && !stage.Server.IsChangePending && stage.Server.SelectedChat == chat && chat.Transcript.Lines.Count == 2);
        }
        stage.Model.Move(stage.Server, 1);
        stage.Model.Move(stage.Model.Servers[1], -1);
        Check.That(stage.Bridge.Sent.Count == sent, "nothing is even asked");
        var named = Draft(stage);
        (named.Nick, named.Status, named.Reconnects) = ("Rosa", "au jardin", !named.Reconnects);
        stage.Model.Save(named);
        Check.That(stage.Sent<IdentitySetCommand>() is { Nick: "Rosa", Status: "au jardin" } && stage.Sent<ConnectionReconnectsCommand>().On == named.Reconnects && stage.Server.Session == session);
    }

    public void AnotherAddressWaitsForTheNextConnection()
    {
        using var stage = new Stage();
        stage.Online();
        var session = stage.Server.Session;
        var login = stage.Server.UsedLogin;
        var draft = Draft(stage);
        (draft.Address, draft.Login) = ("ailleurs.example", "zoe");
        stage.Model.Save(draft);
        Check.That(stage.Server is { IsChangePending: true, HasNews: true, IsOnline: true } && stage.Server.Session == session && stage.Server.UsedLogin == login);
        // Put back as it was: there is nothing to do any more.
        stage.Model.Save(new ServerDraft(stage.Server.Saved) { Address = DemoBridge.Servers[0].Host, Login = DemoBridge.Servers[0].Login });
        Check.That(!stage.Server.IsChangePending);
        stage.Model.Save(draft);
        stage.Server.Reconnect.Execute(null);
        Check.That(stage.Server.Session != session && !stage.Server.IsChangePending && stage.Server.UsedLogin == "zoe" && stage.Server.Chats.Count == 0);
    }

    public void AnotherPasswordToo()
    {
        using var stage = new Stage();
        stage.Online();
        var session = stage.Server.Session;
        stage.Model.Save(new ServerDraft(stage.Server.Saved) { Password = "neuf" });
        Check.That(stage.Server.IsChangePending && stage.Server.Session == session);
        // Typed again, the same: nothing new, but the first still waits.
        stage.Model.Save(new ServerDraft(stage.Server.Saved) { Password = "neuf" });
        Check.That(stage.Server.IsChangePending);
        // The former one again: there is nothing to do any more.
        stage.Model.Save(new ServerDraft(stage.Server.Saved) { Password = "" });
        Check.That(!stage.Server.IsChangePending);
        stage.Model.Save(new ServerDraft(stage.Server.Saved) { Password = "neuf" });
        // The connection is lost by itself: the next one takes it.
        stage.Tell(new ConnectionEvent("waiting", "x", 1, 30, "lost"));
        Check.That(stage.Server.Session != session && !stage.Server.IsChangePending);
    }

    public void PeopleStayInTheirOrder()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        Check.Same("1 2", string.Join(' ', chat.People.Select(person => person.Id)));
        stage.Tell(new ChatPersonEvent(1, "joined", new(7, "Anna", "", false, 3), false));
        stage.Tell(new ChatPersonEvent(1, "changed", new(2, "Zoé", "là", true, 1), false));
        Check.Same("Me Zoé Anna", string.Join(' ', chat.People.Select(person => person.Nick)));
        Check.That(chat.People[1].Color == 1 && AccountColor.Of(0) is null && AccountColor.Of(9) is null);
        foreach (var color in Enumerable.Range(1, 5).Select(color => AccountColor.Of((uint)color)!.Value))
            Check.That(color.Light.Contrast(new(0.918, 0.918, 0.918)) >= 4.5 && color.Dark.Contrast(new(0.196, 0.196, 0.196)) >= 4.5);
        Check.Same(5, Enumerable.Range(1, 5).Select(color => AccountColor.Of((uint)color)!.Value).Distinct().Count());
        Check.Same("Dashboard Settings Activity Acts Log Accounts Bans Links", string.Join(' ', Enum.GetNames<AdministrationPart>()));
    }
}

internal sealed class AccountEditorTests
{
    private static readonly string[] Known = ["wired.account.chat.set_topic", "wired.account.chat.kick_users", "wired.account.file.delete_files", "wired.account.user.get_info", "wired.account.settings.set_settings", "wired.account.attachment.upload", "wired.account.future.new_thing"];
    private static Account Made(string name, bool isGroup, string mainGroup, IReadOnlyList<string> groups, params string[] rights) => new(name, isGroup, "", "", mainGroup, groups, 1, 0, 0, 0, "", 0, 0, 0, 0, rights, Known);

    private static AccountDraft Open(Stage stage)
    {
        stage.Online();
        stage.Tell(new PrivilegesEvent([.. Known, "wired.account.account.list_accounts", "wired.account.account.read_accounts", "wired.account.account.edit_users"]));
        stage.Server.Section = Section.Administration;
        var model = stage.Server.Administration;
        model.Part = AdministrationPart.Accounts;
        stage.Tell(new AccountsEvent([Made("zoe", false, "amis", [])], [Made("amis", true, "", []), Made("chefs", true, "", [])]));
        stage.Answer();
        AccountDraft? draft = null;
        model.Edit(model.Accounts.First(account => account.Name == "zoe"), (found, _) => draft = found);
        stage.Tell(new AccountEvent(Made("zoe", false, "amis", [], "wired.account.chat.set_topic")));
        stage.Answer();
        return draft!;
    }

    public void WhatTheGroupsGive()
    {
        using var stage = new Stage();
        var draft = Open(stage);
        Check.That(stage.Sent<AccountReadCommand>() is { Name: "amis", IsGroup: true }, "its group is read");
        stage.Tell(new AccountEvent(Made("amis", true, "", [], "wired.account.user.get_info")));
        stage.Answer();
        PrivilegeChoice Right(string name) => draft.Choices.Single(choice => choice.Name.EndsWith(name, StringComparison.Ordinal));
        Check.That(Right("get_info") is { IsOn: false, IsInherited: true, InheritedText: "Account_Inherited(amis)" } && !Right("set_topic").IsInherited);
        Check.Same("PrivilegeGroup_basic 1/1", string.Join(' ', draft.Privileges.Take(1).Select(group => $"{group.Title} {group.Count}")));
        Check.Same("basic chat files users administration other", string.Join(' ', draft.Privileges.Select(group => group.Key)), "in the order of the Mac");
        // Another group: it is read, and counts at once.
        draft.SetIn("chefs", true);
        stage.Tell(new AccountEvent(Made("chefs", true, "", [], "wired.account.user.get_info", "wired.account.settings.set_settings")));
        stage.Answer();
        Check.That(Right("set_settings").IsInherited && Right("get_info").InheritedText == "Account_Inherited(amis, chefs)");
        draft.MainGroup = "";
        Check.Same("Account_Inherited(chefs)", Right("get_info").InheritedText);
        draft.SetIn("chefs", false);
        Check.That(!Right("get_info").IsInherited && draft.Changes.Count == 1);
        Check.That(draft.Find("get_info settings").Count == 0 && draft.Find("privilegegroup_users").Count == 1);
    }

    public void WhatWillBeSavedIsSaid()
    {
        using var stage = new Stage();
        var draft = Open(stage);
        Check.That(draft is { HasChanges: false, CanSave: false, ChangesText: "Change_None" }, "opened, and nothing is changed");
        draft.FullName = "Zoé";
        draft.Choices.Single(choice => choice.Name.EndsWith("set_topic", StringComparison.Ordinal)).IsOn = false;
        draft.Choices.Single(choice => choice.Name.EndsWith("delete_files", StringComparison.Ordinal)).IsOn = true;
        draft.Color = 3;
        draft.Password = "neuf";
        Check.That(draft is { CanSave: true, ChangesText: "Change_Many(5)" });
        Check.That(draft.Changes[0] is { IsRisky: true } first && first.Text.StartsWith("Change_Given", StringComparison.Ordinal) && !draft.Changes[1].IsRisky, "the one to look at twice is the first");
        Check.That(!draft.Changes.Any(change => change.Text.Contains("neuf", StringComparison.Ordinal)), "the password is not written");
        while (draft.HasChanges) draft.Changes[0].Undo.Execute(null);
        Check.That(draft is { FullName: "", Password: "", Color: 1, CanSave: false } && draft.Choices.All(choice => choice.IsOn == choice.WasOn));
        draft.SetIn("chefs", true);
        draft.Save(_ => { });
        Check.That(stage.Sent<AccountSaveCommand>() is { Former: "zoe", Password: null } sent && sent.Account.Groups.SequenceEqual(["chefs"]) && sent.Account.MainGroup == "amis" && sent.Account.Privileges.SequenceEqual(["wired.account.chat.set_topic"]));
    }
}

internal sealed class TransfersCenterTests
{
    private static TransferEvent Told(ulong number, string state, double speed = 0, bool isUpload = false, string? path = null) => new(number, isUpload, $"f{number}", state, 0, 25, 100, speed, "x", path ?? $"/f{number}");

    public void AllTheServersTogether()
    {
        using var stage = new Stage();
        stage.Online();
        var center = stage.Model.Transfers;
        Check.That(center is { HasNone: true, Summary: "Transfers_None" } && !center.PauseAll.CanExecute(null));
        stage.Server.Section = Section.Files;
        stage.Tell(new FilesEvent("/", [new("/a", "a", "file", 10, 0, true, true), new("/b", "b", "file", 10, 0, true, true), new("/c", "c", "file", 10, 0, true, true)], true, true, false));
        stage.Server.Files.Download(stage.Server.Files.Entries, "C:\\D");
        stage.Tell(Told(1, "running", 2_000));
        stage.Tell(Told(2, "running", 1_000));
        stage.Tell(Told(3, "waiting"));
        Check.That(center.All.Count == 3 && center.Running == 3 && center.Percent == 25 && center.Summary.StartsWith("Transfers_Summary(3,3", StringComparison.Ordinal), center.Summary);
        center.PauseAll.Execute(null);
        Check.Same(3, stage.Count<TransferCancelCommand>());
        foreach (var number in new ulong[] { 1, 2, 3 }) stage.Tell(Told(number, "cancelled"));
        Check.That(center.All.All(transfer => transfer is { IsPaused: true, CanResume: true, CanGiveUp: true }) && !center.ClearFinished.CanExecute(null) && center.Summary == "Transfers_Quiet", "paused is not over");
        center.ResumeAll.Execute(null);
        Check.That(stage.Count<TransferDownloadCommand>() == 6 && center.HasNone);
        // With an empty path, as the servers now give to those who may not see it.
        stage.Tell(Told(4, "running", 5, path: ""));
        stage.Tell(Told(4, "finished", path: ""));
        Check.That(center.All.Single().IsFinished && center.ClearFinished.CanExecute(null));
        stage.Model.Remove(stage.Server);
        Check.That(center.HasNone, "a server that goes takes its transfers along");
    }
}
