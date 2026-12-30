using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>The address a server gives to be linked to: "wired3://example.org/?invite=…". It connects to nothing: it is accepted, on a server one runs.</summary>
public static partial class InvitationLink
{
    [GeneratedRegex(@"^\s*wired3?:[^\s#]*[?&]invite=", RegexOptions.IgnoreCase, 100)] private static partial Regex Shape();

    /// <summary>Whether it is written as one. What it holds is for the library to say.</summary>
    public static bool Is(string text)
    {
        if (text.Length > WiredLink.Longest) return false;
        try { return Shape().IsMatch(text); } catch (RegexMatchTimeoutException) { return false; }
    }
}

/// <summary>A server this one is linked to.</summary>
public sealed class LinkedServerModel(ServerModel server, LinkedServer link)
{
    public string Id => link.Id;
    public string Name => link.Name;
    public string Address => link.Address;
    public bool IsLinked => link.State == "connected";
    public bool IsApart => !IsLinked;
    public string StateText => server.Texts[link.State switch { "connected" => "Linked_StateLinked", "unreachable" => "Linked_StateAway", "refused" => "Linked_StateRefused", _ => "Linked_StateOther" }];
    /// <summary>What to know, or to do, when it is not linked. Null when there is nothing to say.</summary>
    public string? Advice => link.State switch { "connected" => null, "unreachable" => server.Texts["Linked_AdviceAway"], "refused" => server.Texts.Format("Linked_AdviceRefused", Name), _ => server.Texts.Format("Linked_AdviceOther", Name) };
    public bool HasAdvice => Advice is not null;

    internal IReadOnlyList<string> SharedBoards => link.SharedBoards ?? [];
    /// <summary>The boards of this server it can read.</summary>
    public string SharedText => SharedBoards.Count + SharedChats.Count + SharedFolders.Count == 0 ? server.Texts["Linked_SharesNothing"]
        : server.Texts.Format("Linked_SharedWith", string.Join(", ", SharedBoards.Select(path => path.Replace("/", " › ", StringComparison.Ordinal)).Concat(SharedChats.Select(name => server.Texts.Format("Linked_ChatNamed", name))).Concat(SharedFolders.Select(path => server.Texts.Format("Linked_FolderNamed", path.Trim('/').Replace("/", " › ", StringComparison.Ordinal))))));
    internal IReadOnlyList<string> SharedFolders => link.SharedFolders ?? [];
    private IReadOnlyList<string> OfferedFolders => link.OfferedFolders ?? [];
    internal IReadOnlyList<string> SharedChats => link.SharedChats ?? [];
    private IReadOnlyList<string> OfferedChats => link.OfferedChats ?? [];
    public string UnlinkText => server.Texts.Format("Linked_UnlinkNamed", Name);

    internal bool IsShown => link.Shown;
    /// <summary>It shares things that nobody sees here yet.</summary>
    public bool HasOffer => !link.Shown && (link.Offered > 0 || OfferedChats.Count > 0 || link.OfferedFolderCount > 0);
    public string OfferText
    {
        get
        {
            var texts = server.Texts;
            List<string> names = [.. link.OfferedBoards ?? [], .. OfferedChats.Select(name => texts.Format("Linked_ChatNamed", name)), .. OfferedFolders.Select(name => texts.Format("Linked_FolderNamed", name))];
            var what = OfferedChats.Count > 0 || link.OfferedFolderCount > 0 ? texts.Format(names.Count > 0 ? "Linked_OffersChats" : "Linked_OffersSome", Name) : link.Offered == 1 ? texts.Format("Linked_OffersOne", Name) : texts.Format("Linked_Offers", Name, link.Offered);
            return $"{what}{(names.Count > 0 ? texts.Format("Linked_OfferNames", string.Join(", ", names)) : ".")} {texts["Linked_OfferHidden"]}";
        }
    }
    internal string Fingerprint => link.Fingerprint;
    /// <summary>Without its lists, which are compared by what they hold.</summary>
    private static LinkedServer Alone(LinkedServer one) => one with { SharedBoards = null, OfferedBoards = null, SharedChats = null, OfferedChats = null, SharedFolders = null, OfferedFolders = null };
    internal bool IsSame(LinkedServer other) => Alone(link) == Alone(other)
        && SharedChats.SequenceEqual(other.SharedChats ?? []) && SharedFolders.SequenceEqual(other.SharedFolders ?? []) && OfferedFolders.SequenceEqual(other.OfferedFolders ?? []) && OfferedChats.SequenceEqual(other.OfferedChats ?? []) && SharedBoards.SequenceEqual(other.SharedBoards ?? []) && (link.OfferedBoards ?? []).SequenceEqual(other.OfferedBoards ?? []);
    public override string ToString() => $"{Name}, {Address}, {StateText}, {SharedText}";
}

/// <summary>An invitation nobody has accepted yet. Its code was given once: it cannot be shown again.</summary>
public sealed class InvitationModel(ServerModel server, ServerInvitation invitation)
{
    public string Id => invitation.Id;
    public string Detail
    {
        get
        {
            var left = DateTimeOffset.FromUnixTimeMilliseconds(invitation.Expires) - server.Clock.GetUtcNow();
            var created = server.ShortTime(DateTimeOffset.FromUnixTimeMilliseconds(invitation.Created));
            return left < TimeSpan.FromHours(1) ? server.Texts.Format("Linked_InvitationSoon", created) : server.Texts.Format("Linked_Invitation", created, (int)left.TotalHours);
        }
    }
    public override string ToString() => Detail;
}

/// <summary>The other servers this one is linked to, for who runs it.</summary>
public sealed class LinkedServersModel : Observable
{
    private readonly ServerModel server;
    /// <summary>Those that were there the last time. Null before the first answer: nothing is new then.</summary>
    private HashSet<string>? known;
    private bool isAsking, mustAskAgain;

    internal LinkedServersModel(ServerModel server)
    {
        this.server = server;
        Shelf = new(server, "Linked_None", Ask);
    }

    public Shelf Shelf { get; }
    public LongList<LinkedServerModel> All { get; } = [];
    public LongList<LinkedServerModel> Offers { get; } = [];
    public LongList<InvitationModel> Invitations { get; } = [];
    public bool HasAny => All.Count > 0;
    public bool HasInvitations => Invitations.Count > 0;
    public string About => server.Texts.Format("Linked_About", server.ServerName);

    /// <summary>Only on a server that knows how, and for who may change its settings.</summary>
    public bool IsAllowed => server.IsOnline && server.KnowsLinks && server.May("wired.account.settings.set_settings");

    internal void Begin() { if (IsAllowed) Shelf.Shown(); }

    private void Ask()
    {
        if (isAsking) { mustAskAgain = true; return; }
        isAsking = true;
        server.Ask(new LinksListCommand(), problem =>
        {
            isAsking = false;
            if (problem is not null) Shelf.Failed(problem);
            if (!mustAskAgain) return;
            mustAskAgain = false;
            if (IsAllowed) Shelf.Load();
        });
    }

    /// <summary>Asked at once, on screen or not: who accepted is told, and a board can be shared from its menu.</summary>
    internal void LinksChanged() { if (IsAllowed) Shelf.Load(); }

    internal void Apply(LinksEvent e)
    {
        var former = All.ToDictionary(one => one.Id, StringComparer.OrdinalIgnoreCase);
        // What did not change stays the same line: the page does not move under the eyes.
        List<LinkedServerModel> now = [.. e.Links.OrderBy(link => link.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(link => link.Created)
            .Select(link => former.GetValueOrDefault(link.Id) is { } same && same.IsSame(link) ? same : new LinkedServerModel(server, link))];
        if (!now.SequenceEqual(All)) { All.Replace(now); Offers.Replace(now.Where(one => one.HasOffer)); }
        // Both sides see at once what the other shares: a new one was invited here when an invitation goes as it comes.
        var isUsed = Invitations.Any(one => e.Invitations.All(left => left.Id != one.Id));
        Invitations.Replace(e.Invitations.OrderBy(one => one.Created).Select(one => new InvitationModel(server, one)));
        if (known is { } before && isUsed) foreach (var one in now.Where(one => !before.Contains(one.Id))) server.App.Announce(server.Texts.Format("Linked_Accepted", one.Name, one.Address), server);
        known = now.Select(one => one.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Shelf.Loaded(All.Count + Invitations.Count > 0);
        Refresh();
    }

    private InviteDraft? inviting;
    /// <summary>For the address of this server, as others see it.</summary>
    public InviteDraft NewInvitation() => inviting = new(server);
    internal void Apply(LinksInvitedEvent e) => inviting?.Given(e);

    public void Cancel(InvitationModel invitation, Action<string?> then) => Do(new LinksCancelCommand(invitation.Id), then);
    public void Show(LinkedServerModel link, Action<string?> then) => Do(new LinksShowCommand(link.Id), then);
    /// <summary>All it shares: boards, chats and folders.</summary>
    public void Hide(LinkedServerModel link, Action<string?> then) => Do(new LinksHideCommand(link.Id), then);
    public void Unlink(LinkedServerModel link, Action<string?> then) => Do(new LinksUnlinkCommand(link.Id), then);

    /// <summary>Read again whatever the answer: refused, it is often because it changed meanwhile.</summary>
    private void Do(BridgeCommand command, Action<string?> then) => server.Ask(command, problem =>
    {
        LinksChanged();
        then(problem);
    });

    /// <summary>To paste an invitation in.</summary>
    public AcceptDraft NewAcceptance() => new(server.App, [server], "");

    internal void ConnectionLost()
    {
        (isAsking, mustAskAgain) = (false, false);
        Shelf.Expire();
        Refresh();
    }

    internal void Refresh()
    {
        foreach (var name in new[] { nameof(IsAllowed), nameof(HasAny), nameof(HasInvitations), nameof(About) }) Changed(name);
        server.SectionsChanged();
    }
}

/// <summary>Where this server is to be found by the others. It does not know it itself.</summary>
public static class OwnAddress
{
    /// <summary>One that only leads here from the same house, or from the same computer.</summary>
    public static bool IsLocal(string address)
    {
        if (ServerDraft.Parse(address) is not { } place) return false;
        var host = place.Host;
        if (host == "localhost" || host.EndsWith(".local", StringComparison.Ordinal) || host.EndsWith(".localhost", StringComparison.Ordinal)) return true;
        if (!IPAddress.TryParse(host, out var number) || number.AddressFamily != AddressFamily.InterNetwork) return false;
        var bytes = number.GetAddressBytes();
        return bytes is [127 or 10, ..] or [192, 168, ..] or [172, >= 16 and <= 31, ..] or [169, 254, ..] or [0, ..];
    }
}

/// <summary>An invitation being made: first the address of this server, then the code, which is given once.</summary>
public sealed class InviteDraft : Observable
{
    private readonly ServerModel server;
    private LinksInvitedEvent? given;
    private string address;
    private bool isMaking;

    internal InviteDraft(ServerModel server) => (this.server, address) = (server, server.Address);

    public string Address { get => address; set { if (Set(ref address, value)) Tell(); } }
    public string? Warning => OwnAddress.IsLocal(address) ? server.Texts["Linked_LocalAddress"] : null;
    public bool HasWarning => Warning is not null;
    public bool CanMake => !isMaking && given is null && ServerDraft.Parse(address) is not null;
    public string? Problem { get; private set; }

    public bool IsMade => given is not null;
    public string Code => given?.Code ?? "";
    public string Link => given?.Url ?? "";
    public string Notes => string.Join("\n", server.Texts["Linked_InviteOnce"], server.Texts.Format("Linked_InviteIdentity", server.ServerName), server.Texts["Linked_InviteSharesNothing"]);

    public void Make()
    {
        if (!CanMake) return;
        (isMaking, Problem) = (true, null);
        Tell();
        server.Ask(new LinksInviteCommand(address.Trim()), problem =>
        {
            isMaking = false;
            Problem = problem ?? (given is null ? server.Reason("invalid_answer") : null);
            Tell();
            if (problem is null) server.Administration.Links.LinksChanged();
        });
    }

    internal void Given(LinksInvitedEvent e) { if (isMaking) { given = e; Tell(); } }

    public void Cancel(Action<string?> then)
    {
        if (given is null) return;
        server.Ask(new LinksCancelCommand(given.Invitation.Id), problem =>
        {
            server.Administration.Links.LinksChanged();
            then(problem);
        });
    }

    private void Tell() { foreach (var name in new[] { nameof(Warning), nameof(HasWarning), nameof(CanMake), nameof(Problem), nameof(IsMade), nameof(Code), nameof(Link) }) Changed(name); }
}

/// <summary>An invitation of another server, to be accepted on one that the user runs.</summary>
public sealed class AcceptDraft : Observable
{
    private readonly AppModel app;
    private InvitationAnswer read = new();
    private ServerModel server;
    private string text = "", address;
    private bool isTouched;

    /// <param name="servers">Those that can accept it: at least one.</param>
    internal AcceptDraft(AppModel app, IReadOnlyList<ServerModel> servers, string text)
    {
        (this.app, Servers, server, address) = (app, servers, servers[0], servers[0].Address);
        // From a link, there is nothing to paste.
        (IsFromLink, Text) = (text.Length > 0, text);
    }

    private ITexts Texts => app.Texts;
    public bool IsFromLink { get; }
    /// <summary>More than one of them could be linked: which one is asked.</summary>
    public IReadOnlyList<ServerModel> Servers { get; }
    public bool HasChoice => Servers.Count > 1;
    public ServerModel Server
    {
        get => server;
        set
        {
            if (value is null || !Set(ref server, value)) return;
            if (!isTouched) { address = value.Address; Changed(nameof(Address)); }
            Tell();
        }
    }

    /// <summary>The code, or the link. It is read as it is written, and nothing is sent.</summary>
    public string Text
    {
        get => text;
        set
        {
            if (!Set(ref text, value)) return;
            read = value.Trim().Length == 0 ? new() : app.Bridge.Read(new(value));
            Problem = null;
            Tell();
        }
    }

    public bool IsRead => read.Name is not null;
    public bool IsOwn => IsRead && IsOf(server, read);
    public bool ShowsWho => IsRead && !IsOwn;
    public string? TextProblem => text.Trim().Length == 0 ? null : !IsRead ? Texts["Linked_CodeDamaged"] : IsOwn ? Texts.Format("Linked_CodeOwn", server.ServerName) : null;
    public string Name => read.Name ?? "";
    public string Place => read.Address ?? "";
    public string Fingerprint => TrustQuestion.Grouped(read.Fingerprint ?? "", Texts);
    public string PostQuantumFingerprint => TrustQuestion.Grouped(read.PostQuantumFingerprint ?? "", Texts);
    public string Title => ShowsWho ? Texts.Format("Linked_AcceptTitle", Name, server.ServerName) : Texts["Linked_AcceptBlank"];
    public string Consequence => Texts.Format("Linked_Consequence", Name);

    /// <summary>Where the other one calls back.</summary>
    public string Address { get => address; set { if (Set(ref address, value)) { isTouched = true; Tell(); } } }
    public string? Warning => OwnAddress.IsLocal(address) && !OwnAddress.IsLocal(Place) ? Texts["Linked_LocalAddress"] : null;
    public bool HasWarning => Warning is not null;

    public bool IsWaiting { get; private set; }
    public bool IsDone { get; private set; }
    public string? Problem { get; private set; }
    public bool CanAccept => ShowsWho && !IsWaiting && !IsDone && server.IsOnline && ServerDraft.Parse(address) is not null;
    public bool CanChange => !IsWaiting;

    private bool isClosed;
    /// <summary>The window was closed: what comes of it is still told.</summary>
    public void Closed() { isClosed = true; app.Answered(this); }

    /// <summary>The other server calls this one back: it may take minutes, and nothing waits for it.</summary>
    public void Accept()
    {
        if (!CanAccept) return;
        var (asked, name) = (server, Name);
        (IsWaiting, Problem) = (true, null);
        Tell();
        asked.AskWithCode(new LinksAcceptCommand(text.Trim(), address.Trim()), code =>
        {
            (IsWaiting, IsDone) = (false, code is null);
            Problem = code is null ? null : Reason(asked, code, name);
            Tell();
            if (Problem is not null) { if (isClosed) app.Tell(Problem, asked); return; }
            asked.Administration.Links.LinksChanged();
            app.Announce(Texts.Format("Linked_Done", name, asked.ServerName), asked);
        });
    }

    /// <summary>What went wrong, and what to do.</summary>
    private string Reason(ServerModel asked, string code, string name) => code switch
    {
        "invitation_used" or "invitation_expired" or "invitation_cancelled" or "invitation_invalid" or "link_unreachable" or "link_identity_mismatch" or "link_server_too_old" => Texts.Format($"LinkedFault_{code}", name),
        "link_callback_failed" => Texts.Format("LinkedFault_link_callback_failed", name, address.Trim()),
        "invalid_address" => Texts["LinkedFault_invalid_address"],
        _ => asked.Reason(code),
    };

    internal static bool IsOf(ServerModel server, InvitationAnswer invitation) => Plain(invitation.Fingerprint) is { Length: > 0 } theirs && theirs == Plain(server.RawFingerprint);
    private static string Plain(string? fingerprint) => string.Concat((fingerprint ?? "").Where(char.IsAsciiLetterOrDigit)).ToUpper(CultureInfo.InvariantCulture);

    private void Tell()
    {
        foreach (var name in new[] { nameof(IsRead), nameof(IsOwn), nameof(ShowsWho), nameof(TextProblem), nameof(Name), nameof(Place), nameof(Fingerprint), nameof(PostQuantumFingerprint), nameof(Title), nameof(Consequence),
                                     nameof(Warning), nameof(HasWarning), nameof(IsWaiting), nameof(IsDone), nameof(Problem), nameof(CanAccept), nameof(CanChange) }) Changed(name);
    }
}

public sealed partial class AppModel
{
    /// <summary>How long an invitation waits for the servers to be connected: Wired may have been started for it.</summary>
    private const int LongestWait = 20;

    /// <summary>An invitation that waits for an answer, as <see cref="Link"/>.</summary>
    public AcceptDraft? Invitation { get; private set; }
    public event Action<AcceptDraft>? InvitationAsked;
    internal void Answered(AcceptDraft draft) { if (Invitation == draft) Invitation = null; }

    /// <summary>An invitation was clicked: nothing is sent, the question is asked on a server the user runs.</summary>
    /// <returns>False when no window comes forward for it.</returns>
    public bool FollowInvitation(string address) => FollowInvitation(address, 0);

    private bool FollowInvitation(string address, int waited)
    {
        // Another one was clicked, or Wired is closing.
        if (isOver || !CanConnect || Invitation is not null) return false;
        var invitation = Bridge.Read(new(address));
        if (invitation.Name is null && Bridge is not LateBridge { IsThere: false }) { Tell(Texts["Linked_LinkDamaged"]); return false; }
        List<ServerModel> run = [.. Servers.Where(server => server.Administration.Links.IsAllowed)];
        List<ServerModel> able = [.. run.Where(server => !AcceptDraft.IsOf(server, invitation))];
        if (able.Count == 0)
        {
            // The rights of the account come a little after the connection.
            var isComing = Bridge is LateBridge { IsThere: false } || Servers.Any(server => server.State is ServerState.Connecting || server is { IsOnline: true, HasRights: false });
            if (waited < LongestWait && isComing) { Thread.PostAfter(TimeSpan.FromSeconds(1), () => FollowInvitation(address, waited + 1)); return false; }
            Tell(run.Count > 0 ? Texts.Format("Linked_CodeOwn", run[0].ServerName) : Texts["Linked_NoServer"]);
            return false;
        }
        // The one on screen first.
        Invitation = new(this, [.. able.OrderByDescending(server => server == Current)], address);
        InvitationAsked?.Invoke(Invitation);
        return true;
    }
}

// Sharing a board

/// <summary>A linked server, to be ticked.</summary>
public sealed class ShareChoice(LinkedServerModel link, bool isChosen, Action changed) : Observable
{
    public string Id => link.Id;
    public string Name => link.Name;
    public string Detail => link.IsLinked ? link.Address : $"{link.Address} · {link.StateText}";
    public bool IsChosen { get; set { if (Set(ref field, value)) changed(); } } = isChosen;
    public override string ToString() => $"{Name}, {Detail}";
}

/// <summary>With whom a board, a public chat or a folder is shared, as it is being chosen.</summary>
public sealed class ShareDraft : Observable
{
    /// <summary>More boards than that inside one are not looked at one by one.</summary>
    private const int MostLooked = 200;
    private readonly ServerModel server;
    private readonly BoardModel? board;
    private readonly ChatModel? chat;
    private readonly FileModel? folder;
    private readonly HashSet<string> before;
    private readonly List<string> apart = [];
    private readonly bool? wasWritable;
    private bool isPrivate, isSaving;

    /// <param name="isWritable">As it is on the server, or what it proposes. Null when it does not know of it.</param>
    internal ShareDraft(ServerModel server, BoardModel board, IReadOnlyList<string> links, bool? isWritable = null)
        : this(server, links, isWritable)
    {
        this.board = board;
        Look(new([board.Path, .. server.Boards.OwnBoards.Where(path => path.StartsWith(board.Path + "/", StringComparison.Ordinal)).Take(MostLooked)]));
    }

    internal ShareDraft(ServerModel server, ChatModel chat, IReadOnlyList<string> links, bool? isWritable = null) : this(server, links, isWritable) => this.chat = chat;

    /// <summary>To be read and downloaded only: there is nothing to say of writing.</summary>
    internal ShareDraft(ServerModel server, FileModel folder, IReadOnlyList<string> links, bool isPrivate) : this(server, links, null) => (this.folder, this.isPrivate) = (folder, isPrivate);

    private ShareDraft(ServerModel server, IReadOnlyList<string> links, bool? isWritable)
    {
        (this.server, wasWritable) = (server, isWritable);
        LetsWrite = isWritable == true;
        before = links.Where(id => server.Administration.Links.All.Any(link => link.Id.Equals(id, StringComparison.OrdinalIgnoreCase))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Choices = [.. server.Administration.Links.All.Select(link => new ShareChoice(link, before.Contains(link.Id), Tell))];
    }

    public string Title => server.Texts.Format("Linked_ShareTitle", board?.Name ?? chat?.Name ?? folder!.Name);
    public IReadOnlyList<ShareChoice> Choices { get; }
    private List<ShareChoice> Chosen => [.. Choices.Where(one => one.IsChosen)];

    /// <summary>The users of the other servers can write there too, whichever they are.</summary>
    public bool LetsWrite { get; set { if (Set(ref field, value)) Tell(); } }
    public bool HasWriting => wasWritable is not null;
    public bool CanLetWrite => Chosen.Count > 0;

    /// <summary>What it means for those who are ticked.</summary>
    public string Consequence => folder is not null ? Chosen is [var alone] ? server.Texts.Format("Linked_ShareFolderOne", alone.Name) : server.Texts["Linked_ShareFolderMany"] : chat is not null ? Chosen is [var only] ? server.Texts.Format(LetsWrite ? "Linked_ShareChatOneWriting" : "Linked_ShareChatOne", only.Name) : server.Texts[LetsWrite ? "Linked_ShareChatManyWriting" : "Linked_ShareChatMany"] : (Chosen, LetsWrite) switch
    {
        ([var one], true) => server.Texts.Format("Linked_ShareOneWriting", one.Name),
        ([var one], false) => server.Texts.Format("Linked_ShareOne", one.Name),
        (_, true) => server.Texts["Linked_ShareManyWriting"],
        _ => server.Texts["Linked_ShareMany"],
    };
    /// <summary>Closed to some: it is a choice to share it all the same.</summary>
    public string? PrivateText => isPrivate ? server.Texts[folder is not null ? "Linked_ShareFolderPrivate" : "Linked_SharePrivate"] : null;
    public bool HasPrivate => isPrivate;
    /// <summary>The boards inside that stay out of it, by name.</summary>
    public string? ApartText => apart.Count switch
    {
        0 => null, 1 => server.Texts.Format("Linked_ShareApart", apart[0]), _ => server.Texts.Format("Linked_ShareApartMany", string.Join(", ", apart.Take(5).Select(name => server.Texts.Format("Linked_Quoted", name))) + (apart.Count > 5 ? "…" : "")),
    };
    public bool HasApart => apart.Count > 0;

    /// <summary>Which boards everyone may read is asked one after the other: it is told as it comes.</summary>
    private void Look(Queue<string> left)
    {
        if (board is null || !server.Boards.CanSeeRights || !left.TryDequeue(out var path)) return;
        if (server.Boards.Boards.FirstOrDefault(item => item.Path == path) is not { } item) { Look(left); return; }
        server.Boards.ReadRights(item, (rights, _) =>
        {
            if (rights is { EveryoneRead: false }) { if (path == board.Path) isPrivate = true; else apart.Add(path[(board.Path.Length + 1)..].Replace("/", " › ", StringComparison.Ordinal)); Tell(); }
            Look(left);
        });
    }

    private bool HasSameLinks => before.SetEquals(Chosen.Select(one => one.Id));
    public bool CanSave => !isSaving && server.IsOnline && (!HasSameLinks || Chosen.Count > 0 && HasWriting && LetsWrite != wasWritable);
    public string SaveText => server.Texts[before.Count > 0 && Chosen.Count == 0 ? "Linked_ShareStop" : before.Count > 0 && HasSameLinks ? "Linked_ShareSave" : "Linked_Share"];

    public void Save(Action<string?> then)
    {
        if (!CanSave) return;
        isSaving = true;
        Tell();
        string[] links = [.. Chosen.Select(one => one.Id)];
        bool? writable = HasWriting ? LetsWrite : null;
        server.Ask(folder is not null ? new FolderShareCommand(folder.Path, links) : chat is not null ? new ChatShareCommand(chat.Id, links, writable) : new BoardShareCommand(board!.Path, links, writable), problem =>
        {
            isSaving = false;
            Tell();
            if (problem is null) server.Administration.Links.LinksChanged();
            then(problem);
        });
    }

    private void Tell() { foreach (var name in new[] { nameof(Consequence), nameof(PrivateText), nameof(HasPrivate), nameof(ApartText), nameof(HasApart), nameof(CanSave), nameof(SaveText), nameof(CanLetWrite) }) Changed(name); }
}

public sealed partial class BoardsModel
{
    private (string Path, Action<ShareDraft?, string?> Then)? sharesAsked;

    /// <summary>With whom it is shared is asked first.</summary>
    public void Share(BoardModel item, Action<ShareDraft?, string?> then)
    {
        sharesAsked = (item.Path, then);
        server.Ask(new BoardSharesCommand(item.Path), problem =>
        {
            if (sharesAsked is not { } asked || asked.Path != item.Path) return;
            sharesAsked = null;
            asked.Then(null, problem ?? server.Reason("invalid_answer"));
        });
    }

    internal void Apply(BoardSharesEvent e)
    {
        if (sharesAsked is not { } asked || asked.Path != e.Path) return;
        sharesAsked = null;
        if (Boards.FirstOrDefault(item => item.Path == e.Path) is { } item) asked.Then(new(server, item, e.Links, e.Writable), null); else asked.Then(null, server.Reason("board_not_found"));
    }

    /// <summary>In the window of its rights: closed to everyone, a shared board is no longer shared. Null when it is not.</summary>
    public string? SharedWarning(BoardModel item) =>
        item.IsShared || !server.Administration.Links.All.Any(link => link.SharedBoards.Contains(item.Path)) ? null : server.Texts["Linked_RightsWarning"];
}
