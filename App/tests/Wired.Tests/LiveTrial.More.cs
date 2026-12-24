using System.Diagnostics;
using System.Security.Cryptography;
using Wired.Bridge;
using Wired.ViewModels;

namespace Wired.Tests;

/// <summary>"live2 host port folder specification server-port": what the first trial left out.</summary>
internal sealed partial class LiveTrial
{
    /// <summary>One part that fails does not hide the others.</summary>
    private void Part(string name, Action action)
    {
        try { action(); } catch (Exception error) { Say(false, $"{name}: {error.GetType().Name}, {error.InnerException?.Message ?? error.Message}"); }
    }

    private static PersonModel See(ServerModel server, string nick) => server.Chats[0].People.Single(person => person.Nick == nick);
    private static bool IsReady(ServerModel server) => server.IsOnline && server.Chats is [{ IsJoined: true, People.Count: > 0 }, ..];

    public int RunMore(uint serverPort)
    {
        Directory.CreateDirectory(folder);
        using var alice = new Person(this, "alice", "a é", "Alice", "alice");
        using var bob = new Person(this, "bob", "b", "Bob", "bob");
        using var boss = new Person(this, "boss", "c", "Boss", "boss");
        foreach (var who in new[] { alice, bob, boss }) { who.Start(); Say(who.Wait(IsReady), "connected"); }
        foreach (var who in new[] { alice, bob, boss }) who.Wait(server => server.Chats[0].People.Count == 3);

        Part("private chat", () =>
        {
            bob.Do(server => server.CreatePrivate(See(server, "Alice")));
            Say(alice.Wait(server => server.HasInvitation), "an invitation to a private chat arrives");
            alice.Do(server => server.Invitation!.Accept.Execute(null));
            Say(alice.Wait(server => server.SelectedChat is { IsPrivate: true, People.Count: 2 }), "accepted, the private chat is on screen, with both");
            alice.Do(server => { server.SelectedChat!.Draft = "entre nous"; server.SelectedChat.Send.Execute(null); });
            Say(bob.Wait(server => server.Chats.Any(chat => chat.IsPrivate && chat.Transcript.Lines.Any(line => line.Text == "entre nous"))), "what is said there arrives");
            Say(!boss.Thread.Ask(() => boss.Server.Chats.Any(chat => chat.IsPrivate)), "nobody else sees it");
            alice.Do(server => server.SelectedChat!.Leave.Execute(null));
            Say(alice.Wait(server => server.Chats.All(chat => !chat.IsPrivate)) && bob.Wait(server => server.Chats.First(chat => chat.IsPrivate).People.Count == 1), "one leaves, the other stays");
        });

        Part("moderation", () =>
        {
            string? problem = "?";
            boss.Do(server => new ModerationAct(server, See(server, "Bob"), server.Chats[0], ModerationKind.Kick).Do("trop de bruit", BanLength.Hour, told => problem = told));
            Say(alice.Wait(server => server.Chats[0].Transcript.Lines.Any(line => line.Text.Contains("trop de bruit", StringComparison.Ordinal))) && problem is null, "someone is removed from the chat, with the reason");
            Say(bob.Wait(server => server is { IsOnline: true } && !server.Chats[0].IsJoined), "they stay connected, out of the chat");
            bob.Do(server => server.Chats[0].Join.Execute(null));
            Say(boss.Wait(server => server.Chats[0].People.Any(person => person.Nick == "Bob")), "they may come back");
            boss.Do(server => new ModerationAct(server, See(server, "Bob"), null, ModerationKind.Disconnect).Do("", BanLength.Hour, told => problem = told));
            Say(bob.Wait(server => server.State == ServerState.Problem), $"someone is disconnected, and does not come back by themselves: {bob.Thread.Ask(() => bob.Server.StateText)}");
            bob.Do(server => server.Connect.Execute(null));
            Say(bob.Wait(IsReady), "they connect again by hand");
        });

        Part("administration", () =>
        {
            boss.Do(server => { server.Section = Section.Administration; server.Administration.Part = AdministrationPart.Accounts; });
            Say(boss.Wait(server => server.Administration.Accounts.Any(account => account.Name == "alice")), $"the accounts are listed: {boss.Thread.Ask(() => boss.Server.Administration.Accounts.Count)}");
            AccountDraft? draft = null;
            string? problem = "?";
            boss.Do(server => server.Administration.Create(isGroup: false, (made, _) => draft = made));
            Say(boss.Wait(_ => draft is not null), "a new account starts with the rights of a visitor");
            boss.Do(_ => { (draft!.Name, draft.FullName, draft.Password) = ("zoe", "Zoé é", "z é 日"); draft.Save(told => problem = told); });
            Say(boss.Wait(server => problem is null && server.Administration.Accounts.Any(account => account.Name == "zoe")), "it is created");
            using (var zoe = new Person(this, "zoe", "z é 日", "Zoé", "zoe"))
            {
                zoe.Start();
                Say(zoe.Wait(IsReady), "one connects with it, and its password with accents");
                problem = "?";
                boss.Do(server => server.Administration.Edit(server.Administration.Accounts.First(account => account.Name == "zoe"), (made, _) => draft = made));
                boss.Wait(_ => draft is { IsNew: false });
                boss.Do(_ => { draft!.Privileges.SelectMany(group => group.Choices).First(choice => choice.Name == "wired.account.chat.set_topic").IsOn = true; draft.Save(told => problem = told); });
                Say(zoe.Wait(server => server.Chats[0].CanSetTopic) && problem is null, "a right that is given counts at once");
                boss.Do(server => server.Administration.Delete(server.Administration.Accounts.First(account => account.Name == "zoe"), told => problem = told));
                Say(zoe.Wait(server => !server.IsOnline), "the account is deleted, and whoever uses it is out");
            }
            boss.Do(server => { server.Administration.Part = AdministrationPart.Bans; server.Administration.AddBan("203.0.113.9", BanLength.Day, told => problem = told); });
            Say(boss.Wait(server => server.Administration.Bans.Any(ban => ban.Address == "203.0.113.9")), "an address is banned");
            boss.Do(server => server.Administration.RemoveBan(server.Administration.Bans[0], told => problem = told));
            Say(boss.Wait(server => server.Administration.Bans.Count == 0) && problem is null, "and is let in again");
            boss.Do(server => server.Administration.Part = AdministrationPart.Log);
            Say(boss.Wait(server => server.Administration.Log.Count > 0), "the log is read");
            var lines = boss.Thread.Ask(() => boss.Server.Administration.Log.Count);
            alice.Do(server => server.Section = Section.Files);
            boss.Do(server => server.Administration.Part = AdministrationPart.Acts);
            Say(boss.Wait(server => server.Administration.Acts.Any(act => act.Text.Contains("zoe", StringComparison.Ordinal))), $"the history tells of it ({lines} lines in the log)");
            // A tracker is asked as a visitor: nobody else has an account there.
            boss.Do(server => server.Administration.Part = AdministrationPart.Accounts);
            boss.Wait(server => server.Administration.Accounts.Any(account => account.Name == "guest"));
            (draft, problem) = (null, "?");
            boss.Do(server => server.Administration.Edit(server.Administration.Accounts.First(account => account is { Name: "guest", IsGroup: false }), (made, _) => draft = made));
            boss.Wait(_ => draft is not null);
            boss.Do(_ => { draft!.Privileges.SelectMany(group => group.Choices).First(choice => choice.Name == "wired.account.tracker.list_servers").IsOn = true; draft.Save(told => problem = told); });
            Say(boss.Wait(_ => problem is null), "visitors may ask for the list of the tracker");
            boss.Do(server => server.Administration.Part = AdministrationPart.Settings);
            boss.Wait(server => server.Administration.HasSettings);
            problem = "?";
            boss.Do(server => { var settings = server.Administration.Settings!; (settings.Name, settings.IsTracker, settings.Categories, settings.Registers) = ("Le Jardin é", true, "Jardins", true); settings.Trackers.AddOne(); var one = settings.Trackers[^1]; (one.Host, one.Port, one.Login, one.Password, one.Category) = ("127.0.0.1", $"{serverPort}", "alice", "a é", "Jardins"); settings.Save(told => problem = told); });
            Say(alice.Wait(server => server.ServerName == "Le Jardin é") && problem is null, "the server is renamed, and everyone sees it");
        });

        Part("favourite", () =>
        {
            var session = alice.Thread.Ask(() => alice.Server.Session);
            void Change(Action<ServerDraft> change) => alice.Do(server => { var changed = server.App.DraftOf(server); change(changed); server.App.Save(changed); });
            Change(changed => (changed.Name, changed.Reconnects) = ("Autre nom", true));
            Change(changed => changed.Status = "au jardin é");
            Say(boss.Wait(server => See(server, "Alice").Status == "au jardin é") && alice.Thread.Ask(() => alice.Server is { IsOnline: true, Name: "Autre nom", IsChangePending: false } && alice.Server.Session == session), "the settings of a server change, and the connection stays");
            Change(changed => changed.Password = "autre");
            Say(alice.Thread.Ask(() => alice.Server is { IsOnline: true, IsChangePending: true } && alice.Server.Session == session), "another password waits for the next connection");
            Change(changed => changed.Password = "a é");
            Check(boss.Thread.Ask(() => boss.Server.Chats[0].People.Select(person => person.Id).ToList()));
            void Check(List<uint> numbers) => Say(numbers.SequenceEqual(numbers.Order()), $"people are in the order they came: {string.Join(" ", numbers)}");
        });

        Part("groups", () =>
        {
            string? problem = "?";
            AccountDraft? draft = null;
            boss.Do(server => { server.Section = Section.Administration; server.Administration.Part = AdministrationPart.Accounts; });
            boss.Do(server => server.Administration.Create(isGroup: true, (made, _) => draft = made));
            boss.Wait(_ => draft is not null);
            boss.Do(_ => { draft!.Name = "amis"; draft.Choices.First(choice => choice.Name == "wired.account.chat.set_topic").IsOn = true; draft.Save(told => problem = told); });
            boss.Wait(server => problem is null && server.Administration.Accounts.Any(account => account.Name == "amis"));
            (draft, problem) = (null, "?");
            boss.Do(server => server.Administration.Edit(server.Administration.Accounts.First(account => account.Name == "bob"), (made, _) => draft = made));
            boss.Wait(_ => draft is not null);
            boss.Do(_ => { draft!.SetIn("amis", true); draft.Color = 2; });
            Say(boss.Wait(_ => draft!.Choices.Any(choice => choice is { Name: "wired.account.chat.set_topic", IsInherited: true, IsOn: false })), $"what a group gives is seen before saving: {boss.Thread.Ask(() => draft!.ChangesText)}");
            boss.Do(_ => draft!.Save(told => problem = told));
            boss.Wait(_ => problem is null);
            // The servers tell a colour with the next status of the person.
            bob.Do(server => server.Rename(null, "là", _ => { }));
            Say(problem is null && boss.Wait(server => See(server, "Bob").Color == 2), "the colour is seen by the others");
            // Known of the servers up to beta 26: what comes from a group is allowed, but not told to the program.
            Console.WriteLine($"measure a right that comes from a group is told to the program: {bob.Wait(server => server.Chats[0].CanSetTopic, 2)}");
        });

        Part("tracker", () =>
        {
            var browser = alice.Thread.Ask(() => new TrackerBrowser(alice.Model));
            var watch = Stopwatch.StartNew();
            var found = "";
            while (watch.Elapsed.TotalSeconds < 25 && found.Length == 0)
            {
                alice.Do(_ => { if (browser.IsEmpty) browser.Keep(new() { Address = $"{Host}:{Port}" }); else browser.LookAgain(); });
                alice.Wait(_ => browser.Rows.All(row => !row.IsLoading));
                found = alice.Thread.Ask(() => string.Join(", ", browser.Rows.Where(row => row.IsServer).Select(row => $"{row.Title} ({row.Server!.Category}) at {row.Server.Url}")));
                if (found.Length == 0) Thread.Sleep(1_000);
            }
            Say(found.Contains("Le Jardin é", StringComparison.Ordinal), $"a tracker is asked, and gives the server that registered: {(found.Length > 0 ? found : alice.Thread.Ask(() => browser.Rows[^1].Title))}");
            alice.Do(_ => browser.Dispose());
        });

        Part("boards made", () =>
        {
            string? problem = "?";
            boss.Do(server => server.Section = Section.Boards);
            boss.Wait(server => server.Boards.Boards.Count > 0);
            boss.Do(server => server.Boards.Create("", "Semis é", server.Boards.NewRights, told => problem = told));
            Say(boss.Wait(server => server.Boards.Boards.Any(board => board.Path == "Semis é")) && problem is null, "a board is made");
            boss.Do(server => server.Boards.Move(server.Boards.Boards.First(board => board.Path == "Semis é"), "Essai", told => problem = told));
            Say(boss.Wait(server => server.Boards.Boards.Any(board => board.Path == "Essai/Semis é")), "it is moved into another");
            Rights? rights = null;
            boss.Do(server => server.Boards.ReadRights(server.Boards.Boards.First(board => board.Path == "Essai/Semis é"), (told, _) => rights = told));
            Say(boss.Wait(_ => rights is { EveryoneRead: true, Owner: "boss" }), "its rights are read");
            boss.Do(server => server.Boards.Delete(server.Boards.Boards.First(board => board.Path == "Essai/Semis é"), told => problem = told));
            Say(boss.Wait(server => server.Boards.Boards.All(board => board.Path != "Essai/Semis é")), "it is deleted");
        });

        Part("boards as on a public server", () => PublicBoards(boss, alice, bob));

        Part("not read", () => Unread(boss, alice, bob));

        Part("whole folders", () => Folders(alice));

        Part("search and edit", () => Daily(boss, alice));
        Part("boards inside boards", () => Nested(boss, bob));
        Part("the files, seen by two", () => Browse(boss, alice));

        Part("smart board", () =>
        {
            alice.Do(server => server.Section = Section.Boards);
            alice.Wait(server => server.Boards.Listed.Count > 0);
            boss.Do(server => { server.Section = Section.Boards; server.Boards.Keep(new("s", "Citronniers", Words: "citronnier", Nick: "bos")); });
            Say(boss.Wait(server => server.Boards.SelectedBoard is { IsSmart: true } && server.Boards.Threads is [{ Subject: "Boutures é" }]), "a smart board gathers the threads where the words are");
        });

        Part("smart boards where everything is read", () => SmartBoardsAllRead(boss));

        Part("what is found again", () => FoundAgain(boss, bob));

        Part("activity", () =>
        {
            var much = Path.Combine(folder, "gros.bin");
            using (var file = File.Create(much)) file.SetLength(1_500_000_000);
            boss.Do(server => { server.Section = Section.Administration; server.Administration.Part = AdministrationPart.Activity; });
            Say(boss.Wait(server => server.Administration.Activity.Shown.Count >= 3), "everyone who is connected is listed");
            alice.Do(server => { server.Transfers.ClearFinished.Execute(null); server.Section = Section.Files; server.Files.Upload([much]); });
            var watch = Stopwatch.StartNew();
            ActivityModel? seen = null;
            boss.Wait(server => (seen = server.Administration.Activity.Shown.FirstOrDefault(one => one is { HasTransfer: true, IsUpload: true, Percent: > 0 })) is not null);
            Say(seen is { Nick: "Alice", Path: "/gros.bin" }, $"a file being sent is seen after {watch.Elapsed.TotalSeconds:0.0} s: {boss.Thread.Ask(() => seen?.Detail)}");
            var before = boss.Thread.Ask(() => seen?.Percent ?? 0);
            Say(boss.Wait(server => seen!.Percent > before || !server.Administration.Activity.Shown.Contains(seen)), $"it moves by itself: {before:0} %, then {boss.Thread.Ask(() => seen!.Percent):0} %");
            string? problem = "?";
            var isStill = boss.Thread.Ask(() => boss.Server.Administration.Activity.Shown.Contains(seen!));
            boss.Do(server => new ModerationAct(server, seen!.Person, null, ModerationKind.Disconnect).Do("trop gros", BanLength.Hour, told => problem = told));
            Say(!isStill || alice.Wait(server => server.Transfers.All.Any(transfer => transfer is { IsOver: true, IsFinished: false })) && problem is null && alice.Thread.Ask(() => alice.Server.IsOnline), $"that one connection is cut, and the person stays: {alice.Thread.Ask(() => alice.Server.Transfers.All[0].Detail)}");
            File.Delete(much);
        });

        Part("someone away", () =>
        {
            alice.Do(server => server.Section = Section.Messages);
            bob.Stop();
            alice.Wait(server => server.Chats[0].People.All(person => person.Nick != "Bob"));
            Say(alice.Wait(server => server.Messages.Recipients("Bob").Any(person => person.Login == "bob")), "someone who left can still be written to");
            Say(alice.Wait(server => server.Chats[0].Absent.Any(person => person.Login == "bob")), $"and stands among the absent: {alice.Thread.Ask(() => string.Join(", ", alice.Server.Chats[0].Absent.Select(person => person.Nick)))}");
            alice.Do(server => server.Messages.Start(server.Messages.Recipients("Bob").First(person => person.Login == "bob"), _ => { }));
            alice.Wait(server => server.Messages.Selected?.Presence == Presence.Absent);
            alice.Do(server => { server.Messages.Selected!.Draft = "à demain 🌙"; server.Messages.Selected.Send.Execute(null); });
            Say(alice.Wait(server => server.Messages.Selected!.Transcript.Lines.Any(line => line.Note == "Conversation_Left")), "a message waits for them, encrypted");
            bob.Start();
            Say(bob.Wait(server => server.Messages.All.Any(talk => talk.Transcript.Lines.Any(line => line.Text == "à demain 🌙"))), "they find it when they come back, and can read it");
            // Confirmed: it does not come a second time.
            Thread.Sleep(1_000);
            bob.Stop();
            bob.Start();
            bob.Wait(IsReady);
            Thread.Sleep(1_500);
            Say(bob.Thread.Ask(() => bob.Server.Messages.All.Sum(talk => talk.Transcript.Lines.Count(line => line.Text == "à demain 🌙"))) == 1, "once");
        });

        Part("sleep", () =>
        {
            // As far as a computer that is awake can tell: the server answers nothing any more, then the system says "awake again".
            Console.WriteLine("@@freeze");
            Thread.Sleep(1_000);
            var watch = Stopwatch.StartNew();
            alice.Do(server => server.App.NetworkChanged());
            Say(alice.Wait(server => server.State == ServerState.Waiting, 30), $"after a sleep, a connection that is dead is seen in {watch.Elapsed.TotalSeconds:0.0} s");
            Console.WriteLine("@@thaw");
            Thread.Sleep(500);
            watch.Restart();
            alice.Do(server => server.App.NetworkChanged());
            Say(alice.Wait(IsReady, 30), $"and is replaced {watch.Elapsed.TotalSeconds:0.0} s after the network is back");
        });

        Part("busy disk", () => BusyDisk(alice));

        foreach (var who in new[] { alice, bob, boss })
        {
            lock (who.Failed) Say(who.Failed.Count == 0, $"every event is of the contract{(who.Failed.Count > 0 ? ": " + string.Join("; ", who.Failed.Take(3)) : "")}");
            Say(who.Thread.Error is null, $"no error on the interface{(who.Thread.Error is { } error ? $": {error}" : "")}");
        }
        Console.WriteLine($"{faults} faults, {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}");
        return faults == 0 ? 0 : 1;
    }

    private void PublicBoards(Person boss, Person alice, Person bob)
    {
        string? problem = "?";
        void Done(string what) { if (!boss.Wait(_ => problem != "?") || problem is not null) Say(false, $"{what}: {problem}"); problem = "?"; }
        // The page is open at the others while the boards come.
        foreach (var who in new[] { alice, bob }) who.Do(server => server.Section = Section.Boards);
        boss.Do(server => server.Section = Section.Boards);
        boss.Wait(server => server.Boards.BoardShelf.IsLoaded);
        foreach (var (parent, name) in new[] { ("", "Rien ici"), ("", "Wired"), ("Wired", "Announcements"), ("Wired", "Help") }) { boss.Do(server => server.Boards.Create(parent, name, server.Boards.NewRights, told => problem = told)); Done(name); }
        Say(alice.Wait(server => server.Boards.Boards.Any(board => board is { Path: "Wired/Help", Level: 1, Name: "Help" }) && server.Boards.Boards.Any(board => board.Path == "Rien ici")), $"boards that come while the page is open: {alice.Thread.Ask(() => string.Join(", ", alice.Server.Boards.Boards.Select(board => board.Path)))}");
        alice.Do(server => server.Boards.SelectedBoard = server.Boards.Boards.First(board => board.Path == "Rien ici"));
        Say(alice.Wait(server => server.Boards.ThreadShelf is { IsLoaded: true, HasContent: false }), "one that is empty");

        // Someone without a picture, one with a file that is none, names of all kinds.
        boss.Do(server => server.App.Preferences = server.App.Preferences with { Picture = [1, 2, 3, 4, 5] });
        boss.Do(server => server.Rename("MåçMåñ 2@@@", null, _ => { }));
        bob.Do(server => server.Rename("x4ç∑", null, _ => { }));
        void Begin(Person who, string subject, string text) { who.Wait(server => server.Boards.Boards.Any(board => board.Path == "Wired/Help")); who.Do(server => { server.Boards.SelectedBoard = server.Boards.Boards.First(board => board.Path == "Wired/Help"); server.Boards.Start(subject, text, server.Boards.NewFiles(), told => problem = told); }); Done(subject); }
        Begin(boss, "**Bienvenue** ∑", "**Gras**, _italique_\n\n- un\n- deux\n\n[un lien](https://example.org) et https://example.org/a_b\n> citation");
        Begin(bob, "Long", new string('é', 60_000));
        Begin(bob, "Vide", ".");
        Begin(bob, "À supprimer", "x");
        alice.Do(server => server.Boards.SelectedBoard = server.Boards.Boards.First(board => board.Path == "Wired/Help"));
        Say(alice.Wait(server => server.Boards.Threads.Count == 4), "threads of someone without a picture, and of someone with a wrong one");
        foreach (var subject in new[] { "**Bienvenue** ∑", "Long", "Vide" })
        {
            alice.Do(server => server.Boards.SelectedThread = server.Boards.Threads.First(thread => thread.Subject == subject));
            Say(alice.Wait(server => server.Boards.Posts is [{ Blocks.Count: > 0 } post] && post.Portrait is not null && post.ToString().Length > 0), $"it opens: {subject}");
            alice.Do(server => { server.Boards.Posts[0].Show(); server.Boards.Posts[0].Reactions.Toggle("👍"); });
            Say(alice.Wait(server => server.Boards.Posts[0].Reactions.HasAny), "and takes a reaction");
        }
        // Deleted while someone reads it.
        alice.Do(server => server.Boards.SelectedThread = server.Boards.Threads.First(thread => thread.Subject == "À supprimer"));
        alice.Wait(server => server.Boards.Posts.Count == 1);
        boss.Do(server => server.Boards.SelectedBoard = null);
        boss.Do(server => server.Boards.SelectedBoard = server.Boards.Boards.First(board => board.Path == "Wired/Help"));
        boss.Wait(server => server.Boards.Threads.Any(thread => thread.Subject == "À supprimer"));
        boss.Do(server => server.Boards.SelectedThread = server.Boards.Threads.First(thread => thread.Subject == "À supprimer"));
        boss.Wait(server => server.Boards.Posts.Count == 1);
        boss.Do(server => server.Boards.Posts[0].Delete(told => problem = told));
        Done("delete");
        Say(alice.Wait(server => server.Boards.Threads.Count == 3 && server.Boards.SelectedThread is null), "a thread is deleted under the eyes of who reads it");

        // A visitor who may not read them.
        using var visitor = new Person(this, "guest", "", "Visiteur", "visitor");
        visitor.Start();
        visitor.Wait(IsReady);
        var may = visitor.Thread.Ask(() => visitor.Server.May("wired.account.board.read_boards"));
        visitor.Do(server => server.Section = Section.Boards);
        Say(visitor.Wait(server => server.Boards.BoardShelf is { IsLoading: false } shelf && (shelf.IsLoaded || shelf.HasText)), $"a visitor, who {(may ? "may" : "may not")} read them: {visitor.Thread.Ask(() => visitor.Server.Boards.BoardShelf.Text ?? $"{visitor.Server.Boards.Boards.Count} boards")}");
        Say(visitor.Thread.Error is null, $"no error on the interface of the visitor{(visitor.Thread.Error is { } wrong ? $": {wrong}" : "")}");
        boss.Do(server => server.Rename("Boss", null, _ => { }));
        bob.Do(server => server.Rename("Bob", null, _ => { }));
        foreach (var who in new[] { alice, boss }) who.Wait(server => server.Chats[0].People.Any(person => person.Nick == "Bob") && server.Chats[0].People.Any(person => person.Nick == "Boss"));
    }

    /// <summary>What two people write while a third is away is told to him as he connects, before he opens anything.</summary>
    private void Unread(Person boss, Person alice, Person bob)
    {
        string? problem = "?";
        const string board = "Wired/Help";
        void Write(Person who, string subject)
        {
            who.Do(server => { server.Section = Section.Boards; server.Boards.SelectedBoard = server.Boards.Boards.First(item => item.Path == board); server.Boards.Start(subject, "texte", server.Boards.NewFiles(), told => problem = told); });
            who.Wait(server => problem is null && server.Boards.Threads.Any(thread => thread.Subject == subject));
            problem = "?";
        }
        void Reply(Person who, string subject, string text)
        {
            who.Do(server => { server.Boards.SelectedBoard = server.Boards.Boards.First(item => item.Path == board); server.Boards.SelectedThread = null; });
            who.Wait(server => server.Boards.Threads.Any(thread => thread.Subject == subject));
            who.Do(server => server.Boards.SelectedThread = server.Boards.Threads.First(thread => thread.Subject == subject));
            who.Wait(server => server.Boards.Posts.Count > 0);
            who.Do(server => { server.Boards.Draft = text; server.Boards.SendReply.Execute(null); });
            who.Wait(server => server.Boards.Posts.Any(post => post.Text == text));
        }
        int Count(Person who, string path) => who.Thread.Ask(() => who.Server.Boards.Boards.FirstOrDefault(item => item.Path == path)?.Unread ?? -1);

        Write(bob, "De Bob");
        bob.Do(server => server.Boards.MarkAllRead());
        Say(bob.Wait(server => server.Boards.Unread == 0), "everything is marked as read");
        bob.Do(server => server.Section = Section.Files);
        bob.Stop();
        Write(alice, "Pendant son absence");
        Reply(boss, "De Bob", "une réponse");
        bob.Start();
        Say(bob.Wait(server => server.IsOnline && server.Boards.Unread > 0), "someone comes back");
        bob.Wait(server => server.Boards.Unread == 2, 5);
        Say(Count(bob, board) == 2 && Count(bob, "Wired") == 2 && bob.Thread.Ask(() => bob.Server is { Boards.Unread: 2, HasBoardUnread: true, Section: Section.Chat }), $"what came while away is counted at once, without opening a board: {bob.Thread.Ask(() => bob.Server.Boards.Unread)}, in the board and its parent {Count(bob, board)} {Count(bob, "Wired")}");
        // Connected, and looking elsewhere.
        Reply(alice, "De Bob", "encore une");
        Write(alice, "Un autre");
        Say(bob.Wait(server => server.Boards.Unread == 3), "a new thread and an answer, while looking elsewhere");
        bob.Do(server => { server.Section = Section.Boards; server.Boards.SelectedBoard = server.Boards.Boards.First(item => item.Path == board); server.Boards.SelectedThread = server.Boards.Threads.First(thread => thread.Subject == "De Bob"); });
        Say(bob.Wait(server => server.Boards.Posts.Count == 3 && server.Boards.Unread == 2), "read, it is no longer counted, and the two answers are there");
        // Out of sight, then back: the Mac kept the former posts.
        bob.Do(server => server.Section = Section.Chat);
        Reply(boss, "De Bob", "hors de vue");
        Say(bob.Wait(server => server.Boards.Unread == 3), "one more answer, out of sight");
        bob.Do(server => server.Section = Section.Boards);
        Say(bob.Wait(server => server.Boards.Posts.Any(post => post.Text == "hors de vue")), "it is in the thread on the way back");
        bob.Do(server => server.Section = Section.Chat);
        // One's own answers are not news.
        var before = alice.Thread.Ask(() => alice.Server.Boards.Unread);
        Reply(alice, "Pendant son absence", "de moi-même");
        Thread.Sleep(500);
        Say(alice.Thread.Ask(() => alice.Server.Boards.Unread) <= before, "one's own answer is not counted");
    }

    /// <summary>The files of a post, a chat joined at the start, a transfer and the messages of a former run.</summary>
    private void FoundAgain(Person boss, Person bob)
    {
        string? problem = "?";
        void Done(string what) { if (!boss.Wait(_ => problem != "?") || problem is not null) Say(false, $"{what}: {problem}"); problem = "?"; }
        var (one, two) = (Path.Combine(folder, "un é.txt"), Path.Combine(folder, "deux.txt"));
        File.WriteAllText(one, "un");
        File.WriteAllText(two, "deux");
        boss.Do(server => { server.Section = Section.Boards; server.Boards.SelectedBoard = server.Boards.Boards.First(board => board.Path == "Wired/Help"); });
        DraftFiles? files = null;
        boss.Do(server => { files = server.Boards.NewFiles(); files.Add([one], _ => { }); });
        boss.Wait(_ => files!.All.Count == 1 && files.IsSettled);
        boss.Do(server => server.Boards.Start("Pièces", "avec un fichier", files!, told => problem = told));
        Done("a thread with a file");
        boss.Wait(server => server.Boards.Threads.Any(thread => thread.Subject == "Pièces"));
        boss.Do(server => server.Boards.SelectedThread = server.Boards.Threads.First(thread => thread.Subject == "Pièces"));
        boss.Wait(server => server.Boards.Posts is [{ Attachments.Count: 1 }]);
        string Names() => boss.Thread.Ask(() => string.Join(", ", boss.Server.Boards.Posts[0].Attachments.Select(file => file.Name).Order(StringComparer.Ordinal)));
        boss.Do(server => { files = server.Boards.Posts[0].NewFiles(); files.Add([two], _ => { }); });
        boss.Wait(_ => files!.All.Count == 1 && files.IsSettled);
        boss.Do(server => server.Boards.Posts[0].Edit("Pièces", "avec deux", told => problem = told, server.Boards.Posts[0].Raw.Attachments, files));
        Done("one more file");
        Say(boss.Wait(server => server.Boards.Posts[0].Attachments.Count == 2), $"a file is added to a post: {Names()}");
        boss.Do(server => server.Boards.Posts[0].Edit("Pièces", "avec un", told => problem = told, [.. server.Boards.Posts[0].Raw.Attachments.Where(file => file.Name == "deux.txt")]));
        Done("one less");
        Say(boss.Wait(server => server.Boards.Posts[0].Attachments is [{ Name: "deux.txt" }]), $"another is taken out: {Names()}");
        boss.Do(server => server.Boards.Posts[0].Edit("Pièces", "sans rien", told => problem = told, []));
        Done("none");
        Say(boss.Wait(server => server.Boards.Posts[0].Attachments.Count == 0), $"and the last one: {Names()}");
        boss.Do(server => server.Boards.Posts[0].Reactions.Toggle("🎉"));
        Say(bob.Wait(server => server.Boards.Threads.Count == 0 || true) && boss.Wait(server => server.Boards.Threads.First(thread => thread.Subject == "Pièces").Emojis == "🎉"), "its reaction shows in the list");

        // Another chat, to be joined each time; and what is said in the main one, kept.
        boss.Do(server => { server.App.Preferences = server.App.Preferences with { KeepsChats = true }; server.CreatePublic("Verger", told => problem = told); });
        Done("a public chat");
        boss.Wait(server => server.Chats.Any(chat => chat.Name == "Verger"));
        boss.Do(server => { var chat = server.Chats.First(chat => chat.Name == "Verger"); chat.JoinsAtStart = true; if (chat.Join.CanExecute(null)) chat.Join.Execute(null); });
        Say(boss.Wait(server => server.Chats.First(chat => chat.Name == "Verger").IsJoined), "a chat is joined");
        boss.Do(server => { server.SelectedChat = server.Chats[0]; server.SelectedChat.Draft = "le mirabellier est planté"; server.SelectedChat.Send.Execute(null); });
        boss.Wait(server => server.Chats[0].Transcript.Lines.Any(line => line.Text == "le mirabellier est planté"));
        // A transfer that is stopped by the end of the program.
        var heavy = Path.Combine(folder, "tonneau.bin");
        using (var file = File.Create(heavy)) file.SetLength(900_000_000);
        boss.Do(server => { server.Section = Section.Files; server.Files.Upload([heavy]); });
        Say(boss.Wait(server => server.Transfers.All.Any(transfer => transfer is { Name: "tonneau.bin", IsRunning: true })), "a file leaves");
        boss.Do(server => server.App.Leaving(null));
        boss.Stop();
        boss.Start(isAgain: true);
        Say(boss.Wait(IsReady), "closed and opened");
        Say(boss.Wait(server => server.Transfers.All.Any(transfer => transfer is { Name: "tonneau.bin", IsPaused: true })), $"the transfer is there, paused: {boss.Thread.Ask(() => string.Join(", ", boss.Server.Transfers.All.Select(transfer => $"{transfer.Name} {transfer.Detail}")))}");
        boss.Do(server => server.Transfers.All.First(transfer => transfer.Name == "tonneau.bin").Retry.Execute(null));
        Say(boss.Wait(server => server.Transfers.All.Any(transfer => transfer is { Name: "tonneau.bin", IsFinished: true }), 60), $"it goes on to its end: {boss.Thread.Ask(() => boss.Server.Transfers.All.First(transfer => transfer.Name == "tonneau.bin").Detail)}");
        Say(boss.Wait(server => server.Chats.Any(chat => chat is { Name: "Verger", IsJoined: true })), "the chat is joined by itself");
        boss.Do(server => server.ChatSearch.Find("mirabellier"));
        Say(boss.Wait(server => server.ChatSearch.Hits is [{ Text: "le mirabellier est planté" }]), $"what was said is found: {boss.Thread.Ask(() => boss.Server.ChatSearch.Text)}");
        boss.Do(server => server.ChatSearch.Open(server.ChatSearch.Hits[0]));
        Say(boss.Thread.Ask(() => boss.Server.Chats[0].Transcript.Wanted?.Text) == "le mirabellier est planté", "and shown where it was said");
        ArchiveModel? archive = null;
        boss.Do(server => { archive = new(server.App, server); archive.Find("mirabellier"); });
        Say(boss.Wait(_ => archive!.Lines.Any(line => line.IsFound)) && boss.Thread.Ask(() => archive!.Rooms.Any(room => room.Name == "Verger")), "in the history too, where each chat has its name");
        File.Delete(heavy);
    }

    /// <summary>Everything is read, on two servers at once. The words are in subjects, in first posts, in answers, with capitals and accents.</summary>
    private void SmartBoardsAllRead(Person boss)
    {
        string? problem = "?";
        void Done(string what) { if (!boss.Wait(_ => problem != "?") || problem is not null) Say(false, $"{what}: {problem}"); problem = "?"; }
        void Begin(string board, string subject, string text) { boss.Do(server => { server.Boards.SelectedBoard = server.Boards.Boards.First(item => item.Path == board); server.Boards.Start(subject, text, server.Boards.NewFiles(), told => problem = told); }); Done(subject); boss.Wait(server => server.Boards.Threads.Any(thread => thread.Subject == subject)); }
        static string Subjects(BoardsModel boards) => string.Join(", ", boards.Threads.Select(thread => thread.Subject).Order(StringComparer.Ordinal));
        void Look(string what, SmartBoard made, string expected, double seconds = 20)
        {
            boss.Do(server => { server.Boards.SelectedBoard = server.Boards.Boards.First(board => board.Path == "Wired/Help"); server.Boards.Keep(made); });
            Say(boss.Wait(server => server.Boards.ThreadShelf.IsLoaded && Subjects(server.Boards) == expected, seconds), $"{what}: {boss.Thread.Ask(() => $"[{Subjects(boss.Server.Boards)}] {boss.Server.Boards.ThreadShelf.Text}")}");
        }
        boss.Do(server => server.Section = Section.Boards);
        boss.Wait(server => server.Boards.BoardShelf.IsLoaded);
        Begin("Wired/Announcements", "ZEPHYR est là", "bonjour");
        Begin("Wired/Help", "Premier message", "Le Zéphyr souffle, zephyr aussi");
        Begin("Rien ici", "Une réponse", "rien");
        boss.Do(server => server.Boards.SelectedThread = server.Boards.Threads.First(thread => thread.Subject == "Une réponse"));
        boss.Wait(server => server.Boards.Posts.Count == 1);
        boss.Do(server => { server.Boards.Draft = "un zephyr dans la réponse"; server.Boards.SendReply.Execute(null); });
        boss.Wait(server => server.Boards.Posts.Count == 2);
        boss.Do(server => server.Boards.MarkAllRead());
        Thread.Sleep(1_500);

        const string everywhere = "Premier message, Une réponse, ZEPHYR est là";
        Look("by subject, everything read", new("z", "Zephyr", Subject: "zephyr"), "ZEPHYR est là");
        Look("contains, everything read", new("z", "Zephyr", Words: " zephyr "), everywhere);
        Look("contains, in one board and those inside", new("z", "Zephyr", "Wired", Words: "Zephyr"), "Premier message, ZEPHYR est là");
        Look("only what is not read: empty, and why", new("z", "Zephyr", Words: "zephyr", UnreadOnly: true), "");
        Say(boss.Thread.Ask(() => boss.Server.Boards.ThreadShelf.Text!).StartsWith("SmartBoard_ReadWords", StringComparison.Ordinal), "it says that they are read");
        Look("words that nothing holds", new("z", "Zephyr", Words: "introuvable"), "");
        Say(boss.Thread.Ask(() => boss.Server.Boards.ThreadShelf.Text!).StartsWith("SmartBoard_NoneWords", StringComparison.Ordinal), "it says that nothing holds them");
        Look("its words are changed", new("z", "Zephyr", Words: "zephyr"), everywhere);

        // The same account on a second connection of the same program: each has its own answers.
        boss.Do(server => { var draft = server.App.NewDraft(); (draft.Address, draft.Name, draft.Login, draft.Password, draft.Nick) = ($"{Host}:{Port}", "Autre", "alice", "a é", "Boss2"); server.App.Save(draft); server.App.Servers[1].Connect.Execute(null); });
        if (boss.Wait(server => server.App.Servers[1].State == ServerState.Asking, 3)) boss.Do(server => server.App.Servers[1].Question!.Accept());
        Say(boss.Wait(server => server.App.Servers[1].IsOnline), "a second server at once");
        boss.Do(server => { server.App.Servers[1].Section = Section.Boards; });
        boss.Wait(server => server.App.Servers[1].Boards.Listed.Any(board => board.Smart?.Id == "z"));
        boss.Do(server => server.App.Servers[1].Boards.SelectedBoard = server.App.Servers[1].Boards.Listed.First(board => board.Smart?.Id == "z"));
        // That account may not search: its subjects show, and the page says so.
        Say(boss.Wait(server => server.App.Servers[1].Boards is { ThreadShelf.Problem: "Board_SmartNeedsSearch" } other && Subjects(other) == "ZEPHYR est là") && boss.Thread.Ask(() => Subjects(boss.Server.Boards)) == everywhere, $"the smart board on both: {boss.Thread.Ask(() => $"{Subjects(boss.Server.App.Servers[1].Boards)} {boss.Server.App.Servers[1].Boards.ThreadShelf.Problem}, may search: {boss.Server.App.Servers[1].Boards.CanSearch}")}");

        // One goes elsewhere while something comes, and comes back.
        boss.Do(server => server.Section = Section.Chat);
        boss.Do(server => { var other = server.App.Servers[1].Boards; other.SelectedBoard = other.Boards.First(board => board.Path == "Wired/Help"); });
        Begin("Wired/Help", "Nouveau", "encore un zephyr");
        boss.Do(server => { server.Section = Section.Boards; server.Boards.SelectedBoard = server.Boards.Listed.First(board => board.Smart?.Id == "z"); });
        Say(boss.Wait(server => Subjects(server.Boards) == "Nouveau, " + everywhere), $"one that came while it was not on screen: {boss.Thread.Ask(() => Subjects(boss.Server.Boards))}");
        // And while it is: started from the second connection.
        boss.Do(server => { var other = server.App.Servers[1].Boards; other.SelectedBoard = other.Boards.First(board => board.Path == "Wired/Help"); other.Start("Tard", "le zephyr du soir", other.NewFiles(), told => problem = told); });
        Done("Tard");
        Say(boss.Wait(server => Subjects(server.Boards) == "Nouveau, Premier message, Tard, Une réponse, ZEPHYR est là"), $"one that comes while it is on screen: {boss.Thread.Ask(() => Subjects(boss.Server.Boards))}");

        // The program is closed and opened.
        boss.Stop();
        boss.Start(isAgain: true);
        if (!boss.Wait(IsReady, 5)) { Console.WriteLine($"note: {boss.Thread.Ask(() => $"{boss.Server.State} {boss.Server.StateText} {boss.Model.Servers.Count} at start: {boss.Server.Saved.ConnectsAtStart}")}"); boss.Do(server => server.Connect.Execute(null)); }
        Say(boss.Wait(IsReady), "opened again");
        boss.Do(server => server.Section = Section.Boards);
        boss.Wait(server => server.Boards.Listed.Any(board => board.Smart?.Id == "z"));
        boss.Do(server => server.Boards.SelectedBoard = server.Boards.Listed.First(board => board.Smart?.Id == "z"));
        Say(boss.Wait(server => server.Boards.ThreadShelf.IsLoaded && Subjects(server.Boards) == "Nouveau, Premier message, Tard, Une réponse, ZEPHYR est là"), $"after a restart: {boss.Thread.Ask(() => Subjects(boss.Server.Boards))}");
        boss.Do(server => server.Boards.Remove(server.Boards.SelectedBoard!.Smart!));
    }

    /// <summary>A board that holds others, moved whole; a long thread, opened at its end and at what was found.</summary>
    private void Nested(Person boss, Person bob)
    {
        string? problem = "?";
        void Told(string? told) => problem = told;
        void Make(string parent, string name) { problem = "?"; boss.Do(server => server.Boards.Create(parent, name, server.Boards.NewRights, Told)); boss.Wait(_ => problem != "?"); }
        static bool Has(ServerModel server, string path) => server.Boards.Boards.Any(board => board.Path == path);
        foreach (var who in new[] { boss, bob }) who.Do(server => server.Section = Section.Boards);
        Make("", "Serre");
        Make("Serre", "Semis");
        Make("Serre/Semis", "Tomates");
        Say(boss.Wait(server => Has(server, "Serre/Semis/Tomates")) && problem is null, $"boards one in the other: {problem}");
        boss.Do(server => { server.Boards.SelectedBoard = server.Boards.Boards.First(board => board.Path == "Serre/Semis/Tomates"); server.Boards.Start("Variétés", "début", server.Boards.NewFiles(), Told); });
        boss.Wait(server => server.Boards.Threads.Any(thread => thread.Subject == "Variétés"));
        boss.Do(server => server.Boards.SelectedThread = server.Boards.Threads.First(thread => thread.Subject == "Variétés"));
        boss.Wait(server => server.Boards.Posts.Count == 1);
        for (var number = 1; number <= 5; number++)
        {
            boss.Do(server => { server.Boards.Draft = number == 3 ? "la cornue des Andes" : $"suite {number}"; server.Boards.SendReply.Execute(null); });
            boss.Wait(server => server.Boards.Posts.Count == number + 1);
        }
        problem = "?";
        boss.Do(server => server.Boards.Rename(server.Boards.Boards.First(board => board.Path == "Serre"), "Verger", Told));
        Say(boss.Wait(server => problem != "?" && Has(server, "Verger/Semis/Tomates") && !Has(server, "Serre/Semis"), 10) && problem is null, $"those inside go along: {problem}");
        Say(bob.Wait(server => Has(server, "Verger/Semis/Tomates") && !Has(server, "Serre"), 10), "the other sees them in their place");
        string? place = null;
        bob.Do(server => { server.Boards.Opened += post => place = post is null ? "end" : post.Text; server.Boards.SelectedBoard = server.Boards.Boards.First(board => board.Path == "Verger/Semis/Tomates"); });
        Say(bob.Wait(server => server.Boards.Threads.Any(thread => thread.Subject == "Variétés")), "with their threads");
        bob.Do(server => server.Boards.SelectedThread = server.Boards.Threads.First(thread => thread.Subject == "Variétés"));
        Say(bob.Wait(_ => place is not null) && place == "end", $"a thread opens at its end: {place}");
        for (var turn = 0; turn < 10 && !boss.Thread.Ask(() => boss.Server.Boards.Hits.Count > 0); turn++) { boss.Do(server => { server.Boards.Find(""); server.Boards.Find("cornue"); }); boss.Wait(server => server.Boards.Hits.Count > 0, 1); }
        place = null;
        boss.Do(server => server.Boards.Opened += post => place = post is null ? "end" : post.Text);
        boss.Do(server => server.Boards.Open(server.Boards.Hits[0]));
        Say(boss.Wait(_ => place is not null) && place == "la cornue des Andes" && boss.Thread.Ask(() => boss.Server.Boards.Posts.Any(post => post.Blocks.Any(block => block.Pieces.Any(piece => piece.Style.HasFlag(TextStyle.Found) && piece.Text == "cornue")))), $"what was found is where one goes, and its word is marked: {place}");
        boss.Do(server => server.Boards.Find(""));
        problem = "?";
        boss.Do(server => server.Boards.Delete(server.Boards.Threads.First(thread => thread.Subject == "Variétés"), Told));
        Say(boss.Wait(server => problem != "?" && server.Boards.Threads.Count == 0) && problem is null, $"a thread is deleted from the list: {problem}");
        foreach (var path in new[] { "Verger/Semis/Tomates", "Verger/Semis", "Verger" }) { problem = "?"; boss.Do(server => server.Boards.Delete(server.Boards.Boards.First(board => board.Path == path), Told)); boss.Wait(server => problem != "?" && !Has(server, path)); }
        foreach (var who in new[] { boss, bob }) who.Do(server => server.Section = Section.Chat);
    }

    /// <summary>Two people look at the same folders. One sends, moves, links and deletes; the other touches nothing, and sees it.</summary>
    private void Browse(Person boss, Person alice)
    {
        string? problem = "?";
        void Told(string? told) => problem = told;
        static string Place(ServerModel server) => string.Join(' ', server.Files.Columns.Select(column => column.Path));
        static FolderModel? Column(ServerModel server, string path) => server.Files.Columns.FirstOrDefault(column => column.Path == path);
        static bool Holds(ServerModel server, string folder, string name) => Column(server, folder)?.Entries.Any(file => file.Name.Normalize() == name) == true;
        boss.Do(server => { server.Files.Layout = FilesLayout.Columns; server.Section = Section.Files; });
        boss.Wait(server => server.Files.Shelf is { IsLoaded: true, IsLoading: false });
        boss.Do(server => server.Files.Go("/"));
        foreach (var name in new[] { "Navigateur", "Navigateur/A", "Navigateur/A/Dedans", "Navigateur/B" }) { problem = "?"; boss.Do(server => server.Files.Create(name.Split('/')[^1], Told, null, "/" + string.Join('/', name.Split('/').SkipLast(1)))); boss.Wait(_ => problem != "?"); }
        Say(problem is null && boss.Wait(server => Holds(server, "/", "Navigateur")), $"folders are made: {problem}");
        foreach (var who in new[] { boss, alice })
        {
            who.Do(server => { server.Files.Layout = FilesLayout.Columns; server.Section = Section.Files; server.Files.Go("/Navigateur/A/Dedans"); });
            Say(who.Wait(server => Place(server) == "/ /Navigateur /Navigateur/A /Navigateur/A/Dedans" && server.Files.Columns.All(column => column.Shelf.IsLoaded)), $"four columns: {who.Thread.Ask(() => Place(who.Server))}");
        }
        Thread.Sleep(800);

        var local = Path.Combine(folder, "envoyé.txt");
        File.WriteAllText(local, "du bureau");
        boss.Do(server => server.Files.Upload([local], server.Files.FolderAt("/Navigateur/A")));
        Say(boss.Wait(server => Holds(server, "/Navigateur/A", "envoyé.txt"), 6), "what one sends in a folder shows by itself");
        Say(alice.Wait(server => Holds(server, "/Navigateur/A", "envoyé.txt"), 6), "and shows to the other");
        alice.Do(server => server.Files.Choose(Column(server, "/Navigateur/A")!, [Column(server, "/Navigateur/A")!.Entries.First(file => file.Name.Normalize() == "envoyé.txt")]));
        File.WriteAllText(Path.Combine(folder, "autre.txt"), "encore");
        boss.Do(server => server.Files.Upload([Path.Combine(folder, "autre.txt")], server.Files.FolderAt("/Navigateur/A")));
        Say(alice.Wait(server => Holds(server, "/Navigateur/A", "autre.txt"), 6) && alice.Thread.Ask(() => alice.Server.Files.Selection is [var one] && one.Name.Normalize() == "envoyé.txt"), "the choice of the other stays");

        problem = "?";
        boss.Do(server => server.Files.Take(server.Files.Hold([.. Column(server, "/Navigateur/A")!.Entries.Where(file => !file.IsFolder)]), server.Files.FolderAt("/Navigateur/B"), false, Told));
        Say(boss.Wait(server => problem != "?" && !Holds(server, "/Navigateur/A", "autre.txt")) && problem is null, $"two files are moved at once: {problem}");
        Say(alice.Wait(server => !Holds(server, "/Navigateur/A", "envoyé.txt") && server.Files.Selection.All(file => file.IsFolder), 6), "they leave the folder of the other, and what was chosen with them");
        alice.Do(server => server.Files.Go("/Navigateur/B"));
        Say(alice.Wait(server => Holds(server, "/Navigateur/B", "envoyé.txt") && Holds(server, "/Navigateur/B", "autre.txt")), "they are in the other folder");
        problem = "?";
        boss.Do(server => server.Files.Take(server.Files.Hold([server.Files.FolderAt("/Navigateur/A/Dedans")]), server.Files.FolderAt("/Navigateur/B"), true, Told));
        Say(boss.Wait(_ => problem != "?") && problem is null && alice.Wait(server => Holds(server, "/Navigateur/B", "Dedans"), 6), $"a link is made, and seen: {problem}");
        problem = "?";
        boss.Do(server => server.Files.Label([.. Column(server, "/Navigateur")!.Entries], 4, Told));
        Say(boss.Wait(_ => problem != "?") && problem is null && alice.Wait(server => Column(server, "/Navigateur")!.Entries.All(file => file.Label == 4), 6), $"labels on several: {problem}");

        // The folder one is in is moved by oneself; then deleted by someone else.
        problem = "?";
        boss.Do(server => server.Files.Take(server.Files.Hold([server.Files.FolderAt("/Navigateur/A")]), server.Files.FolderAt("/Navigateur/B"), false, Told));
        Say(boss.Wait(server => problem != "?" && server.Files.Path == "/Navigateur/B/A/Dedans" && server.Files.Shelf.IsLoaded), $"one goes along with the folder one is in: {boss.Thread.Ask(() => boss.Server.Files.Path)} {problem}");
        alice.Do(server => server.Files.Go("/Navigateur/B/A"));
        alice.Wait(server => server.Files.Shelf.IsLoaded && Place(server) == "/ /Navigateur /Navigateur/B /Navigateur/B/A");
        Thread.Sleep(500);
        problem = "?";
        boss.Do(server => server.Files.Delete([server.Files.FolderAt("/Navigateur/B/A")], Told));
        Say(alice.Wait(server => server.Files.Path == "/Navigateur/B" && server.Files.Shelf is { IsLoaded: true, Problem: null }, 8), $"deleted under the eyes of the other, who is in the one that held it: {alice.Thread.Ask(() => alice.Server.Files.Path)}");
        Say(boss.Wait(server => problem is null && server.Files.Path == "/Navigateur/B", 8), $"and so is who did it: {boss.Thread.Ask(() => boss.Server.Files.Path)} {problem}");

        // A transfer, and its place.
        boss.Do(server => { server.Section = Section.Chat; server.Files.Go("/"); });
        boss.Do(server => server.Transfers.All.First(transfer => transfer.IsUpload && transfer.Name.Normalize() == "envoyé.txt").ShowOnServer());
        Say(boss.Wait(server => server is { Section: Section.Files, Files.Path: "/Navigateur" }, 5), "a transfer whose folder went away leads to one that is there");
        File.WriteAllText(Path.Combine(folder, "montré.txt"), "ici");
        boss.Do(server => server.Files.Upload([Path.Combine(folder, "montré.txt")], server.Files.FolderAt("/Navigateur/B")));
        boss.Wait(server => server.Transfers.All.Any(transfer => transfer.Name.Normalize() == "montré.txt" && transfer.CanShowOnServer));
        boss.Do(server => { server.Section = Section.Chat; server.Files.Go("/"); server.Transfers.All.First(transfer => transfer.Name.Normalize() == "montré.txt").ShowOnServer(); });
        Say(boss.Wait(server => server.Files is { Path: "/Navigateur/B", Selection: [var one] } && one.Name.Normalize() == "montré.txt"), "from a transfer to its file, chosen in its folder");

        // As a list, with a folder unfolded.
        alice.Do(server => { server.Files.Layout = FilesLayout.List; server.Files.Go("/"); });
        alice.Wait(server => server.Files.Rows.Any(row => row.File.Name == "Navigateur"));
        alice.Do(server => server.Files.Unfold(server.Files.Rows.First(row => row.File.Name == "Navigateur"), true));
        alice.Wait(server => server.Files.Rows.Any(row => row is { Level: 1, File.Name: "B" }));
        alice.Do(server => server.Files.Unfold(server.Files.Rows.First(row => row.File.Name == "B"), true));
        Say(alice.Wait(server => server.Files.Rows.Any(row => row.Level == 2 && row.File.Name.Normalize() == "montré.txt")), "a folder unfolds in the list");
        Thread.Sleep(500);
        boss.Do(server => server.Files.Delete([.. server.Files.Entries.Where(file => file.Name.Normalize() == "montré.txt")], Told));
        Say(alice.Wait(server => server.Files.Rows.Any(row => row is { Level: 2 }) && server.Files.Rows.All(row => row.File.Name.Normalize() != "montré.txt"), 6), "and follows what happens in it");
        alice.Do(server => server.Files.Layout = FilesLayout.Columns);
        boss.Do(server => server.Files.Go("/"));
        boss.Do(server => server.Files.Delete([server.Files.FolderAt("/Navigateur")], Told));
        Say(boss.Wait(server => !Holds(server, "/", "Navigateur")) && alice.Wait(server => server.Files.Path == "/" && !Holds(server, "/", "Navigateur"), 8), "everything is put away");
    }

    private void Daily(Person boss, Person alice)
    {
        string? problem = "?";
        boss.Do(server => { server.Section = Section.Boards; server.Boards.SelectedBoard = server.Boards.Boards.First(board => board.Path == "Essai"); });
        boss.Do(server => server.Boards.Start("Boutures é", "Le figuier attend", server.Boards.NewFiles(), told => problem = told));
        boss.Wait(server => problem is null && server.Boards.Threads.Any(thread => thread.Subject == "Boutures é"));
        boss.Do(server => server.Boards.SelectedThread = server.Boards.Threads.First(thread => thread.Subject == "Boutures é"));
        boss.Wait(server => server.Boards.Posts.Count == 1);
        problem = "?";
        boss.Do(server => server.Boards.Posts[0].Edit("Boutures é", "Le citronnier 🍋 attend", told => problem = told));
        Say(boss.Wait(server => problem is null && server.Boards.Posts is [{ Text: "Le citronnier 🍋 attend" }]), "a post is changed");
        boss.Do(server => server.Boards.Find("citronnier"));
        Say(boss.Wait(server => server.Boards.Hits.Any(hit => hit.Subject == "Boutures é")), "it is found by its new words");
        boss.Do(server => { server.Boards.Find(""); server.Boards.Draft = "à effacer"; server.Boards.SendReply.Execute(null); });
        boss.Wait(server => server.Boards.Posts.Count == 2);
        boss.Do(server => server.Boards.Posts[1].Delete(told => problem = told));
        Say(boss.Wait(server => server.Boards.Posts.Count == 1) && problem is null, "an answer is deleted");

        var plan = Path.Combine(folder, "plan é.txt");
        File.WriteAllText(plan, "semer, arroser é");
        boss.Do(server => { server.Section = Section.Files; server.Files.Upload([plan]); });
        Say(boss.Wait(server => server.Files.Entries.Any(entry => entry.Name.Normalize() == "plan é.txt")), "a file is sent");
        var found = false;
        for (var turn = 0; turn < 10 && !found; turn++) { boss.Do(server => server.Files.Find("plan")); found = boss.Wait(server => server.Files.IsSearching && server.Files.Entries.Any(entry => entry.Name.Normalize() == "plan é.txt"), 1); }
        Say(found, "it is found in the search");
        boss.Do(server => server.Files.Find(""));
        boss.Wait(server => server.Files.Entries.Any(entry => entry.Name.Normalize() == "plan é.txt"));
        FileModel File_(ServerModel server) => server.Files.Entries.First(entry => entry.Name.Normalize() == "plan é.txt");
        byte[]? shown = null;
        boss.Do(server => server.Files.Preview(File_(server), (data, _) => shown = data));
        Say(boss.Wait(_ => shown is not null) && System.Text.Encoding.UTF8.GetString(shown!) == "semer, arroser é", "it is looked at without being saved");
        problem = "?";
        boss.Do(server => server.Files.Rename(File_(server), "projet é.txt", told => problem = told));
        Say(boss.Wait(server => server.Files.Entries.Any(entry => entry.Name.Normalize() == "projet é.txt")) && problem is null, "it is renamed");
        boss.Do(server => server.Files.Delete([.. server.Files.Entries.Where(entry => entry.Name.Normalize() == "projet é.txt")], told => problem = told));
        Say(boss.Wait(server => server.Files.Entries.All(entry => entry.Name.Normalize() != "projet é.txt")) && problem is null, "it is deleted");

        // A picture of 1 x 1, seen by the others.
        var picture = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
        boss.Do(server => server.App.Preferences = server.App.Preferences with { Picture = picture });
        Say(alice.Wait(server => See(server, "Boss").Portrait.Picture is { } seen && seen.AsSpan().SequenceEqual(picture)), "a picture is chosen, and the others see it");

        problem = "?";
        boss.Do(server => server.ChangePassword("nouveau é 日", told => problem = told));
        Say(boss.Wait(_ => problem is null), "the password is changed");
        boss.Do(server => { server.Disconnect.Execute(null); });
        boss.Wait(server => !server.IsOnline);
        boss.Do(server => server.Connect.Execute(null));
        Say(boss.Wait(IsReady), "one connects again with the new one, without typing it");
    }

    private void Folders(Person alice)
    {
        // Up: accents, an empty folder, a deep one.
        var album = Path.Combine(folder, "Album d’été");
        Directory.CreateDirectory(Path.Combine(album, "vide"));
        Directory.CreateDirectory(Path.Combine(album, "a", "b é"));
        for (var index = 0; index < 40; index++) File.WriteAllBytes(Path.Combine(album, index % 2 == 0 ? "a" : @"a\b é", $"photo é {index}.bin"), RandomNumberGenerator.GetBytes(1 + index * 9_000));
        File.WriteAllText(Path.Combine(album, "Thumbs.db"), "x");
        alice.Do(server => server.Section = Section.Files);
        alice.Wait(server => server.Files.Shelf.IsLoaded);
        alice.Do(server => server.Files.Upload([album]));
        Say(alice.Wait(server => server.Transfers.All.Any(transfer => transfer is { IsFolder: true, IsUpload: true, IsFinished: true }), 60), $"a whole folder is sent: {alice.Thread.Ask(() => alice.Server.Transfers.All[0].Detail)}");
        var back = Directory.CreateDirectory(Path.Combine(folder, "retour")).FullName;
        void Fetch(string name)
        {
            alice.Do(server => { server.Transfers.ClearFinished.Execute(null); server.Files.Shelf.Load(); });
            alice.Wait(server => server.Files.Entries.Any(entry => entry.Name.Normalize() == name));
            alice.Do(server => server.Files.Download([.. server.Files.Entries.Where(entry => entry.Name.Normalize() == name)], back));
            alice.Wait(server => server.Transfers.All.Any(transfer => transfer.IsOver), 90);
        }
        static Dictionary<string, string> Content(string root) => Directory.GetFiles(root, "*", SearchOption.AllDirectories).Where(path => Path.GetFileName(path) != "Thumbs.db").ToDictionary(path => path[(root.Length + 1)..].Normalize(), Hash);
        Fetch("Album d’été");
        var (sent, received) = (Content(album), Directory.Exists(Path.Combine(back, "Album d’été")) ? Content(Path.Combine(back, "Album d’été")) : []);
        Say(sent.Count == 40 && received.Count == 40 && sent.All(file => received.GetValueOrDefault(file.Key) == file.Value) && Directory.Exists(Path.Combine(back, "Album d’été", "vide")), $"it comes back identical: {received.Count} files");

        // Down: names a Mac allows and Windows does not. The starter put them on the server.
        Fetch("Pièges");
        var traps = Path.Combine(back, "Pièges");
        var names = Directory.Exists(traps) ? Directory.GetFiles(traps).Select(Path.GetFileName).Order().ToList() : [];
        Say(names.Count == 6 && Directory.GetFiles(traps).All(path => File.ReadAllText(path) == "contenu"), $"names that Windows refuses are changed, and nothing is lost: {string.Join(" | ", names)} — {alice.Thread.Ask(() => alice.Server.Transfers.All[0].Detail)}");
        Fetch("Profond");
        var deep = Directory.Exists(Path.Combine(back, "Profond")) ? Directory.GetFiles(Path.Combine(back, "Profond"), "*", SearchOption.AllDirectories) : [];
        Say(deep.Length == 1 && File.ReadAllText(deep[0]) == "au fond", $"a path of {deep.FirstOrDefault()?.Length ?? 0} letters, longer than the old limit of Windows — {alice.Thread.Ask(() => alice.Server.Transfers.All[0].Detail)}");
        Say(Directory.GetFileSystemEntries(back, "*.wiredpart", SearchOption.AllDirectories).Length == 0, "nothing unfinished is left");
    }

    /// <summary>Not a slow disk: one that others keep busy, which is what can be made here without any right.</summary>
    private void BusyDisk(Person alice)
    {
        var heavy = Path.Combine(folder, "lourd.bin");
        using (var file = File.Create(heavy)) for (var part = 0; part < 40; part++) file.Write(RandomNumberGenerator.GetBytes(5_000_000));
        var hash = Hash(heavy);
        alice.Do(server => server.Files.Upload([heavy]));
        alice.Wait(server => server.Transfers.All.Any(transfer => transfer is { Name: "lourd.bin", IsUpload: true, IsFinished: true }), 120);
        using var stop = new CancellationTokenSource();
        var written = 0L;
        var others = Enumerable.Range(0, 4).Select(number => Task.Run(() =>
        {
            var path = Path.Combine(folder, $"occupe{number}");
            using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough | FileOptions.DeleteOnClose);
            var block = RandomNumberGenerator.GetBytes(64 * 1024);
            while (!stop.IsCancellationRequested) { file.Position = Random.Shared.Next(4_000) * 65_536L; file.Write(block); Interlocked.Add(ref written, block.Length); }
        })).ToArray();
        var down = Directory.CreateDirectory(Path.Combine(folder, "bas")).FullName;
        alice.Do(server => { server.Transfers.ClearFinished.Execute(null); server.Files.Shelf.Load(); });
        alice.Wait(server => server.Files.Entries.Any(entry => entry.Name == "lourd.bin"));
        alice.Do(server => server.Files.Download([.. server.Files.Entries.Where(entry => entry.Name == "lourd.bin")], down));
        List<double> times = [];
        for (var turn = 0; !alice.Thread.Ask(() => alice.Server.Transfers.All.Any(transfer => transfer.IsOver)) && turn < 400; turn++)
        {
            var (watch, text) = (Stopwatch.StartNew(), $"tour {turn}");
            alice.Do(server => { server.Chats[0].Draft = text; server.Chats[0].Send.Execute(null); });
            alice.Wait(server => server.Chats[0].Transcript.Lines.Any(line => line.Text == text));
            Thread.Sleep(100); // The server lets through ten a second.
            times.Add(watch.Elapsed.TotalMilliseconds);
        }
        stop.Cancel();
        Task.WaitAll(others);
        Say(alice.Thread.Ask(() => alice.Server.Transfers.All.Any(transfer => transfer.IsFinished)) && Hash(Path.Combine(down, "lourd.bin")) == hash, $"200 MB arrive while others write {written / 1_000_000} MB on the same disk; {times.Count} messages of the chat meanwhile, in ms: {string.Join(" ", times.Take(40).Select(time => time.ToString("0", null)))}");
    }
}
