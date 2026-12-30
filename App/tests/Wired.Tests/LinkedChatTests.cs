using Wired.Bridge;
using Wired.ViewModels;
using Wired.ViewModels.Demo;

namespace Wired.Tests;

/// <summary>The public chats of linked servers, and those shared with them.</summary>
internal sealed class LinkedChatTests
{
    private const string There = "The Workshop";
    private static readonly Person Paul = new(0x4000_0010, "Paul", "", false, 0, null, There), OtherBob = new(0x4000_0011, "Bob", "", false, 0, null, There);
    private static readonly string Print = string.Concat(Enumerable.Repeat("77d0", 16));

    private static Chat Bench(bool isJoined = true, bool isThere = true, bool isWritable = true, string name = "Bench") => new(0x4000_0001, name, isJoined, false, false, null, null, There, isThere, isWritable);
    private static LinkedServer Link(string name, string[]? shares = null, string[]? offers = null, bool isShown = true) => new(name, name, "a", Print, Print, "connected", isShown, 0, 1, null, null, shares, offers);

    private static ChatModel Enter(Stage stage, string? readers = null)
    {
        stage.Online();
        stage.Tell(new ServerEvent("X", "", "1", "", 3, 5_000, 0, "c", true, 1, false, null, "3.6", "3.6"));
        stage.Tell(new PrivilegesEvent(["wired.account.settings.set_settings", "wired.account.user.get_info", "wired.account.chat.set_topic", "wired.account.chat.kick_users", "wired.account.user.ban_users", "wired.account.user.disconnect_users",
                                        "wired.account.chat.create_chats", "wired.account.chat.delete_public_chats", "wired.account.message.send_messages", "wired.account.attachment.upload", "wired.account.chat.add_reactions"]));
        stage.Tell(new LinksEvent([Link(There)], []));
        stage.Tell(new ChatsEvent([new(1, "Main", true, false, false, SharedWith: readers is null ? null : [readers]), Bench(), new(2, "Other", false, false, false)]));
        stage.Tell(new ChatPeopleEvent(0x4000_0001, [Paul, Stage.Me, OtherBob, Stage.Bob]));
        return stage.Server.Chats.First(chat => chat.IsFromElsewhere);
    }

    private static string List(ServerModel server) => string.Join('|', server.ListedChats.Select(item => item is ChatSection section ? $"[{section.Origin}]" : ((ChatModel)item).Name));

    public void TheyComeLastUnderTheNameOfTheirServer()
    {
        using var stage = new Stage();
        var chat = Enter(stage);
        var server = stage.Server;
        Check.Same($"Main|Other|[{There}]|Bench", List(server));
        var section = server.ListedChats.OfType<ChatSection>().Single();
        Check.That(section is { CanHide: true, IsAway: false, HasUnread: false });
        server.Fold(section, true);
        Check.Same($"Main|Other|[{There}]", List(server));
        stage.Tell(Stage.Said("x", Paul, chat.Id));
        Check.Same(1, section.Unread);
        server.Fold(section, false);
        Check.Same($"0 {List(server)}", $"{section.Unread} Main|Other|[{There}]|Bench");
        section.Hide(_ => { });
        Check.Same(There, stage.Sent<LinksHideCommand>().Link);
        // Gone, its title goes too; no longer who runs the server, nothing to hide.
        stage.Tell(new LinksEvent([], []));
        Check.That(!section.CanHide);
        stage.Tell(new ChatsEvent([new(1, "Main", true, false, false)]));
        Check.Same("Main", List(server));
    }

    public void OneKnowsWhereItGoes()
    {
        using var stage = new Stage();
        var chat = Enter(stage, "Night Radio");
        Check.Same($"Linked_ChatShared({There}) True", $"{chat.SourceText} {chat.CanWrite}");
        Check.That(chat is { CanSetTopic: false, CanDelete: false, CanAttach: false, CanShare: false } && chat.AttachProblem == $"Linked_NoChatFiles({There})");
        var main = stage.Server.Chats[0];
        Check.That(main is { CanShare: true, CanAttach: true, Notice: null, HasSource: true });
        main.Draft = new string('é', 17_000);
        Check.That(main.Notice?.StartsWith("Linked_TooLong", StringComparison.Ordinal) == true);
        main.Draft = "short";
        Check.That(main.Notice is null);
        // Read only: said in the same place.
        stage.Tell(new ChatsEvent([new(1, "Main", true, false, false), Bench(isWritable: false)]));
        Check.Same($"Linked_ChatReadOnly({There}) False Linked_ReadOnlyChat", $"{chat.SourceText} {chat.CanWrite} {chat.Placeholder}");
        Check.That(!stage.Server.Chats[0].HasSource);
    }

    public void APersonIsOfTheirServer()
    {
        using var stage = new Stage();
        var chat = Enter(stage);
        Check.Same($"Me|Bob|Paul · {There}|Bob · {There}", string.Join('|', chat.People.Select(person => person.Name)));
        var (here, away) = (chat.People[1], chat.People[3]);
        Check.That(away is { CanBeWritten: false, CanBeInvited: false, CanBeDisconnected: false, CanBeBanned: false } && !away.CanBeKicked(chat) && !here.CanBeKicked(chat));
        // Nobody to write to, whatever the nickname.
        Check.That(stage.Server.Messages.Recipients("").All(one => one.User is null or < 0x4000_0000));
        // Someone of here comes before them.
        stage.Tell(new ChatPersonEvent(chat.Id, "joined", new(9, "Zoe", "", false, 0), false));
        Check.Same($"Me|Bob|Zoe|Paul · {There}|Bob · {There}", string.Join('|', chat.People.Select(person => person.Name)));
        // Hidden there, the one of here is read still.
        stage.Tell(Stage.Said("from here", Stage.Bob, chat.Id));
        stage.Tell(Stage.Said("from there", OtherBob, chat.Id, 1));
        stage.Server.Hide(new Concerned("Bob", There));
        Check.Same("from here", string.Join('|', chat.Transcript.Lines.Where(line => line.Said is not null).Select(line => line.Text)));
        Check.That(!chat.People.First(person => person is { Nick: "Bob", Origin: null }).IsHidden);
        stage.Server.ShowAgain(new Concerned("Bob", There));
        Check.Same($"Bob · {There}", chat.Transcript.Lines[^1].Nick);
        Check.That(stage.Server.HidesNamed($"Bob · {There}") == false);
    }

    public void InAChatOfThisServerTheyAreLookedAfterHere()
    {
        using var stage = new Stage();
        Enter(stage);
        var main = stage.Server.Chats[0];
        stage.Tell(new ChatPersonEvent(1, "joined", Paul with { Id = 0x4000_0050 }, false));
        var paul = main.People[^1];
        Check.That(paul is { CanBeBanned: true, CanBeDisconnected: false, CanBeWritten: false } && paul.CanBeKicked(main));
        Check.Same($"Moderation_KickAwayText(Paul · {There},Main)", new ModerationAct(stage.Server, paul, main, ModerationKind.Kick).Explanation.Replace(", ", ",", StringComparison.Ordinal));
    }

    public void AwayTheChatWaits()
    {
        using var stage = new Stage();
        var chat = Enter(stage);
        chat.Draft = "Begun";
        stage.Server.SelectedChat = chat;
        stage.Tell(new ChatsEvent([new(1, "Main", true, false, false), Bench(isThere: false)]));
        Check.That(ReferenceEquals(chat, stage.Server.SelectedChat) && chat is { IsAway: true, IsDim: true, IsJoined: true, CanWrite: false, Draft: "Begun" });
        Check.Same($"Linked_Away({There})", chat.Standing);
        Check.That(!chat.Join.CanExecute(null) && !chat.Send.CanExecute(null));
        stage.Tell(new ChatsEvent([new(1, "Main", true, false, false), Bench()]));
        Check.That(chat is { IsAway: false, CanWrite: true, Standing: null, Draft: "Begun" });
        // Cut before it is told.
        chat.Send.Execute(null);
        stage.Answer("link_unreachable");
        Check.That(chat.Draft == "Begun", "what was refused is kept");
        // Not let in.
        stage.Tell(new ChatsEvent([new(1, "Main", true, false, false), Bench(isJoined: false) with { Problem = "permission_denied" }]));
        Check.Same($"Linked_ChatRefused({There})", chat.Standing);
    }

    public void ItIsSharedAsABoardIs()
    {
        using var stage = new Stage();
        Enter(stage);
        var main = stage.Server.Chats[0];
        ShareDraft? draft = null;
        stage.Server.Share(main, (made, _) => draft = made);
        stage.Tell(new ChatSharesEvent(1, [], true));
        Check.That(draft is { HasWriting: true, LetsWrite: true, HasPrivate: false, HasApart: false, CanSave: false });
        draft!.Choices[0].IsChosen = true;
        Check.Same($"Linked_ShareChatOneWriting({There})", draft.Consequence);
        draft.Save(_ => { });
        Check.Same($"1 {There} True", $"{stage.Sent<ChatShareCommand>().Chat} {string.Join(',', stage.Sent<ChatShareCommand>().Links)} {stage.Sent<ChatShareCommand>().Writable}");
        stage.Answer();
        // In the list of the linked servers, what is shared and what is offered.
        stage.Tell(new LinksEvent([Link("A", ["Main"]), Link("B", offers: ["Studio"], isShown: false)], []));
        var links = stage.Server.Administration.Links;
        Check.That(links.All[0].SharedText.Contains("Linked_ChatNamed(Main)", StringComparison.Ordinal) && links.Offers.Single().Name == "B");
        Check.That(links.Offers[0].OfferText.Contains("Studio", StringComparison.Ordinal));
        stage.Tell(new LinksEvent([Link("A", ["Main", "Other"]), Link("B", offers: ["Studio"], isShown: false)], []));
        Check.That(links.All[0].SharedText.Contains("Other", StringComparison.Ordinal));
    }

    public void AVisitThroughTheDemonstration()
    {
        var thread = new HandThread(new HandClock());
        using var bridge = new DemoBridge { HasLinks = true };
        var store = new DemoStore();
        using var model = new AppModel(bridge, store, store, store, store, new KeyTexts(), thread);
        var server = model.Servers[0];
        void Go(Action act) { act(); thread.Run(); }
        Go(() => server.Connect.Execute(null));
        var chat = server.Chats.Single(one => one.IsFromElsewhere);
        Go(() => chat.Join.Execute(null));
        Check.That(chat.CanWrite && chat.People.Count == 3 && chat.People[^1].IsFromElsewhere);
        Go(() => server.Section = Section.Boards);
        Go(() => server.ListedChats.OfType<ChatSection>().Single().Hide(_ => { }));
        Check.That(server.Chats.All(one => !one.IsFromElsewhere) && server.Boards.Boards.All(board => !board.IsShared) && server.Administration.Links.Offers.Any(link => link.Name == There));
    }
}
