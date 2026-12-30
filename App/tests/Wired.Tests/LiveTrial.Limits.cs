using Wired.Bridge;
using Wired.ViewModels;

namespace Wired.Tests;

/// <summary>The part of "live6" about what a server refuses, names or changes by itself: nicknames, accounts, texts changed there, and more news than it tells one by one.</summary>
internal sealed partial class LiveTrial
{
    /// <summary>What the launcher adds to "Tools" while The Workshop is stopped: more than the servers tell one by one.</summary>
    private const int Many = 230;

    /// <summary>An account made by one, with these rights beside those of a visitor.</summary>
    private void Make(Person boss, string name, string fullName, bool isGroup, string[] rights, string mainGroup = "")
    {
        AccountDraft? draft = null;
        string? problem = "?";
        boss.Do(server => { server.Section = Section.Administration; server.Administration.Part = AdministrationPart.Accounts; });
        boss.Wait(server => server.Administration.Accounts.Any(account => account.Name == "guest"));
        boss.Do(server => server.Administration.Create(isGroup, (made, _) => draft = made));
        boss.Wait(_ => draft is not null);
        boss.Do(_ =>
        {
            (draft!.Name, draft.FullName, draft.MainGroup) = (name, fullName, mainGroup);
            if (!isGroup) draft.Password = "p é";
            foreach (var choice in draft.Choices.Where(choice => rights.Contains(choice.Name.Split('.')[^1]))) choice.IsOn = true;
            draft.Save(told => problem = told);
        });
        Say(boss.Wait(server => problem is null && server.Administration.Accounts.Any(account => account.Name == name)), $"made: {name} {problem}");
    }

    private void TryNames(Person workshop)
    {
        Make(workshop, "desk", "Workshop desk", false, ["cannot_set_nick"]);
        using var desk = new Person(this, "desk", "p é", "Rosalie", "desk");
        // Nothing of it shows: refused as it connects.
        using var nameless = new Person(this, "guest", "", "\u200B\u200B", "nameless");
        foreach (var person in new[] { desk, nameless }) { person.Start(); Say(person.Wait(IsReady), "connected"); }
        string Notices(Person person) => person.Thread.Ask(() => string.Join(" / ", person.Server.Chats[0].Transcript.Lines.Where(line => line.Said is null).Select(line => line.Text)));
        Say(desk.Wait(server => server.CurrentNick == "Workshop desk") && Notices(desk).Contains("Nick_Kept(Workshop desk)", StringComparison.Ordinal), $"an account that keeps its nickname: {desk.Thread.Ask(() => desk.Server.CurrentNick)}; {Notices(desk)}");
        string Rename(Person person, string? nick, string? status)
        {
            var answer = "";
            person.Do(server => server.Rename(nick, status, problem => answer = problem ?? "done"));
            person.Wait(_ => answer.Length > 0);
            return $"{answer} {person.Thread.Ask(() => person.Server.CurrentNick)}";
        }
        var refused = Rename(desk, "Rosalie", null);
        Say(refused == "Nick_Kept(Workshop desk) Workshop desk", $"another one is refused, and said: {refused}");
        Say(Rename(desk, null, "Back soon") == "done Workshop desk" && workshop.Wait(server => server.Chats[0].People.Any(person => person is { Nick: "Workshop desk", Status: "Back soon" })), "a status is taken all the same");
        var name = nameless.Thread.Ask(() => nameless.Server.CurrentNick);
        Say(name.StartsWith("User ", StringComparison.Ordinal) && workshop.Wait(server => server.Chats[0].People.Any(person => person.Nick == name)), $"who has none is given one: {name}");
        var unseen = Rename(nameless, "\u200B", null);
        Say(unseen == $"Nick_Unseen({name}) {name}", $"one that does not show: {unseen}");
        Say(Rename(nameless, "Ann", null) == "done Ann" && workshop.Wait(server => server.Chats[0].People.Any(person => person.Nick == "Ann")), "a good one is taken");
    }

    private void TryGroups(Person workshop)
    {
        Make(workshop, "keepers", "", true, ["ban_users", "disconnect_users"]);
        Make(workshop, "clerk", "Clerk", false, ["list_accounts", "read_accounts", "edit_users", "create_users"]);
        using var clerk = new Person(this, "clerk", "p é", "Clerk", "clerk");
        clerk.Start();
        Say(clerk.Wait(IsReady), "connected");
        clerk.Do(server => { server.Section = Section.Administration; server.Administration.Part = AdministrationPart.Accounts; });
        clerk.Wait(server => server.Administration.Accounts.Any(account => account.Name == "desk"));
        AccountDraft? draft = null;
        string? answer = "";
        clerk.Do(server => server.Administration.Edit(server.Administration.Accounts.First(account => account.Name == "desk"), (made, _) => draft = made));
        clerk.Wait(_ => draft is not null);
        clerk.Do(_ => draft!.MainGroup = "keepers");
        clerk.Wait(_ => draft!.Choices.Any(choice => choice.IsInherited), 5);
        clerk.Do(_ => draft!.Save(problem => answer = problem ?? "done"));
        clerk.Wait(_ => answer.Length > 0);
        Say(answer == "Account_GroupAbove(keepers)", $"a group above one's own rights is refused: {answer}");
        answer = "";
        clerk.Do(_ => { draft!.MainGroup = ""; draft.Comment = "At the door"; draft.Save(problem => answer = problem ?? "done"); });
        clerk.Wait(_ => answer.Length > 0);
        Say(answer == "done", $"without it, the rest is saved: {answer}");
    }

    /// <summary>A thread and a reply from Garden Exchange, changed by The Workshop: still theirs, no longer their words.</summary>
    private void TryAltered(Person workshop, Person garden, Action<string?> refused)
    {
        const string Changed = "Linked_OwnChanged(The Workshop)";
        garden.Do(server => server.Boards.SelectedBoard = server.Boards.Boards.First(board => board.IsShared && board.Path.EndsWith("/Tools", StringComparison.Ordinal)));
        garden.Wait(server => server.Boards.Threads.Count > 0);
        garden.Do(server => server.Boards.Start("A saw", "Bow or frame?", new DraftFiles(garden.Model.Texts, garden.Thread), refused));
        Say(garden.Wait(server => server.Boards.Threads.Any(item => item.Subject == "A saw")), "a thread of one's own there");
        garden.Do(server => server.Boards.SelectedThread = server.Boards.Threads.First(item => item.Subject == "A saw"));
        garden.Wait(server => server.Boards.Posts.Count > 0);
        garden.Do(server => { server.Boards.Draft = "Frame, I think"; server.Boards.SendReply.Execute(null); });
        Say(garden.Wait(server => server.Boards.Posts.Count == 2 && server.Boards.Posts.All(post => post is { IsOwn: true, IsFromAfar: false })), "and a reply, both theirs");
        workshop.Do(server => { server.Section = Section.Boards; server.Boards.SelectedBoard = server.Boards.Boards.First(board => board.Path == "Tools"); });
        workshop.Wait(server => server.Boards.Threads.Any(item => item.Subject == "A saw"));
        workshop.Do(server => server.Boards.SelectedThread = server.Boards.Threads.First(item => item.Subject == "A saw"));
        workshop.Wait(server => server.Boards.Posts.Count == 2);
        workshop.Do(server => server.Boards.Posts[1].Edit("", "Bow, of course", refused));
        Say(garden.Wait(server => server.Boards.Posts.Count == 2 && server.Boards.Posts[1] is { Text: "Bow, of course", Author: Changed, IsOwn: true, CanEdit: true }), $"the reply was changed there: {garden.Thread.Ask(() => garden.Server.Boards.Posts[^1].Author)}");
        Say(garden.Thread.Ask(() => garden.Server.Boards.Posts[0].Author == "Lea"), "the thread was not");
        workshop.Do(server => server.Boards.Posts[0].Edit("A bow saw", "Which one?", refused));
        Say(garden.Wait(server => server.Boards.Posts[0] is { Text: "Which one?", Author: Changed } && server.Boards.SelectedThread is { Subject: "A bow saw", Author: Changed }), $"then the thread and its subject: {garden.Thread.Ask(() => $"{garden.Server.Boards.Posts[0].Author}, {garden.Server.Boards.SelectedThread?.Author}")}");
        garden.Do(server => server.Boards.Posts[1].Edit("", "Frame, as I said", refused));
        Say(garden.Wait(server => server.Boards.Posts[1] is { Text: "Frame, as I said", Author: "Lea" }), $"written again, they are their words: {garden.Thread.Ask(() => garden.Server.Boards.Posts[1].Author)}");
        garden.Do(server => server.Boards.Delete(server.Boards.SelectedThread!, refused));
        Say(workshop.Wait(server => server.Boards.Threads.All(item => item.Subject != "A bow saw")), "and theirs to delete");
    }

    /// <summary>More than the server gives at once to one person.</summary>
    private void TryManyPreviews(Person garden)
    {
        garden.Do(server => server.Files.Go(Root(server)!.Path + "/Plans/Lathes"));
        garden.Wait(server => server.Files.Entries.Any(file => file.Name == "Headstock.bin"));
        // Of one that nobody looked at yet: the server keeps the others. A window waits for one only, so the rest is asked of the library.
        List<string> codes = [];
        string? told = null;
        garden.Do(server =>
        {
            var file = server.Files.Entries.First(file => file.Name == "Headstock.bin");
            void Ask(int times) { for (var time = 0; time < times; time++) server.AskWithCode(new FilesPreviewCommand(file.Path), code => codes.Add(code ?? "shown")); }
            Ask(3);
            server.Files.Preview(file, (_, problem) => told ??= problem ?? "shown");
            Ask(36);
        });
        garden.Wait(_ => codes.Count == 39 && told is not null, 60);
        Say(codes.Contains("shown") && codes.Contains("internal_error") && codes.All(code => code is "shown" or "internal_error"), $"forty previews at once: {string.Join(", ", codes.CountBy(code => code).Select(one => $"{one.Value} {one.Key}"))}");
        Say(told is "shown" || told == $"Linked_PreviewLater({Theirs})", $"what the window says: {told}");
        System.Threading.Thread.Sleep(3_000);
        byte[]? seen = null;
        garden.Do(server => server.Files.Preview(server.Files.Entries.First(file => file.Name == "Headstock.bin"), (data, _) => seen = data));
        Say(garden.Wait(_ => seen is { Length: > 0 }), "a moment later, it is shown");
    }

    /// <summary>A shared chat goes and comes while one is connected.</summary>
    private void TryChatComesAndGoes(Person workshop, Person garden, Action<string?> refused)
    {
        void Share(bool isShared)
        {
            ShareDraft? draft = null;
            workshop.Do(server => server.Share(Bench(server)!, (found, problem) => { draft = found; refused(problem); }));
            workshop.Wait(_ => draft is not null);
            workshop.Do(_ => { draft!.Choices[0].IsChosen = isShared; draft.Save(refused); });
        }
        var session = garden.Thread.Ask(() => garden.Server.Session);
        garden.Do(server => server.SelectedChat = Bench(server));
        Share(false);
        Say(garden.Wait(server => Bench(server) is null && server.SelectedChat is { IsFromElsewhere: false }), "a chat that is no longer shared goes at once, one is back in one's own");
        Share(true);
        Say(garden.Wait(server => Bench(server) is { IsFromElsewhere: true, IsJoined: false }) && garden.Thread.Ask(() => garden.Server.IsOnline && garden.Server.Session == session), "shared again, it is back without connecting again");
        garden.Do(server => Bench(server)!.Join.Execute(null));
        Say(garden.Wait(server => Bench(server) is { IsJoined: true }), "and one enters");
    }

    /// <summary>The launcher added the threads and changed the first reply of "Which drill" while The Workshop was stopped.</summary>
    private void TryManyChanges(Person garden)
    {
        Say(garden.Wait(server => server.Boards.Threads.Count > Many, 60), $"many threads at once are all there: {garden.Thread.Ask(() => garden.Server.Boards.Threads.Count)}");
        Say(garden.Wait(server => server.Boards.Posts.Any(post => post.Text.Contains("Changed while away", StringComparison.Ordinal))), "and the thread that is open was read again");
        Say(garden.Thread.Ask(() => garden.Server.Boards.SelectedThread?.Subject.StartsWith("Which drill", StringComparison.Ordinal)) == true, "it is still the one on screen");
    }
}
