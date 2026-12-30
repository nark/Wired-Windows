using Wired.Bridge;
using Wired.ViewModels;

namespace Wired.Tests;

/// <summary>The part of "live6" about the public chats: one of The Workshop, "Workbench", is shared with Garden Exchange.</summary>
internal sealed partial class LiveTrial
{
    private static ChatModel? Bench(ServerModel server) => server.Chats.FirstOrDefault(chat => chat.Name == "Workbench");
    private static bool Hears(ChatModel? chat, string who, string text) => chat?.Transcript.Lines.Any(line => line.Said is { } said && said.Name == who && said.Text.Contains(text, StringComparison.Ordinal)) == true;

    private void Tell(Person person, string text) => person.Do(server => { var chat = Bench(server)!; chat.Draft = text; chat.Send.Execute(null); });

    private void TryChats(Person workshop, Person garden, Person guest, Action<string?> refused)
    {
        workshop.Do(server => server.CreatePublic("Workbench", refused));
        Say(workshop.Wait(server => Bench(server) is not null), "a public chat is made");
        workshop.Do(server => Bench(server)!.Join.Execute(null));
        Say(workshop.Wait(server => Bench(server) is { IsJoined: true, CanShare: true, SourceText: null }), "it can be shared");
        ShareDraft? draft = null;
        workshop.Do(server => server.Share(Bench(server)!, (found, problem) => { draft = found; refused(problem); }));
        Say(workshop.Wait(_ => draft is not null) && draft is { HasWriting: true, LetsWrite: true, HasPrivate: false }, $"the window: {draft?.Title}");
        if (draft is null) return;
        workshop.Do(_ => { draft.Choices[0].IsChosen = true; draft.Save(refused); });
        Say(garden.Wait(server => Bench(server) is { IsFromElsewhere: true }) && guest.Wait(server => Bench(server) is not null), "it arrives on the other server");
        Say(garden.Thread.Ask(() => garden.Server.ListedChats is [.., ChatSection { CanHide: true }, ChatModel] && guest.Server.ListedChats is [.., ChatSection { CanHide: false }, ChatModel]), "after the others, under the name of its server");
        Say(workshop.Wait(server => Bench(server)!.HasSource), $"who shares it is told: {workshop.Thread.Ask(() => Bench(workshop.Server)!.SourceText)}");

        foreach (var person in new[] { garden, guest })
        {
            person.Do(server => Bench(server)!.Join.Execute(null));
            Say(person.Wait(server => Bench(server) is { IsJoined: true, CanWrite: true } chat && chat.People.Any(one => one.Name == "Paul · The Workshop")), $"entered: {person.Thread.Ask(() => string.Join(", ", Bench(person.Server)!.People.Select(one => one.Name)))}");
        }
        Say(garden.Thread.Ask(() => Bench(garden.Server) is { CanAttach: false, CanSetTopic: false, CanDelete: false } chat && chat.People[0].Origin is null && chat.People[^1].Origin is not null
            && chat.People.First(one => one.IsFromElsewhere) is { CanBeWritten: false, CanBeInvited: false, CanBeDisconnected: false, CanBeBanned: false } away && !away.CanBeKicked(chat)), $"what is of the other server is theirs: {garden.Thread.Ask(() => Bench(garden.Server)!.SourceText)}");
        Say(workshop.Wait(server => Bench(server)!.People.Count(one => one.Origin == "Garden Exchange") == 2), $"and there: {workshop.Thread.Ask(() => string.Join(", ", Bench(workshop.Server)!.People.Select(one => one.Name)))}");

        Tell(garden, "Hello from the garden é");
        Say(workshop.Wait(server => Hears(Bench(server), "Lea · Garden Exchange", "Hello from the garden é")) && guest.Wait(server => Hears(Bench(server), "Lea", "Hello from the garden é")), "said there, read here and there, signed");
        Tell(workshop, "@Lea hello from the workshop");
        Say(garden.Wait(server => Hears(Bench(server), "Paul · The Workshop", "hello from the workshop")) && guest.Wait(server => Hears(Bench(server), "Paul · The Workshop", "hello from the workshop")), "and back");
        Tell(guest, "A guest speaks");
        Say(workshop.Wait(server => Hears(Bench(server), "Guest · Garden Exchange", "A guest speaks")), "a guest can speak too");
        Tell(garden, "/me waves");
        Say(workshop.Wait(server => Bench(server)!.Transcript.Lines.Any(line => line.Said is { IsAction: true, Name: "Lea · Garden Exchange" })), "an action goes too");
        garden.Do(server => Bench(server)!.Draft = new string('é', 20_000));
        garden.Do(server => Bench(server)!.Send.Execute(null));
        Say(garden.Thread.Ask(() => Bench(garden.Server)!.Draft.Length == 20_000), "a text that is too long is kept");
        garden.Do(server => Bench(server)!.Draft = "");
        workshop.Do(server => Bench(server)!.Draft = new string('é', 20_000));
        Say(workshop.Thread.Ask(() => Bench(workshop.Server)!.Notice is not null), $"where it is shared, one knows: {workshop.Thread.Ask(() => Bench(workshop.Server)!.Notice)}");
        workshop.Do(server => Bench(server)!.Draft = "");

        workshop.Do(server => Bench(server)!.SetTopic("Tools and wood", refused));
        Say(garden.Wait(server => Bench(server)!.TopicBy.Contains("The Workshop", StringComparison.Ordinal)), $"the topic: {garden.Thread.Ask(() => $"{Bench(garden.Server)!.Topic}, {Bench(garden.Server)!.TopicBy}")}");

        PersonCard? card = null;
        workshop.Do(server => server.AskAbout(Bench(server)!.People.First(one => one.Nick == "Lea"), found => card = found));
        Say(workshop.Wait(_ => card is not null) && card!.Lines.All(line => line.Value.Length > 0) && card.Lines.Any(line => line.Value.Contains("Garden Exchange", StringComparison.Ordinal)), $"about them: {string.Join("; ", card?.Lines.Select(line => $"{line.Key} {line.Value}") ?? [])}");

        // Hidden for one alone
        var paul = new Concerned("Paul", "The Workshop");
        guest.Do(server => server.Hide(paul));
        Say(guest.Thread.Ask(() => !Hears(Bench(guest.Server), "Paul · The Workshop", "hello from the workshop") && Bench(guest.Server)!.People.First(one => one.Nick == "Paul").IsHidden), "hidden, they are read no more");
        guest.Do(server => server.ShowAgain(paul));
        Say(guest.Thread.Ask(() => Hears(Bench(guest.Server), "Paul · The Workshop", "hello from the workshop")), "and shown again");

        // Put out, then not let in
        workshop.Do(server => { var chat = Bench(server)!; new ModerationAct(server, chat.People.First(one => one.Nick == "Lea"), chat, ModerationKind.Kick).Do("", new BanEnd(default), refused); });
        Say(garden.Wait(server => Bench(server) is { IsJoined: false }) && guest.Thread.Ask(() => Bench(guest.Server)!.IsJoined), $"put out, alone: {garden.Thread.Ask(() => Bench(garden.Server)!.Standing)}");
        garden.Do(server => Bench(server)!.Join.Execute(null));
        Say(garden.Wait(server => Bench(server) is { IsJoined: true }), "and may come back");
        workshop.Wait(server => Bench(server)!.People.Any(one => one.Nick == "Guest"));
    }

    private void TryChatsAway(Person garden)
    {
        garden.Do(server => Bench(server)!.Draft = "Begun in the chat");
        Say(garden.Wait(server => Bench(server) is { IsAway: true, IsJoined: true, CanWrite: false, Draft: "Begun in the chat" } chat && chat.People.All(one => !one.IsFromElsewhere)), $"the chat waits, what was begun stays: {garden.Thread.Ask(() => Bench(garden.Server)!.Standing)}");
    }

    private void TryChatsBack(Person workshop, Person garden)
    {
        Say(garden.Wait(server => Bench(server) is { IsAway: false, CanWrite: true, Draft: "Begun in the chat" }), "the chat too, with what was begun");
        Say(workshop.Wait(server => server.IsOnline && Bench(server) is not null, 90), "who shares it is back");
        if (!workshop.Thread.Ask(() => Bench(workshop.Server)!.IsJoined)) workshop.Do(server => Bench(server)!.Join.Execute(null));
        Say(workshop.Wait(server => Bench(server) is { IsJoined: true } chat && chat.People.Any(one => one.Nick == "Lea")), "and finds them there");
        garden.Do(server => Bench(server)!.Send.Execute(null));
        Say(workshop.Wait(server => Hears(Bench(server), "Lea · Garden Exchange", "Begun in the chat")), "and it goes");
    }
}
