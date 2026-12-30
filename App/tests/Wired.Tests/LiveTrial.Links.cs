using Wired.Bridge;
using Wired.ViewModels;

namespace Wired.Tests;

/// <summary>
/// "live6 host port other-port folder specification": two real servers are linked, a board is shared, read, cut, hidden and unlinked.
/// Made for deux-serveurs.sh: "The Workshop" at the first port, "Garden Exchange" at the other, both new.
/// Between "@@ stop workshop" and "@@ start workshop", the launcher adds 230 threads to "Tools" and writes "Changed while away" in the reply of "Which drill for oak?".
/// </summary>
internal sealed partial class LiveTrial
{
    public int RunLinks(uint otherPort)
    {
        Directory.CreateDirectory(folder);
        var other = new LiveTrial(host, otherPort, folder, specification);
        using var workshop = new Person(this, "admin", "demo", "Paul", "workshop");
        using var garden = new Person(other, "admin", "demo", "Lea", "garden");
        using var guest = new Person(other, "guest", "", "Guest", "guest");
        List<string> news = [], wrong = [];
        void Refused(string? problem) { if (problem is not null) lock (wrong) wrong.Add(problem); }
        foreach (var person in new[] { workshop, garden, guest })
        {
            person.Start();
            Say(person.Wait(server => server.IsOnline && server.Boards.Boards.Count > 0), $"connected: {person.Thread.Ask(() => person.Server.ServerName)}, {person.Thread.Ask(() => person.Server.Boards.Boards.Count)} boards");
        }
        workshop.Thread.Do(() => workshop.Model.Announced += (text, _) => { lock (news) news.Add(text); });
        static LinkedServersModel Links(ServerModel server) => server.Administration.Links;
        Say(workshop.Wait(server => Links(server).IsAllowed) && !guest.Thread.Ask(() => Links(guest.Server).IsAllowed), "the administrator has the linked servers, the guest has not");
        Say(!workshop.Thread.Ask(() => workshop.Server.Boards.CanShare(workshop.Server.Boards.Boards.First(board => board.Path == "Tools"))), "without a link, nothing to share with");

        TryNames(workshop);
        TryGroups(workshop);

        // An invitation, cancelled, then one that serves
        InviteDraft Invite(string address)
        {
            var made = workshop.Thread.Ask(() => Links(workshop.Server).NewInvitation());
            workshop.Do(_ => { made.Address = address; made.Make(); });
            Say(workshop.Wait(_ => made.IsMade || made.Problem is not null) && made.IsMade, $"an invitation: code of {made.Code.Length} letters, link of {made.Link.Length} {made.Problem}");
            return made;
        }
        AcceptDraft Accept(string text, bool isDone, string what)
        {
            var read = garden.Thread.Ask(() => Links(garden.Server).NewAcceptance());
            garden.Do(_ => { read.Text = text; read.Address = $"127.0.0.1:{otherPort}"; });
            Say(garden.Thread.Ask(() => read is { ShowsWho: true, CanAccept: true, Name: "The Workshop" }) && read.PostQuantumFingerprint.Length > 0, $"the invitation is read: {read.Name}, {read.Place}");
            garden.Do(_ => read.Accept());
            Say(garden.Wait(_ => read.IsDone || read.Problem is not null, 200) && read.IsDone == isDone, $"{what}: {(read.IsDone ? "linked" : read.Problem)}");
            return read;
        }
        var cancelled = Invite($"127.0.0.1:{port}");
        Say(cancelled.HasWarning, "a local address is told");
        Say(workshop.Wait(server => Links(server).Invitations.Count == 1), "it waits in the list");
        workshop.Do(server => Links(server).Cancel(Links(server).Invitations[0], Refused));
        Say(workshop.Wait(server => Links(server).Invitations.Count == 0), "it is cancelled");
        Accept(cancelled.Code, false, "a cancelled invitation");
        var own = workshop.Thread.Ask(() => Links(workshop.Server).NewAcceptance());
        workshop.Do(_ => own.Text = cancelled.Code);
        Say(own.TextProblem is not null && !own.ShowsWho, $"its own invitation is refused: {own.TextProblem}");

        var good = Invite($"127.0.0.1:{port}");
        AcceptDraft? asked = null;
        garden.Thread.Do(() => garden.Model.InvitationAsked += draft => asked = draft);
        Say(garden.Thread.Ask(() => garden.Model.FollowInvitation(good.Link)) && garden.Wait(_ => asked is not null), "the link is taken for an invitation");
        if (asked is { } clicked)
        {
            Say(clicked is { IsFromLink: true, HasChoice: false, ShowsWho: true }, "it is read at once, with nothing to choose");
            garden.Do(_ => clicked.Closed());
        }
        Accept(good.Code, true, "accepted");
        Accept(good.Code, false, "the same once more");
        Say(workshop.Wait(server => Links(server).All is [{ IsLinked: true, Name: "Garden Exchange" }]), "the inviter sees the link");
        Say(workshop.Wait(_ => { lock (news) return news.Count == 1; }), $"and is told once: {string.Join(" | ", news)}");
        Say(garden.Wait(server => Links(server).All is [{ IsLinked: true }]), "so does the other");

        // Shared, private inside staying out
        ShareDraft? draft = null;
        ShareDraft? Ask(string path)
        {
            draft = null;
            workshop.Do(server => server.Boards.Share(server.Boards.Boards.First(board => board.Path == path), (found, problem) => { draft = found; Refused(problem); }));
            workshop.Wait(_ => draft is not null);
            return draft;
        }
        if (Ask("Tools") is not { } sharing) { Say(false, "what is shared is read"); return faults; }
        Say(sharing is { HasWriting: true, LetsWrite: true }, "their users can write, unless one says no");
        workshop.Do(_ => sharing.Choices[0].IsChosen = true);
        Say(sharing is { CanSave: true, HasApart: true }, $"to share: {sharing.Consequence} {sharing.ApartText}");
        workshop.Do(_ => sharing.Save(Refused));
        bool Has(ServerModel server, string end) => server.Boards.Boards.Any(board => board.IsShared && board.Path.EndsWith(end, StringComparison.Ordinal));
        Say(garden.Wait(server => Has(server, "/Tools/Lathes")), "the boards arrive on the other server");
        Say(guest.Wait(server => Has(server, "/Tools/Lathes")), "and for a guest there");
        Say(!garden.Thread.Ask(() => garden.Server.Boards.Boards.Any(board => board.Path.Contains("Staff", StringComparison.Ordinal))), "the private one does not");
        Say(garden.Thread.Ask(() => garden.Server.Boards.Boards[^1].IsShared && !garden.Server.Boards.Boards[0].IsShared), "they come last");
        Say(workshop.Wait(server => Links(server).All[0].SharedText.Contains("Tools", StringComparison.Ordinal)), $"the list says it: {workshop.Thread.Ask(() => Links(workshop.Server).All[0].SharedText)}");

        // Read
        ThreadModel? Open(Person reader, string board, string subject)
        {
            reader.Do(server => server.Boards.SelectedBoard = server.Boards.Boards.FirstOrDefault(one => one.Path.EndsWith(board, StringComparison.Ordinal)));
            reader.Wait(server => server.Boards.Threads.Any(thread => thread.Subject.Contains(subject, StringComparison.Ordinal)));
            reader.Do(server => server.Boards.SelectedThread = server.Boards.Threads.FirstOrDefault(thread => thread.Subject.Contains(subject, StringComparison.Ordinal)));
            reader.Wait(server => server.Boards.Posts.Count > 1, 10);
            return reader.Thread.Ask(() => reader.Server.Boards.SelectedThread);
        }
        foreach (var reader in new[] { garden, guest })
        {
            var thread = Open(reader, "/Tools", "Which drill");
            Say(reader.Thread.Ask(() => reader.Server.Boards.Posts.Count) == 2 && thread?.Author == "Paul · The Workshop", $"a thread is read: {thread?.Author}, {reader.Thread.Ask(() => string.Join(" / ", reader.Server.Boards.Posts.Select(post => post.Author)))}");
            // Several people share the account of the guests: the other server would not know who writes.
            var writes = reader == garden;
            Say(reader.Thread.Ask(() => reader.Server.Boards is { HasSource: true, CanAttach: false } boards && boards.IsReadOnlyHere != writes && boards.HasComposer == writes && boards.CanReply == writes && boards.Posts.All(post => !post.CanDelete)), $"{(writes ? "one can write" : "it is read only")}: {reader.Thread.Ask(() => reader.Server.Boards.SourceText)}");
        }
        Open(garden, "/Lathes", "Bench lathe");
        Say(garden.Thread.Ask(() => garden.Server.Boards.Posts.Any(post => post.Text.Contains("dimensions.txt", StringComparison.Ordinal))), "an attachment is there by its name");

        // What is written there comes here, and counts as unread
        guest.Do(server => server.Boards.SelectedBoard = server.Boards.Boards.First(board => !board.IsShared));
        guest.Do(server => server.Boards.MarkAllRead());
        Say(guest.Wait(server => server.Boards.Unread == 0), "all is read, the threads of the other server too");
        var unread = guest.Thread.Ask(() => guest.Server.Boards.Unread);
        workshop.Do(server => server.Boards.SelectedBoard = server.Boards.Boards.First(board => board.Path == "Tools"));
        Open(workshop, "Tools", "Which drill");
        workshop.Do(server => { server.Boards.Draft = "A new answer é"; server.Boards.SendReply.Execute(null); });
        Say(guest.Wait(server => server.Boards.Unread > unread), $"a new answer counts as unread, {unread} before");
        Open(garden, "/Tools", "Which drill");
        Say(garden.Wait(server => server.Boards.Posts.Any(post => post.Text.Contains("A new answer é", StringComparison.Ordinal))), "and it is read, with its accent");

        // Who else reads it, said to who writes; each server has its section
        Say(workshop.Wait(server => server.Boards.HasReplyNotice), $"who answers knows who reads: {workshop.Thread.Ask(() => $"{workshop.Server.Boards.SourceText} / {workshop.Server.Boards.ReplyNotice}")}");
        Say(!guest.Thread.Ask(() => guest.Server.Boards.HasReplyNotice), "nothing to say where one only reads");

        // Written there
        List<PublishQuestion> questions = [];
        garden.Do(server => server.Boards.PublishAsked += questions.Add);
        void Send(string text) { garden.Do(server => { server.Boards.Draft = text; server.Boards.SendReply.Execute(null); }); }
        bool Reads(Person person, string text) => person.Wait(server => server.Boards.Posts.Any(post => post.Text.Contains(text, StringComparison.Ordinal)));
        PostModel Written(Person person, string text) => person.Thread.Ask(() => person.Server.Boards.Posts.First(post => post.Text.Contains(text, StringComparison.Ordinal)));
        Open(garden, "/Tools", "Which drill");
        Open(workshop, "Tools", "Which drill");
        Send("From the garden é");
        Say(garden.Thread.Ask(() => questions.Count == 1 && garden.Server.Boards is { IsSending: false, Draft: "From the garden é" }), $"the first time, one is asked: {questions.FirstOrDefault()?.Title} {questions.FirstOrDefault()?.Text}");
        garden.Do(_ => questions[0].Accept());
        Say(garden.Thread.Ask(() => garden.Server.Boards is { IsSending: true } boards && !boards.SendReply.CanExecute(null)), "it is said to be on its way");
        Say(garden.Wait(server => server.Boards is { IsSending: false, Draft: "", HasReplyProblem: false }), "sent");
        Say(Reads(garden, "From the garden é") && Reads(workshop, "From the garden é"), "read on both");
        Say(Written(workshop, "From the garden é") is { Author: "Lea · Garden Exchange" } theirs && workshop.Thread.Ask(() => theirs is { CanEdit: true, CanDelete: true }), $"signed, and theirs to moderate: {Written(workshop, "From the garden é").Author}");
        { var its = Written(garden, "From the garden é"); garden.Do(_ => its.Edit("", "Changed from the garden", Refused)); }
        Say(Reads(garden, "Changed from the garden") && Reads(workshop, "Changed from the garden"), "changed by who wrote it");
        { var its = Written(workshop, "Changed from the garden"); workshop.Do(_ => its.Edit("", "Moderated here", Refused)); }
        Say(Reads(workshop, "Moderated here") && Reads(garden, "Moderated here"), "then by who moderates");
        garden.Do(server => server.Boards.Posts[0].Reactions.Toggle("👍"));
        Say(garden.Wait(server => server.Boards.Posts[0].Reactions.All.Any(one => one.IsOwn)) && workshop.Wait(server => server.Boards.Posts[0].Reactions.HasAny), "a reaction goes too");
        { var its = Written(garden, "Moderated here"); garden.Do(_ => its.Delete(Refused)); }
        Say(workshop.Wait(server => server.Boards.Posts.All(post => !post.Text.Contains("Moderated here", StringComparison.Ordinal))), "deleted by who wrote it");

        List<string> ownThreads = [];
        garden.Do(server => server.Boards.OwnThreadShown += item => ownThreads.Add(item.Subject));
        garden.Do(server => server.Boards.Start("A vice from the garden", "Large?", new DraftFiles(garden.Model.Texts, garden.Thread), Refused));
        Say(garden.Wait(_ => ownThreads.Count == 1) && ownThreads[0] == "A vice from the garden", $"a new thread is shown: {string.Join(", ", ownThreads)}");
        Say(workshop.Wait(server => server.Boards.Threads.Any(item => item is { Subject: "A vice from the garden", Author: "Lea · Garden Exchange" })), "and is there");
        garden.Do(server => server.Boards.Delete(server.Boards.Threads.First(item => item.Subject == "A vice from the garden"), Refused));
        Say(workshop.Wait(server => server.Boards.Threads.All(item => item.Subject != "A vice from the garden")), "until it is deleted");

        // No longer, then again
        Open(garden, "/Tools", "Which drill");
        garden.Do(server => server.Boards.Draft = "Begun");
        void Allow(bool isAllowed) { if (Ask("Tools") is { } again) workshop.Do(_ => { again.LetsWrite = isAllowed; again.Save(Refused); }); }
        Allow(false);
        Say(garden.Wait(server => server.Boards is { CanReply: false, HasComposer: true, Draft: "Begun" }), $"no longer allowed, what was begun stays: {garden.Thread.Ask(() => garden.Server.Boards.ReplyNotice)}");
        Allow(true);
        Say(garden.Wait(server => server.Boards is { CanReply: true, Draft: "Begun" }), "allowed again");
        Say(questions.Count == 1, "one was asked once");
        guest.Do(server => server.Boards.Fold(server.Boards.Boards.First(board => board.IsShareRoot), true));
        Say(guest.Thread.Ask(() => guest.Server.Boards.Listed.Count(board => board.IsShared) == 1 && guest.Server.Boards.Listed[^1].IsFolded), "a section folds");
        guest.Do(server => server.Boards.Fold(server.Boards.Boards.First(board => board.IsShareRoot), false));

        // Hidden for one alone, and shown again
        var paul = new Concerned("Paul", "The Workshop");
        Open(guest, "/Tools", "Which drill");
        var seen = guest.Thread.Ask(() => guest.Server.Boards.Posts.Count);
        guest.Do(server => server.Hide(paul));
        Say(guest.Thread.Ask(() => guest.Server.Boards.Threads.All(thread => thread.Nick != "Paul") && guest.Server.Boards.SelectedThread is null), "the threads of a hidden person go");
        Say(garden.Thread.Ask(() => garden.Server.Boards.Threads.Any(thread => thread.Nick == "Paul")), "for nobody else");
        var listed = guest.Thread.Ask(() => string.Join(", ", guest.Model.Hidden.SelectMany(group => group.People.Select(row => $"{group.Name}: {row.Name}"))));
        Say(listed.Length > 0, $"the settings have them: {listed}");
        guest.Do(_ => guest.Model.Hidden[0].People[0].Show());
        Open(guest, "/Tools", "Which drill");
        Say(guest.Thread.Ask(() => guest.Server.Boards.Posts.Count) == seen, $"shown again, with {seen} posts");
        guest.Do(server => server.Hide(new("Lea")));
        garden.Do(server => { server.Chats[0].Draft = "Said to nobody"; server.Chats[0].Send.Execute(null); });
        garden.Wait(server => server.Chats[0].Transcript.Lines.Any(line => line.Text == "Said to nobody"));
        guest.Wait(server => server.Chats[0].Transcript.PutAside.Any(said => said.Text == "Said to nobody"));
        Say(guest.Thread.Ask(() => guest.Server.Chats[0].Transcript.Lines.All(line => line.Text != "Said to nobody") && guest.Server.Chats[0].People.Any(person => person is { Nick: "Lea", IsHidden: true })), "in the chat, they are there and what they say is not");
        guest.Do(server => server.ShowAgain(new("Lea")));
        Say(guest.Thread.Ask(() => guest.Server.Chats[0].Transcript.Lines.Any(line => line.Text == "Said to nobody")), "and it is back");

        // Reported to those who look after this server
        string? answer = "";
        var report = guest.Thread.Ask(() => new ReportDraft(guest.Server, guest.Server.About(guest.Server.Boards.SelectedThread!)!) { Reason = ReportReason.Spam, Comment = "An essay é", AlsoHides = false });
        Say(report is { IsReceived: true, HasQuote: true } && report.Person.Origin == "The Workshop", $"a report is ready: {report.Title}");
        guest.Do(_ => report.Send(problem => answer = problem ?? "sent"));
        guest.Wait(_ => answer.Length > 0);
        Say(answer == "sent", $"it goes: {answer}");
        Say(garden.Wait(server => server.Messages.All.Any(talk => talk.Transcript.Lines.Any(line => line.Text.Contains("An essay é", StringComparison.Ordinal)))), "and the administrator has it as a private message");

        TryChats(workshop, garden, guest, Refused);
        TryChatComesAndGoes(workshop, garden, Refused);
        TryFolders(workshop, garden, guest, Refused);
        TryManyPreviews(garden);
        TryAltered(workshop, garden, Refused);

        // Cut, and back
        Open(garden, "/Tools", "Which drill");
        FetchLarge(garden);
        Console.WriteLine("@@ stop workshop");
        Say(garden.Wait(server => Links(server).All[0].IsApart && server.Boards.Boards.Where(board => board.IsShared).All(board => board.IsAway), 90), $"the other server stops: {garden.Thread.Ask(() => $"{Links(garden.Server).All[0].StateText}; {garden.Server.Boards.SourceText}")}");
        Say(garden.Thread.Ask(() => garden.Server.Boards.Posts.Count > 0), "what was open is still there");
        TryChatsAway(garden);
        TryFoldersAway(garden);
        Send("Written while away");
        Say(garden.Wait(server => server.Boards is { IsSending: false, HasReplyProblem: true, Draft: "Written while away" }, 30), $"what is written is kept: {garden.Thread.Ask(() => garden.Server.Boards.ReplyProblem)}");
        Console.WriteLine("@@ start workshop");
        Say(garden.Wait(server => Links(server).All[0].IsLinked && server.Boards.Boards.Where(board => board.IsShared).All(board => !board.IsAway), 330), "it comes back by itself");
        Say(garden.Wait(server => Has(server, "/Tools/Lathes")), "with its boards");
        TryManyChanges(garden);
        TryChatsBack(workshop, garden);
        TryFoldersBack(workshop, garden, Refused);
        garden.Do(server => server.Boards.SendReply.Execute(null));
        Say(Reads(garden, "Written while away") && garden.Thread.Ask(() => garden.Server.Boards.Draft.Length == 0), "and it goes");
        Say(workshop.Wait(server => server.IsOnline && Links(server).All is [{ IsLinked: true }], 90), "the inviter is connected again");
        lock (news) Say(news.Count == 1, "and is told nothing more");

        // The other way: shown at once too, then hidden and offered
        ShareDraft? back = null;
        garden.Do(server => server.Boards.Share(server.Boards.Boards.First(board => board.Path == "Seeds"), (found, problem) => { back = found; Refused(problem); }));
        garden.Wait(_ => back is not null);
        garden.Do(_ => { back!.Choices[0].IsChosen = true; back.Save(Refused); });
        Say(workshop.Wait(server => Has(server, "/Seeds") && Links(server).Offers.Count == 0), "shown at once");
        workshop.Do(server => Links(server).Hide(Links(server).All[0], Refused));
        Say(workshop.Wait(server => Links(server).Offers.Count == 1 && !Has(server, "/Seeds")), $"hidden, and offered: {workshop.Thread.Ask(() => Links(workshop.Server).Offers.FirstOrDefault()?.OfferText)}");
        workshop.Do(server => { if (Links(server).Offers.FirstOrDefault() is { } offer) Links(server).Show(offer, Refused); });
        Say(workshop.Wait(server => Has(server, "/Seeds") && Links(server).Offers.Count == 0), "shown");

        // Renamed, hidden, shown again
        garden.Do(server => server.Boards.Rename(server.Boards.Boards.First(board => board.IsShareRoot), "The neighbours", Refused));
        Say(guest.Wait(server => server.Boards.Boards.Any(board => board is { IsShareRoot: true, Name: "The neighbours" }) && Has(server, "neighbours/Tools/Lathes")), "renamed for all");
        garden.Do(server => server.Boards.Delete(server.Boards.Boards.First(board => board.IsShareRoot), Refused));
        Say(guest.Wait(server => !server.Boards.Boards.Any(board => board.IsShared)), "hidden");
        Say(garden.Wait(server => Links(server).Offers.Count == 1), "and offered again");
        garden.Do(server => Links(server).Show(Links(server).Offers[0], Refused));
        Say(guest.Wait(server => Has(server, "/Tools/Lathes")), $"shown again: {guest.Thread.Ask(() => string.Join(", ", guest.Server.Boards.Boards.Select(board => board.Path)))}");

        // No longer shared, then unlinked
        if (Ask("Tools") is { } ending)
        {
            Say(ending.Choices[0].IsChosen, "what is shared is ticked");
            workshop.Do(_ => { ending.Choices[0].IsChosen = false; ending.Save(Refused); });
            Say(guest.Wait(server => !server.Boards.Boards.Any(board => board.IsShared && !board.IsShareRoot)), "no longer shared, no longer there");
        }
        workshop.Do(server => Links(server).Unlink(Links(server).All[0], Refused));
        Say(workshop.Wait(server => Links(server).All.Count == 0 && !server.Boards.Boards.Any(board => board.IsShared)), "unlinked here");
        Say(garden.Wait(server => Links(server).All is [{ IsLinked: false }] or [], 60), $"and there: {garden.Thread.Ask(() => string.Join(", ", Links(garden.Server).All.Select(link => $"{link.StateText}, {link.Advice}")))}");
        foreach (var person in new[] { workshop, garden })
        {
            person.Do(server => { server.Section = Section.Administration; server.Administration.Part = AdministrationPart.Acts; });
            person.Wait(server => server.Administration.History.Shown.Any(act => act.Text.Contains("Linked", StringComparison.Ordinal) || act.Text.Contains("federation", StringComparison.Ordinal)), 10);
            foreach (var line in person.Thread.Ask(() => person.Server.Administration.History.Shown.Select(act => $"       log: {act.Who}, {act.Text}").ToList())) Console.WriteLine(line);
        }
        foreach (var person in new[] { workshop, garden, guest })
        {
            Say(person.Thread.Error is null, $"no trouble in the interface {person.Thread.Error}");
            lock (person.Failed) Say(person.Failed.Count == 0, $"no failure of the library {string.Join("; ", person.Failed)}");
        }
        lock (wrong) Say(wrong.Count == 0, $"nothing was refused {string.Join("; ", wrong)}");
        return faults;
    }
}
