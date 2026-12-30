using Wired.Bridge;
using Wired.ViewModels;
using Wired.ViewModels.Demo;

namespace Wired.Tests;

/// <summary>The servers linked to one that the user runs, and the boards they share.</summary>
internal sealed class LinkedServerTests
{
    private const string Settings = "wired.account.settings.set_settings";
    private static readonly string Ours = string.Concat(Enumerable.Repeat("b07c", 16)), Theirs = string.Concat(Enumerable.Repeat("77d0", 16));

    private static LinkedServer Link(string id, string name, bool shown = true, uint offered = 0, string state = "connected", string[]? shares = null, string[]? offers = null) =>
        new(id, name, $"{name.ToUpperInvariant()}.example", Theirs, Theirs, state, shown, offered, 1_000, shares, offers);

    private static ServerEvent About(string? version, string print = "") => new("X", "", "1", "", 3, 5_000, 0, "c", true, 1, false, null, version, "3.6", false, print, print);

    /// <summary>Connected to a server that knows how to be linked, as who runs it. The list was asked for.</summary>
    private static LinkedServersModel Run(Stage stage, params LinkedServer[] links)
    {
        stage.Online();
        stage.Tell(About("3.6", Ours));
        stage.Tell(new PrivilegesEvent([Settings, .. Boarding]));
        stage.Tell(new LinksEvent(links, []));
        stage.Answer();
        return stage.Server.Administration.Links;
    }

    private static readonly string[] Boarding =
    [
        "wired.account.board.read_boards", "wired.account.board.add_threads", "wired.account.board.add_posts", "wired.account.board.add_reactions", "wired.account.board.add_boards", "wired.account.board.rename_boards",
        "wired.account.board.move_boards", "wired.account.board.delete_boards", "wired.account.board.get_board_info", "wired.account.board.set_board_info", "wired.account.board.move_threads",
        "wired.account.board.edit_all_threads_and_posts", "wired.account.board.delete_all_threads_and_posts",
    ];

    public void OnlyForWhoRunsAServerThatKnowsHow()
    {
        foreach (var (version, privilege, isThere) in new[] { ("3.6", Settings, true), ("3.10", Settings, true), ("4.0", Settings, true), ("3.5", Settings, false), (null, Settings, false), ("3.6", "wired.account.settings.get_settings", false) })
        {
            using var stage = new Stage();
            stage.Online();
            stage.Tell(About(version));
            stage.Tell(new PrivilegesEvent([privilege]));
            Check.Same(isThere, stage.Server.Administration.Parts.Contains(AdministrationPart.Links));
            Check.Same(isThere ? 1 : 0, stage.Count<LinksListCommand>());
            stage.Tell(new LinksChangedEvent());
            Check.Same(isThere, stage.Count<LinksListCommand>() + stage.Count<LinksListCommand>() > 0);
        }
    }

    public void AManyTimesToldChangeIsAskedOnceMore()
    {
        using var stage = new Stage();
        Run(stage);
        for (var time = 0; time < 50; time++) stage.Tell(new LinksChangedEvent());
        Check.Same(2, stage.Count<LinksListCommand>());
        stage.Answer();
        Check.Same(3, stage.Count<LinksListCommand>());
        stage.Answer();
        Check.Same(3, stage.Count<LinksListCommand>());
    }

    public void WhoAcceptedOurInvitationIsTold()
    {
        using var stage = new Stage();
        List<string> told = [];
        stage.Model.Announced += (text, _) => told.Add(text);
        // Those that are there at the first look are not news, shown or not.
        var links = Run(stage, Link("1", "Old", shown: false));
        Check.Same(0, told.Count);
        // The one whose invitation we accepted: we know of it.
        stage.Tell(new LinksEvent([Link("1", "Old", shown: false), Link("2", "Mine")], [new("I1", "ours.example", 5, 9), new("I2", "ours.example", 6, 9)]));
        Check.Same(0, told.Count);
        // Both see at once what the other shares: an invitation of ours that goes as a link comes was accepted.
        stage.Tell(new LinksEvent([Link("1", "Old", shown: false), Link("2", "Mine"), Link("3", "New")], [new("I2", "ours.example", 6, 9)]));
        Check.Same("Linked_Accepted(New,NEW.example)", string.Join('|', told));
        // Cancelled, it is not.
        stage.Tell(new LinksEvent([Link("1", "Old", shown: false), Link("2", "Mine"), Link("3", "New")], []));
        Check.Same(1, told.Count);
        // Hidden later, or told again: nothing new. Nor is it an error.
        stage.Tell(new LinksEvent([Link("1", "Old", shown: false), Link("2", "Mine", shown: false), Link("3", "New", shown: false)], []));
        Check.Same(1, told.Count);
        Check.Same(0, stage.Model.Errors.Shown.Count);
        Check.Same(3, links.All.Count);
    }

    public void WhatIsOfferedWaitsToBeShown()
    {
        using var stage = new Stage();
        var links = Run(stage, Link("1", "A", shown: false, offered: 3, offers: ["Tools", "News"]), Link("2", "B", shown: false), Link("3", "C", shown: true, offered: 2), Link("4", "D", shown: false, offered: 1));
        Check.Same("A|D", string.Join('|', links.Offers.Select(one => one.Name)));
        Check.Same("Linked_Offers(A,3)Linked_OfferNames(Tools, News) Linked_OfferHidden", links.Offers[0].OfferText);
        Check.Same("Linked_OffersOne(D). Linked_OfferHidden", links.Offers[1].OfferText);
        links.Show(links.Offers[0], _ => { });
        Check.Same("1", stage.Sent<LinksShowCommand>().Link);
        links.Unlink(links.All[1], _ => { });
        Check.Same("2", stage.Sent<LinksUnlinkCommand>().Link);
    }

    public void EachStateSaysWhatToExpect()
    {
        using var stage = new Stage();
        var links = Run(stage, Link("1", "A", shares: ["Tools/Lathes", "News"]), Link("2", "B", state: "unreachable"), Link("3", "C", state: "refused"), Link("4", "D", state: "identity_changed"));
        Check.Same("Linked_StateLinked|Linked_StateAway|Linked_StateRefused|Linked_StateOther", string.Join('|', links.All.Select(one => one.StateText)));
        Check.Same("|Linked_AdviceAway|Linked_AdviceRefused(C)|Linked_AdviceOther(D)", string.Join('|', links.All.Select(one => one.Advice)));
        Check.Same("Linked_SharedWith(Tools › Lathes, News)|Linked_SharesNothing", string.Join('|', links.All.Take(2).Select(one => one.SharedText)));
    }

    public void AnInvitationIsMadeOnceAndItsCodeShown()
    {
        using var stage = new Stage();
        var links = Run(stage);
        var draft = links.NewInvitation();
        Check.Same(stage.Server.Address, draft.Address);
        draft.Address = "not an address";
        Check.That(!draft.CanMake);
        foreach (var (address, isLocal) in new[] { ("127.0.0.1:15891", true), ("192.168.1.4", true), ("172.20.0.1", true), ("172.32.0.1", false), ("mac.local", true), ("localhost:4871", true), ("10.0.0.2", true), ("garden.example:4900", false), ("11.0.0.1", false) })
        {
            draft.Address = address;
            Check.That(draft.CanMake && draft.HasWarning == isLocal, address);
        }
        draft.Make();
        draft.Make();
        Check.Same(1, stage.Count<LinksInviteCommand>());
        stage.Answer("invalid_address");
        Check.Same("Reason_invalid_address", draft.Problem);
        draft.Make();
        stage.Tell(new LinksInvitedEvent(new("9", "11.0.0.1", 0, 86_400_000), "WIRED1ABC", "wired3://11.0.0.1/?invite=WIRED1ABC"));
        stage.Answer();
        Check.Same("True WIRED1ABC wired3://11.0.0.1/?invite=WIRED1ABC", $"{draft.IsMade} {draft.Code} {draft.Link}");
        Check.That(!draft.CanMake);
        draft.Cancel(_ => { });
        Check.Same("9", stage.Sent<LinksCancelCommand>().Invitation);
    }

    public void AnInvitationIsReadBeforeAnythingIsSent()
    {
        using var stage = new Stage();
        var links = Run(stage);
        stage.Bridge.Invitations["WIRED1OURS"] = new("X", "x.example", Ours.ToUpperInvariant(), Ours);
        var draft = links.NewAcceptance();
        Check.That(!draft.CanAccept && draft.TextProblem is null && !draft.HasChoice && !draft.IsFromLink);
        draft.Text = "WIRED1HALF";
        Check.Same("Linked_CodeDamaged", draft.TextProblem);
        draft.Text = "WIRED1OURS";
        Check.Same("Linked_CodeOwn(X)", draft.TextProblem);
        Check.That(!draft.CanAccept && !draft.ShowsWho);
        draft.Text = "  " + DemoBridge.DemoCode + "\n";
        Check.Same("Harbour Tapes harbour.example Linked_AcceptTitle(Harbour Tapes,X)", $"{draft.Name} {draft.Place} {draft.Title}");
        Check.That(draft.CanAccept && draft.TextProblem is null && draft.Fingerprint.StartsWith("5c1e 5c1e", StringComparison.Ordinal));
        draft.Address = "192.168.1.2";
        Check.That(draft.HasWarning);
        Check.Same(0, stage.Count<LinksAcceptCommand>());
        draft.Accept();
        draft.Accept();
        Check.Same(1, stage.Count<LinksAcceptCommand>());
        Check.That(draft.IsWaiting && !draft.CanChange);
        // Refused, one may try again.
        stage.Answer("link_callback_failed");
        Check.Same("LinkedFault_link_callback_failed(Harbour Tapes,192.168.1.2)", draft.Problem);
        Check.That(draft.CanAccept);
        List<string> told = [];
        stage.Model.Announced += (text, _) => told.Add(text);
        draft.Accept();
        stage.Answer();
        Check.That(draft.IsDone && draft.Problem is null);
        Check.Same("Linked_Done(Harbour Tapes,X)", string.Join('|', told));
    }

    public void EveryRefusalHasItsOwnWords()
    {
        foreach (var code in new[] { "invitation_invalid", "invitation_used", "invitation_expired", "invitation_cancelled", "link_unreachable", "link_callback_failed", "link_identity_mismatch", "link_server_too_old", "invalid_address" })
        {
            using var stage = new Stage();
            var draft = Run(stage).NewAcceptance();
            draft.Text = DemoBridge.DemoCode;
            draft.Accept();
            stage.Answer(code);
            Check.That(draft.Problem?.StartsWith($"LinkedFault_{code}", StringComparison.Ordinal) == true, code);
        }
    }

    public void ClosedMeanwhileTheAnswerIsStillTold()
    {
        using var stage = new Stage();
        List<string> told = [];
        stage.Model.Told += (text, _) => told.Add(text);
        var draft = Run(stage).NewAcceptance();
        draft.Text = DemoBridge.DemoCode;
        draft.Accept();
        draft.Closed();
        stage.Answer("link_unreachable");
        Check.Same("LinkedFault_link_unreachable(Harbour Tapes)", string.Join('|', told));
    }

    public void AnInvitationIsNoAddressToConnectTo()
    {
        foreach (var text in new[] { "wired3://a.example/?invite=WIRED1ABC", "wired://a.example/?invite=WIRED1ABC", "WIRED3://a.example:4900?x=1&INVITE=abc" })
        {
            Check.That(InvitationLink.Is(text) && WiredLink.Parse(text) is null, text);
            Check.That(LinkProgram.AddressIn(["--open", text]) == text, text);
        }
        foreach (var text in new[] { "wired3://a.example/?thread=5EED0D00-0000-4000-8000-000000000002", "https://a.example/?invite=WIRED1ABC", "wired://a.example/invite=", "voir wired3://a.example/?invite=x", "" }) Check.That(!InvitationLink.Is(text), text);
        Check.That(MessageText.LinkTo("wired3://a.example/?invite=WIRED1ABC") is not null && MessageText.LinkTo("javascript:invite=") is null);
        // In a chat, it stays a link: it is no thread and no file.
        Check.That(SharedLink.SharedIn("wired3://a.example/?invite=WIRED1ABC") is null);
    }

    public void AClickedInvitationOpensOnAServerOneRuns()
    {
        var address = $"wired3://harbour.example/?invite={DemoBridge.DemoCode}";
        using (var stage = new Stage())
        {
            List<string> told = [];
            stage.Model.Told += (text, _) => told.Add(text);
            stage.Online();
            Check.That(!stage.Model.Follow(address) && stage.Model.Invitation is null && stage.Model.Link is null);
            Check.Same("Linked_NoServer", string.Join('|', told));
            Check.That(!stage.Model.FollowShared("wired3://harbour.example/?invite=half"));
            Check.Same("Linked_LinkDamaged", told[^1]);
        }
        using (var stage = new Stage())
        {
            Run(stage);
            var asked = 0;
            stage.Model.InvitationAsked += _ => asked++;
            Check.That(stage.Model.Follow(address) && stage.Model.Invitation is { IsFromLink: true, CanAccept: true });
            // One question at a time.
            Check.That(!stage.Model.FollowShared(address));
            Check.Same(1, asked);
            Check.Same(0, stage.Count<LinksAcceptCommand>());
            stage.Model.Invitation!.Closed();
            Check.That(stage.Model.FollowShared(address));
            // Ours: there is nobody to link to.
            stage.Model.Invitation!.Closed();
            stage.Bridge.Invitations["WIRED1OURS"] = new("X", "x.example", Ours, Ours);
            Check.That(!stage.Model.Follow("wired3://x.example/?invite=WIRED1OURS") && stage.Model.Invitation is null);
        }
    }

    public void StartedForAnInvitationItWaitsForTheServers()
    {
        using var stage = new Stage();
        stage.Server.Connect.Execute(null);
        stage.Tell(new ConnectionEvent("connecting", "x", 0, 0));
        Check.That(!stage.Model.Follow($"wired3://harbour.example/?invite={DemoBridge.DemoCode}") && stage.Model.Invitation is null);
        stage.Tell(new ConnectionEvent("online", "x", 0, 0));
        stage.Tell(About("3.6", Ours));
        stage.Thread.Advance(1);
        stage.Tell(new PrivilegesEvent([Settings]));
        stage.Thread.Advance(2);
        Check.That(stage.Model.Invitation is not null);
    }

    public void TheOtherAddressesFollowTheFirst()
    {
        var (first, second) = (new Table(), new Table());
        var program = new LinkProgram(first, "C:\\Wired.exe", second);
        Check.That(program.TurnOn("") == "" && second.Command == program.Command && program.TurnOff("") && first.Command is null && second.Command is null);
        // Another program that has them keeps them.
        second.Set("D:\\Autre.exe %1");
        Check.That(program.TurnOn("") == "" && second.Command == "D:\\Autre.exe %1" && program.TurnOff("") && second.Command == "D:\\Autre.exe %1");
        // Accepted before they were known.
        second.Set(null);
        first.Set(program.Command);
        program.Refresh();
        Check.Same(program.Command, second.Command);
    }

    private sealed class Table : ILinkRegistry
    {
        public string? Command { get; private set; }
        public string? Effective => Command;
        public bool Set(string? command) { Command = command; return true; }
    }

    // Sharing

    public void ABoardIsSharedWithTheServersThatAreTicked()
    {
        using var stage = new Stage();
        var links = Run(stage, Link("L1", "A"), Link("L2", "B", state: "unreachable"));
        var boards = stage.Server.Boards;
        stage.Tell(new BoardsEvent([new("Tools", true, true), new("Tools/Lathes", true, true), new("Tools/Staff", true, true), new("Toolshed", true, true), new("Shared by A", true, false, "A", true), new("Shared by A/News", true, false, "A", true)]));
        var tools = boards.Boards.First(item => item.Path == "Tools");
        Check.Same("Tools|Tools/Lathes|Tools/Staff|Toolshed", string.Join('|', boards.Boards.Where(boards.CanShare).Select(item => item.Path)));
        ShareDraft? draft = null;
        boards.Share(tools, (made, _) => draft = made);
        stage.Tell(new BoardSharesEvent("Tools", ["l1"]));
        Check.Same("True False", string.Join(' ', draft!.Choices.Select(one => one.IsChosen)));
        Check.That(!draft.CanSave);
        // Those inside are looked at one after the other.
        stage.Tell(new BoardRightsEvent("Tools", BoardsModel.UsualRights("a")));
        stage.Tell(new BoardRightsEvent("Tools/Lathes", BoardsModel.UsualRights("a")));
        stage.Tell(new BoardRightsEvent("Tools/Staff", BoardsModel.UsualRights("a") with { EveryoneRead = false }));
        Check.Same("Linked_ShareApart(Staff)", draft.ApartText);
        Check.That(!draft.HasPrivate);
        Check.Same(3, stage.Count<BoardRightsCommand>());
        Check.Same("Linked_ShareOne(A)", draft.Consequence);
        draft.Choices[1].IsChosen = true;
        Check.Same("Linked_ShareMany Linked_Share", $"{draft.Consequence} {draft.SaveText}");
        draft.Save(_ => { });
        Check.Same("Tools L1,L2", $"{stage.Sent<BoardShareCommand>().Path} {string.Join(',', stage.Sent<BoardShareCommand>().Links)}");
        stage.Answer();
        foreach (var choice in draft.Choices) choice.IsChosen = false;
        Check.Same("Linked_ShareStop", draft.SaveText);
        // In the window of its rights, what closing it would do.
        Check.That(boards.SharedWarning(tools) is null);
        stage.Tell(new LinksEvent([Link("L1", "A", shares: ["Tools"])], []));
        Check.Same("Linked_RightsWarning", boards.SharedWarning(tools));
        stage.Tell(new LinksEvent([], []));
        Check.That(!boards.CanShare(tools));
    }

    public void TheirUsersMayWriteOrNot()
    {
        using var stage = new Stage();
        Run(stage, Link("L1", "A"), Link("L2", "B"));
        var boards = stage.Server.Boards;
        stage.Tell(new BoardsEvent([new("Tools", true, true)]));
        ShareDraft? draft = null;
        ShareDraft Asked(string[] links, bool? writable)
        {
            boards.Share(boards.Boards[0], (made, _) => draft = made);
            stage.Tell(new BoardSharesEvent("Tools", links, writable));
            return draft!;
        }
        // New: ticked, as the server proposes it.
        var fresh = Asked([], true);
        Check.That(fresh is { HasWriting: true, LetsWrite: true, CanLetWrite: false, CanSave: false });
        fresh.Choices[0].IsChosen = true;
        Check.Same("True Linked_ShareOneWriting(A) Linked_Share", $"{fresh.CanLetWrite} {fresh.Consequence} {fresh.SaveText}");
        fresh.LetsWrite = false;
        Check.Same("Linked_ShareOne(A)", fresh.Consequence);
        fresh.Save(_ => { });
        Check.Same(false, stage.Sent<BoardShareCommand>().Writable);
        stage.Answer();
        // Shared already: as it is, and changed alone.
        var known = Asked(["L1", "L2"], false);
        Check.That(known is { LetsWrite: false, CanSave: false });
        known.LetsWrite = true;
        Check.Same("True Linked_ShareManyWriting Linked_ShareSave", $"{known.CanSave} {known.Consequence} {known.SaveText}");
        known.Save(_ => { });
        Check.Same("L1,L2 True", $"{string.Join(',', stage.Sent<BoardShareCommand>().Links)} {stage.Sent<BoardShareCommand>().Writable}");
        stage.Answer();
        // A server that does not know of it.
        var old = Asked(["L1"], null);
        Check.That(old is { HasWriting: false, CanSave: false } && old.Consequence == "Linked_ShareOne(A)");
        old.Choices[1].IsChosen = true;
        old.Save(_ => { });
        Check.That(stage.Sent<BoardShareCommand>().Writable is null);
    }

    // Writing

    private const string There = "Shared by The-Workshop/Tools";
    private static Board[] With(bool isWritable) => [.. Shared.Select(board => board.Path == There ? board with { Writable = isWritable } : board)];

    private static BoardsModel Write(Stage stage, bool isOwn = false)
    {
        var boards = Read(stage, With(true));
        Open(stage, There, "T1");
        if (isOwn) stage.Tell(new ThreadsEvent(There, [new("T1", There, "mine", "Me", true, 1, 5)], true, true, false));
        return boards;
    }

    public void OneWritesWhereTheOtherServerAllowsIt()
    {
        using var stage = new Stage();
        var boards = Write(stage);
        Check.That(boards is { IsReadOnlyHere: false, HasComposer: true, CanReply: true, CanStart: true, CanAttach: false, CanAttachToThread: false });
        Check.Same("Linked_SharedWriting(The/Workshop) Linked_WritingPublished(The/Workshop) Linked_NoFiles(The/Workshop)", $"{boards.SourceText} {boards.ReplyNotice} {((IComposer)boards).AttachProblem}");
        Check.That(boards.AttachProblemOf("Alpha") is null);
        // They add to it, and moderate nothing.
        Check.That(boards.Posts.All(post => !post.CanEdit && !post.CanDelete && !post.CanAttach && post.Reactions.CanReact));
        Check.That(!boards.CanEditThread(boards.SelectedThread!) && !boards.CanDeleteThread(boards.SelectedThread!) && !boards.CanMoveThread(boards.SelectedThread!));
    }

    public void OnesOwnCanBeChangedThere()
    {
        using var stage = new Stage();
        var boards = Write(stage, isOwn: true);
        stage.Tell(new PrivilegesEvent(["wired.account.board.edit_own_threads_and_posts", "wired.account.board.delete_own_threads_and_posts"]));
        Check.That(boards.CanEditThread(boards.SelectedThread!) && boards.CanDeleteThread(boards.SelectedThread!) && !boards.CanMoveThread(boards.SelectedThread!));
        stage.Tell(new BoardsEvent(With(false)));
        Check.That(!boards.CanEditThread(boards.SelectedThread!) && !boards.CanDeleteThread(boards.SelectedThread!));
    }

    public void OnesOwnChangedThereIsNoLongerTheirWords()
    {
        using var stage = new Stage();
        var boards = Write(stage, isOwn: true);
        stage.Tell(new PrivilegesEvent([.. Boarding, "wired.account.board.edit_own_threads_and_posts", "wired.account.board.delete_own_threads_and_posts"]));
        // The list does not say it of the text of a thread: the text does.
        stage.Tell(new ThreadPostsEvent("T1", [new("", "", "text", true, 0, [], Author: "The/Workshop"), new("P2", "Me", "more", true, 6, [], Author: "The/Workshop"), new("P3", "Me", "mine", true, 7, [])], true, true, false));
        Check.Same("Linked_OwnChanged(The/Workshop)|Linked_OwnChanged(The/Workshop)|Me", string.Join('|', boards.Posts.Select(post => post.Author)));
        Check.That(boards.Posts.All(post => post.IsOwn) && boards.Posts[1] is { CanEdit: true, CanDelete: true, IsFromAfar: true } && !boards.Posts[2].IsFromAfar);
        // Another subject: only the list says whose words it is now.
        var before = stage.Count<BoardThreadsCommand>();
        stage.Tell(new ThreadChangedEvent("changed", "T1", There, "yours", Author: "The/Workshop"));
        Check.Same(1, stage.Count<BoardThreadsCommand>() - before);
        stage.Tell(new ThreadsEvent(There, [new("T1", There, "yours", "Me", true, 1, 5, Author: "The/Workshop")], true, true, false));
        Check.Same("Linked_OwnChanged(The/Workshop) True", $"{boards.SelectedThread!.Author} {boards.CanEditThread(boards.SelectedThread!)}");
    }

    public void TheFirstTimeOneIsAsked()
    {
        using var stage = new Stage();
        var boards = Write(stage);
        List<PublishQuestion> asked = [];
        boards.PublishAsked += asked.Add;
        boards.Draft = "For a door";
        boards.SendReply.Execute(null);
        Check.Same("1 0 Linked_PublishTitle(The/Workshop) For a door", $"{asked.Count} {stage.Count<ThreadReplyCommand>()} {asked[0].Title} {boards.Draft}");
        asked[0].Accept();
        Check.Same(1, stage.Count<ThreadReplyCommand>());
        // It takes its time: said, and not sent twice.
        Check.That(boards.IsSending && !boards.SendReply.CanExecute(null));
        stage.Answer();
        Check.That(!boards.IsSending && boards.Draft.Length == 0);
        boards.Draft = "Again";
        boards.SendReply.Execute(null);
        Check.Same("1 2", $"{asked.Count} {stage.Count<ThreadReplyCommand>()}");
        // For that board only, and never for those of this server.
        Check.That(boards.PublishQuestionOf(There, () => { }) is null && boards.PublishQuestionOf("Alpha", () => { }) is null);
        Check.That(boards.PublishQuestionOf("Shared by The-Workshop", () => { }) is not null);
    }

    public void WhatIsRefusedIsKept()
    {
        using var stage = new Stage();
        var boards = Write(stage);
        boards.PublishQuestionOf(There, () => { })!.Accept();
        foreach (var (code, told) in new[] { ("link_unreachable", "Linked_WriteAway(The/Workshop)"), ("link_busy", "Linked_WriteBusy(The/Workshop)"), ("permission_denied", "Linked_WriteRefused(The/Workshop)"), ("thread_not_found", "Linked_WriteGone") })
        {
            boards.Draft = "For a door";
            boards.SendReply.Execute(null);
            stage.Answer(code);
            Check.Same($"{told} For a door True", $"{boards.ReplyProblem} {boards.Draft} {boards.SendReply.CanExecute(null)}");
        }
        string? problem = null;
        boards.Start("A vice", "Large", new DraftFiles(stage.Texts, stage.Thread), told => problem = told);
        stage.Answer("link_unreachable");
        Check.Same("Linked_WriteAway(The/Workshop)", problem);
        // No longer allowed while one was writing: it stays until it is cleared.
        stage.Tell(new BoardsEvent(With(false)));
        Check.That(boards is { HasComposer: true, IsReadOnlyHere: false, CanReply: false, ReplyNotice: "Linked_ReadOnlyNow" });
        boards.Draft = "";
        Check.That(boards is { HasComposer: false, IsReadOnlyHere: true });
    }

    public void ANewThreadIsShownOnceItIsTold()
    {
        using var stage = new Stage();
        var boards = Write(stage, isOwn: true);
        List<string> shown = [];
        boards.OwnThreadShown += item => shown.Add(item.Id);
        boards.Start("A vice", "Large", new DraftFiles(stage.Texts, stage.Thread), _ => { });
        stage.Answer();
        stage.Tell(new ThreadsEvent(There, [new("T1", There, "mine", "Me", true, 1, 5)], true, true, false));
        Check.Same(0, shown.Count);
        stage.Tell(new ThreadChangedEvent("added", "T9", There, "A vice", "Me", 0, Summary: new("T9", There, "A vice", "Me", true, 0, 9), Own: true));
        Check.Same("T9", string.Join(',', shown));
    }

    public void WhoWritesFromElsewhereIsModeratedHere()
    {
        using var stage = new Stage();
        var boards = Read(stage);
        Open(stage, "Alpha", "O1");
        stage.Tell(new ThreadsEvent("Alpha", [new("O1", "Alpha", "vice", "Paul", false, 1, 5, Author: "Garden")], true, true, false));
        Check.Same("Paul · Garden", boards.SelectedThread!.Author);
        Check.That(boards.CanEditThread(boards.SelectedThread!) && boards.CanDeleteThread(boards.SelectedThread!));
        // Found, with where they are; hidden, there only.
        stage.Server.Hide(new("Paul", "Garden"));
        stage.Tell(new PrivilegesEvent(["wired.account.board.search_boards"]));
        boards.Find("vice");
        stage.Thread.Advance(2);
        stage.Tell(new BoardsFoundEvent("vice", [new("Alpha", "O1", "vice", "Paul", 5, "", Author: "Garden"), new("Alpha", "O2", "vice", "Paul", 5, "")]));
        stage.Answer();
        Check.Same(1, boards.Hits.Count);
        stage.Server.ShowAgain(new("Paul", "Garden"));
        Check.That(boards.Hits.Any(hit => hit.Detail.StartsWith("Paul · Garden", StringComparison.Ordinal)));
    }

    // Reading

    private static readonly Board[] Shared = [new("Alpha", true, true), new("Shared by The/Workshop".Replace('/', '-'), true, false, "The/Workshop", true), new("Shared by The-Workshop/Tools", true, false, "The/Workshop", true), new("Zeta", true, true)];

    private static BoardsModel Read(Stage stage, params Board[] boards)
    {
        Run(stage);
        stage.Server.Section = Section.Boards;
        stage.Tell(new BoardsEvent(boards.Length > 0 ? boards : Shared));
        foreach (var board in stage.Server.Boards.Boards.ToList()) stage.Tell(new ThreadsEvent(board.Path, board.Path.EndsWith("/Tools", StringComparison.Ordinal) ? [Paul(board.Path)] : board.Path == "Alpha" ? [new("O1", "Alpha", "ours", "Bob", false, 0, 5)] : [], true, true, false));
        return stage.Server.Boards;
    }

    private static ThreadSummary Paul(string board, uint replies = 0) => new("T1", board, "planes", "Paul", false, replies, 5, Author: "The/Workshop");

    private static void Open(Stage stage, string board, string thread)
    {
        var boards = stage.Server.Boards;
        boards.SelectedBoard = boards.Boards.First(item => item.Path == board);
        stage.Thread.Run();
        stage.Tell(new ThreadsEvent(board, [board == "Alpha" ? new("O1", "Alpha", "ours", "Bob", false, 0, 5) : Paul(board)], true, true, false));
        boards.SelectedThread = boards.Threads.First(item => item.Id == thread);
        stage.Tell(new ThreadPostsEvent(thread, [new("", "", "text", false, 0, []), new("P2", "Paul", "more", false, 6, [], Author: thread == "T1" ? "The/Workshop" : null)], true, true, false));
    }

    public void TheBoardsOfAnotherServerComeLastUnderTheirName()
    {
        using var stage = new Stage();
        var boards = Read(stage);
        Check.Same("Alpha|Zeta|Linked_BoardName(The/Workshop)|Tools", string.Join('|', boards.Boards.Select(item => item.Name)));
        Check.Same("True False", $"{boards.Boards[2].IsShareRoot} {boards.Boards[3].IsShareRoot}");
        Check.Same("Linked_BoardName(The/Workshop) › Tools", boards.TrailOf(boards.Boards[3].Path));
        // Two of the same name, or renamed by who runs this server.
        stage.Tell(new BoardsEvent([new("Shared by A (a.example)", true, false, "A"), new("Neighbours", true, false, "A"), new("Shared by Another", true, false, "A")]));
        Check.Same("Linked_BoardName(A) (a.example)|Neighbours|Shared by Another", string.Join('|', boards.Boards.Select(item => item.Name).OrderBy(name => name, StringComparer.Ordinal)));
    }

    public void EachServerHasItsSection()
    {
        using var stage = new Stage();
        var boards = Read(stage);
        string Rows() => string.Join('|', boards.Listed.Select(item => $"{item.Name} {item.Level}{(item.IsShareRoot ? " title" : "")}{(item.IsFolded ? " folded" : "")}{(item.ShowsUnread ? $" {item.Unread}" : "")}"));
        Check.Same("Alpha 0 1|Zeta 0|Linked_BoardName(The/Workshop) 0 title|Tools 0 1", Rows());
        // The title is no board: what is read stays.
        Open(stage, "Alpha", "O1");
        var title = boards.Listed[2];
        boards.SelectedBoard = title;
        Check.That(boards is { SelectedBoard.Path: "Alpha", SelectedThread.Id: "O1" });
        Check.That(title.HasActions && !boards.Listed[0].HasActions && !boards.Listed[3].HasActions);
        // Folded, it says what is new inside; open, its boards do.
        stage.Tell(new ThreadsEvent("Shared by The-Workshop/Tools", [Paul("Shared by The-Workshop/Tools")], true, true, false));
        Check.Same("Alpha 0|Zeta 0|Linked_BoardName(The/Workshop) 0 title|Tools 0 1", Rows());
        boards.Fold(title, true);
        Check.Same("Alpha 0|Zeta 0|Linked_BoardName(The/Workshop) 0 title folded 1", Rows());
        // As it was left, renamed here too, and when the list comes again.
        stage.Tell(new BoardsEvent([Shared[0], Shared[1] with { Path = "Neighbours" }, Shared[2] with { Path = "Neighbours/Tools" }, Shared[3]]));
        Check.That(boards.Listed.Count == 3 && boards.Listed[2] is { Name: "Neighbours", IsFolded: true, HasActions: true });
        stage.Tell(new BoardsEvent(Shared));
        Check.That(boards.Listed.Count == 3 && boards is { SelectedBoard.Path: "Alpha", SelectedThread.Id: "O1" });
        // A thread that is opened from elsewhere unfolds it.
        stage.Tell(new ThreadsEvent("Shared by The-Workshop/Tools", [Paul("Shared by The-Workshop/Tools")], true, true, false));
        boards.Show("T1", null);
        Check.That(boards.Listed.Count == 4 && !boards.Listed[2].IsFolded && boards.SelectedBoard == boards.Listed[3]);
        // Folded while one reads in it: it is read still, even when the list comes again.
        boards.Fold(boards.Listed[2], true);
        stage.Tell(new BoardsEvent(Shared));
        Check.That(boards is { SelectedBoard.Path: "Shared by The-Workshop/Tools", SelectedThread.Id: "T1", Listed.Count: 3 });
        // Without the rights, no actions on it.
        stage.Tell(new PrivilegesEvent([]));
        Check.That(!boards.Listed[2].HasActions);
    }

    public void OneKnowsWhoElseReads()
    {
        using var stage = new Stage();
        var boards = Read(stage);
        void Told(params string[] names) => stage.Tell(new BoardsEvent([new("Alpha", true, true, SharedWith: names.Length > 0 ? names : null), new("Zeta", true, true)]));
        Open(stage, "Alpha", "O1");
        Check.That(boards is { HasSource: false, HasReplyNotice: false } && boards.NoticeOf("Alpha") is null);
        List<string?> heard = [];
        boards.PropertyChanged += (_, e) => heard.Add(e.PropertyName);
        Told("Garden");
        Check.Same("Linked_AlsoRead(Garden) Linked_WritingRead(Garden) Linked_WritingRead(Garden)", $"{boards.SourceText} {boards.ReplyNotice} {boards.NoticeOf("Alpha")}");
        Check.That(heard.Contains(nameof(boards.SourceText)) && heard.Contains(nameof(boards.ReplyNotice)) && boards.SelectedThread is not null);
        Check.That(boards.NoticeOf("Zeta") is null && boards.NoticeOf(null) is null);
        Told("A", "B", "C");
        Check.Same("Linked_AlsoRead(Linked_And(A, B,C)) Linked_AlsoRead(Linked_And(A, B,C))", $"{boards.SourceText} {boards.SourceTip}");
        Told("A", "B", "C", "D");
        Check.Same("Linked_AlsoRead(Linked_OtherServers(4)) A\nB\nC\nD", $"{boards.SourceText} {boards.SourceTip}");
        // Read through a smart board, the place is that of the thread.
        boards.SelectedBoard = null;
        Check.That(!boards.HasReplyNotice);
        Told();
        Check.That(!boards.HasSource && boards.NoticeOf("Alpha") is null);
    }

    public void NothingIsWrittenInThem()
    {
        using var stage = new Stage();
        var boards = Read(stage);
        Open(stage, "Alpha", "O1");
        Check.That(boards is { IsReadOnlyHere: false, HasComposer: true, CanReply: true, CanStart: true, SourceText: null } && boards.Posts.All(post => post.CanEdit && post.CanDelete && post.Reactions.CanReact) && boards.CanMoveThread(boards.SelectedThread!));
        Open(stage, "Shared by The-Workshop/Tools", "T1");
        Check.That(boards is { IsReadOnlyHere: true, HasComposer: false, CanReply: false, CanStart: false, CanAttach: false });
        Check.That(boards.Posts.All(post => !post.CanEdit && !post.CanDelete && !post.Reactions.CanReact));
        var thread = boards.SelectedThread!;
        Check.That(!boards.CanMoveThread(thread) && !boards.CanEditThread(thread) && !boards.CanDeleteThread(thread));
        Check.Same("Linked_SharedBy(The/Workshop)", boards.SourceText);
        Check.Same("Paul · The/Workshop", $"{thread.Author}");
        Check.Same("Paul · The/Workshop|Paul · The/Workshop", string.Join('|', boards.Posts.Select(post => post.Author)));
        // Talked about in a chat, yes; writing to someone who is on another server, no.
        Check.That(SharedItem.Of(thread) is { Author: null, Link.Thread: "T1" } && SharedItem.Of(boards.Posts[1]).Author is null);
        // The first one belongs to who runs this server; those inside do not, and nothing goes in.
        var (root, inner, ours) = (boards.Boards[2], boards.Boards[3], boards.Boards[0]);
        Check.That(boards.CanRenameBoard(root) && boards.CanDeleteBoard(root) && boards.CanSeeRightsOf(root) && !boards.CanMoveBoard(root));
        Check.That(!boards.CanRenameBoard(inner) && !boards.CanDeleteBoard(inner) && !boards.CanSeeRightsOf(inner) && !boards.CanMoveBoard(inner) && !boards.CanShare(inner));
        Check.Same("Zeta", string.Join('|', boards.PlacesFor(ours).Order(StringComparer.Ordinal)));
        Check.Same(0, boards.PlacesFor(inner).Count());
        Check.Same("Alpha|Zeta", string.Join('|', boards.OwnBoards));
    }

    public void RenamedItIsOneRequestAndTheThreadStaysOpen()
    {
        using var stage = new Stage();
        var boards = Read(stage);
        Open(stage, "Shared by The-Workshop/Tools", "T1");
        var root = boards.Boards[2];
        boards.Rename(root, root.Name, _ => { });
        Check.Same(0, stage.Count<BoardRenameCommand>());
        boards.Rename(root, "Neighbours", _ => { });
        stage.Answer();
        Check.Same(1, stage.Count<BoardRenameCommand>());
        stage.Tell(new BoardChangedEvent());
        stage.Tell(new BoardsEvent([Shared[0], new("Neighbours", true, false, "The/Workshop", true), new("Neighbours/Tools", true, false, "The/Workshop", true), Shared[3]]));
        Check.Same("Neighbours/Tools", boards.SelectedBoard?.Path);
        stage.Tell(new ThreadsEvent("Neighbours/Tools", [Paul("Neighbours/Tools")], true, true, false));
        Check.That(boards.SelectedThread?.Id == "T1" && boards.IsReadOnlyHere);
        // Hidden, or unlinked: back to nothing, without a fuss.
        stage.Tell(new BoardsEvent([Shared[0]]));
        Check.That(boards is { SelectedBoard: null, SelectedThread: null, IsReadOnlyHere: false, SourceText: null });
    }

    public void AwayItIsSaidAndWhatIsKnownStays()
    {
        using var stage = new Stage();
        var boards = Read(stage);
        Open(stage, "Shared by The-Workshop/Tools", "T1");
        stage.Tell(new BoardChangedEvent("Shared by The-Workshop"));
        var before = stage.Count<BoardThreadsCommand>();
        stage.Tell(new BoardsEvent([.. Shared.Select(board => board.Origin is null ? board : board with { Available = false })]));
        Check.That(boards.Boards[2].IsAway && boards.Boards[3].IsAway && !boards.Boards[0].IsAway);
        Check.Same("Linked_Away(The/Workshop)", boards.SourceText);
        Check.Same("T1", boards.SelectedThread?.Id);
        // The threads of the branch are read again, and no others.
        Check.Same(2, stage.Count<BoardThreadsCommand>() - before);
        boards.PostShelf.Load();
        stage.Answer("link_unreachable");
        Check.Same("Linked_Away(The/Workshop)", boards.PostShelf.Problem);
        boards.SelectedBoard = boards.Boards[2];
        stage.Thread.Run();
        Check.Same("Linked_Away(The/Workshop)", boards.SourceText);
    }

    public void ManyChangesAreReadOnce()
    {
        using var stage = new Stage();
        Read(stage);
        stage.Answer();
        var before = stage.Count<BoardsOpenCommand>();
        for (var time = 0; time < 100; time++) stage.Tell(new BoardChangedEvent());
        Check.Same(1, stage.Count<BoardsOpenCommand>() - before);
        stage.Tell(new BoardsEvent(Shared));
        Check.Same(2, stage.Count<BoardsOpenCommand>() - before);
        stage.Tell(new BoardsEvent(Shared));
        Check.Same(2, stage.Count<BoardsOpenCommand>() - before);
    }

    public void ManyChangesElsewhereReadTheOpenThreadAgain()
    {
        using var stage = new Stage();
        var boards = Read(stage);
        Open(stage, There, "T1");
        var before = stage.Count<ThreadOpenCommand>();
        // Of another board: nothing to read again.
        stage.Tell(new BoardChangedEvent("Alpha"));
        stage.Tell(new BoardsEvent(Shared));
        Check.Same(0, stage.Count<ThreadOpenCommand>() - before);
        stage.Tell(new BoardChangedEvent("Shared by The-Workshop"));
        stage.Tell(new BoardsEvent(Shared));
        Check.Same(1, stage.Count<ThreadOpenCommand>() - before);
        Check.Same(2, boards.Posts.Count);
        stage.Tell(new ThreadPostsEvent("T1", [new("", "", "text", false, 0, []), new("P2", "Paul", "changed", false, 6, [], Author: "The/Workshop")], true, true, false));
        Check.Same("text|changed", string.Join('|', boards.Posts.Select(post => post.Text)));
    }

    public void AReactionElsewhereIsAskedForAgain()
    {
        using var stage = new Stage();
        var boards = Read(stage);
        Open(stage, "Shared by The-Workshop/Tools", "T1");
        foreach (var post in boards.Posts) post.Show();
        var before = stage.Count<ThreadReactionsCommand>();
        stage.Tell(new ThreadChangedEvent("changed", "T1", "Shared by The-Workshop/Tools", "planes", Author: "The/Workshop"));
        stage.Tell(new ThreadPostsEvent("T1", [new("", "", "text", false, 0, []), new("P2", "Paul", "more", false, 6, [], Author: "The/Workshop")], true, true, false));
        Check.Same(2, stage.Count<ThreadReactionsCommand>() - before);
    }

    public void SomeoneOfTheSameNameElsewhereIsSomeoneElse()
    {
        using var stage = new Stage();
        var boards = Read(stage);
        stage.Model.Preferences = stage.Model.Preferences with { Tidings = new([Happening.Posted], [], []) };
        stage.Model.IsActive = false;
        List<string> told = [];
        stage.Model.Notices.Raised += notice => told.Add(notice.Title);
        var nick = stage.Server.CurrentNick;
        boards.MarkAllRead();
        stage.Tell(new ThreadChangedEvent("replied", "T1", "Shared by The-Workshop/Tools", "planes", nick, 1, "P9", 90_000, Author: "The/Workshop"));
        stage.Thread.Advance(2);
        Check.Same(1, boards.Unread);
        Check.That(told.Count == 1 && told[0].StartsWith($"{nick} · The/Workshop", StringComparison.Ordinal), string.Join('|', told));
        // The threads of a board that has just come are not told one by one.
        stage.Tell(new ThreadChangedEvent("added", "T7", "Shared by B/New", "old", "Ann", Summary: new("T7", "Shared by B/New", "old", "Ann", false, 0, 1, Author: "B"), Author: "B"));
        stage.Thread.Advance(2);
        Check.Same(1, told.Count);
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
        Go(() => server.Section = Section.Boards);
        var (links, boards) = (server.Administration.Links, server.Boards);
        Check.That(links is { IsAllowed: true, HasAny: true, HasInvitations: true } && links.Offers.Count == 1);
        Check.Same(4, boards.Boards.Count(item => item.IsShared));
        Go(() => boards.SelectedBoard = boards.Boards.First(item => item.Name == "Tools"));
        Check.Same(2, boards.Threads.Count);
        Go(() => boards.Delete(boards.Boards.First(item => item.IsShareRoot), _ => { }));
        Check.That(boards.SelectedBoard is null && boards.Boards.All(item => !item.IsShared) && links.Offers.Count == 2);
        Go(() => links.Show(links.Offers.First(one => one.Name == "The Workshop"), _ => { }));
        Check.Same(4, boards.Boards.Count(item => item.IsShared));
        Go(() => links.Unlink(links.All.First(one => one.Name == "The Workshop"), _ => { }));
        Check.That(boards.Boards.All(item => !item.IsShared) && links.All.Count == 2);
        var draft = links.NewAcceptance();
        Go(() => { draft.Text = DemoBridge.DemoCode; draft.Accept(); });
        Check.That(draft.IsDone && links.All.Any(one => one.Name == "Harbour Tapes"));
    }
}
