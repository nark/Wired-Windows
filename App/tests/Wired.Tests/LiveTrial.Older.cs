using Wired.Bridge;
using Wired.ViewModels;

namespace Wired.Tests;

/// <summary>"live7 host port folder specification": a server older than linked servers and reports. Nothing of them is offered, and all the rest goes on. Made for "The Workshop" of deux-serveurs.sh, with a "/Plans" folder and a "Notes.txt" in it.</summary>
internal sealed partial class LiveTrial
{
    public int RunOlder()
    {
        Directory.CreateDirectory(folder);
        using var boss = new Person(this, "admin", "demo", "Paul", "boss");
        using var guest = new Person(this, "guest", "", "Ann", "guest");
        List<string> wrong = [];
        void Refused(string? problem) { if (problem is not null) lock (wrong) wrong.Add(problem); }
        foreach (var person in new[] { boss, guest }) { person.Start(); Say(person.Wait(IsReady) && person.Wait(server => server.Boards.Boards.Count > 0), "connected, with its boards"); }
        Say(boss.Thread.Ask(() => !boss.Server.KnowsLinks && !boss.Server.KnowsReports), "it knows neither linked servers nor reports");

        // Linked servers and sharing
        Say(boss.Thread.Ask(() => !boss.Server.Administration.Links.IsAllowed && !boss.Server.Administration.Parts.Contains(AdministrationPart.Links)), $"the administration has no such part: {boss.Thread.Ask(() => string.Join(" ", boss.Server.Administration.Parts))}");
        Say(boss.Thread.Ask(() => boss.Server.Boards.Boards.All(board => !boss.Server.Boards.CanShare(board) && !board.IsShared) && boss.Server.Chats.All(chat => chat is { CanShare: false, HasSource: false, IsFromElsewhere: false })), "neither a board nor a chat can be shared");
        boss.Do(server => server.Section = Section.Files);
        Say(boss.Wait(server => server.Files.Entries.Any(file => file.Name == "Plans")) && boss.Thread.Ask(() => boss.Server.Files.Entries.All(file => file is { HasMark: false, IsFromElsewhere: false } && !boss.Server.Files.CanShare(file))), "nor a folder");
        AcceptDraft? asked = null;
        boss.Do(_ => boss.Model.InvitationAsked += draft => asked = draft);
        boss.Do(_ => boss.Model.FollowInvitation("wired3://garden.example/?invite=WIRED1ABC"));
        Say(asked is null && boss.Thread.Ask(() => boss.Model.Errors.Shown.Count == 1), "an invitation opens nothing, and why is said");

        // Reports
        guest.Do(server => server.Boards.SelectedBoard = server.Boards.Boards.First(board => board.Path == "Tools"));
        guest.Wait(server => server.Boards.Threads.Count > 0);
        guest.Do(server => server.Boards.SelectedThread = server.Boards.Threads.First(thread => thread.Subject.StartsWith("Which drill", StringComparison.Ordinal)));
        Say(guest.Wait(server => server.Boards.Posts.Count == 2 && server.Boards.Posts.All(post => !post.IsFromAfar)), $"a thread is read: {guest.Thread.Ask(() => string.Join(", ", guest.Server.Boards.Posts.Select(post => post.Author)))}");
        var report = guest.Thread.Ask(() => new ReportDraft(guest.Server, guest.Server.About(guest.Server.Boards.SelectedThread!)!) { Reason = ReportReason.Spam });
        Say(report is { IsReceived: false, CanSend: false } && report.Copied.Length > 0, $"a report is not sent, but can be copied: {report.Explanation}");
        guest.Do(server => server.Hide(new("Paul")));
        Say(guest.Thread.Ask(() => guest.Server.Boards.Threads.All(thread => thread.Nick != "Paul")), "someone is hidden all the same");
        guest.Do(server => server.ShowAgain(new("Paul")));

        // The rest goes on
        string Rename(Person person, string? nick, string? status)
        {
            var answer = "";
            person.Do(server => server.Rename(nick, status, problem => answer = problem ?? "done"));
            person.Wait(_ => answer.Length > 0);
            return answer;
        }
        Say(Rename(guest, "Lea", null) == "done" && guest.Wait(server => server.CurrentNick == "Lea") && boss.Wait(server => server.Chats[0].People.Any(one => one.Nick == "Lea")), "a nickname is changed");
        Say(Rename(guest, null, "Back soon") == "done" && boss.Wait(server => server.Chats[0].People.Any(one => one is { Nick: "Lea", Status: "Back soon" })), "and a status");
        Say(guest.Thread.Ask(() => guest.Server.Chats[0].Transcript.Lines.All(line => !line.Text.StartsWith("Nick_", StringComparison.Ordinal))), "nothing is said of the nickname");
        boss.Do(server => { server.Chats[0].Draft = "@Lea hello é"; server.Chats[0].Send.Execute(null); });
        Say(guest.Wait(server => server.Chats[0].Transcript.Lines.Any(line => line is { Text: "@Lea hello é", Nick: "Paul" })), "the chat");
        boss.Do(server => { server.Section = Section.Boards; server.Boards.SelectedBoard = server.Boards.Boards.First(board => board.Path == "Tools"); });
        boss.Wait(server => server.Boards.Threads.Count > 0);
        boss.Do(server => server.Boards.Start("A saw", "Bow or frame?", new DraftFiles(boss.Model.Texts, boss.Thread), Refused));
        Say(guest.Wait(server => server.Boards.Threads.Any(thread => thread.Subject == "A saw")), "a new thread is there at once");
        boss.Do(server => server.CreatePublic("Workbench", Refused));
        Say(guest.Wait(server => Bench(server) is { IsFromElsewhere: false }), "a new public chat");
        boss.Do(server => { server.Section = Section.Files; server.Files.Go("/Plans"); });
        boss.Wait(server => server.Files.Entries.Any(file => file.Name == "Notes.txt"));
        byte[]? seen = null;
        boss.Do(server => server.Files.Preview(server.Files.Entries.First(file => file.Name == "Notes.txt"), (data, problem) => { seen = data; Refused(problem); }));
        Say(boss.Wait(_ => seen is { Length: > 0 }), "a file is looked at");
        Make(boss, "zoe", "Zoé", false, ["set_topic"]);
        foreach (var part in boss.Thread.Ask(() => boss.Server.Administration.Parts.ToList()))
        {
            boss.Do(server => { server.Section = Section.Administration; server.Administration.Part = part; });
            Say(boss.Wait(server => server.Administration.Shelf is { IsLoaded: true, Problem: null }, 10), $"the administration: {part}");
        }
        foreach (var person in new[] { boss, guest })
        {
            Say(person.Thread.Error is null, $"no trouble in the interface {person.Thread.Error}");
            lock (person.Failed) Say(person.Failed.Count == 0, $"no failure of the library {string.Join("; ", person.Failed)}");
            Say(person.Thread.Ask(() => person.Model.Errors.Shown.Count == (person == boss ? 1 : 0) && person.Server.IsOnline), "no other error is shown");
        }
        lock (wrong) Say(wrong.Count == 0, $"nothing was refused {string.Join("; ", wrong)}");
        return faults;
    }
}
