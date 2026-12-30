using System.Collections.ObjectModel;
using System.Globalization;
using Wired.Bridge;

namespace Wired.ViewModels;

public enum ServerState { Offline, Connecting, Online, Waiting, Asking, Problem }

/// <summary>What of a server is on screen.</summary>
public enum Section { Chat, Messages, Boards, Files, Administration, About }

/// <summary>What the server says of someone, line by line. Those it does not say are left out.</summary>
public sealed record PersonCard(string Nick, Portrait Portrait, IReadOnlyList<KeyValuePair<string, string>> Lines);

/// <summary>A server that does not show the identity it had. The user decides, when there is something to decide.</summary>
public sealed class TrustQuestion
{
    private readonly ServerModel server;

    internal TrustQuestion(ServerModel server, TrustQuestionEvent question)
    {
        this.server = server;
        Id = question.Question;
        CanAccept = question.CanAccept;
        Address = question.Address;
        Explanation = server.Texts.Format($"Trust_{question.Reason}", question.Address);
        Recorded = Grouped(question.Recorded, server.Texts);
        Shown = Grouped(question.Shown, server.Texts);
        RecordedPostQuantum = Grouped(question.RecordedPostQuantum, server.Texts);
        ShownPostQuantum = Grouped(question.ShownPostQuantum, server.Texts);
        IsPostQuantumChanged = question.RecordedPostQuantum != question.ShownPostQuantum;
    }

    internal string Id { get; }
    public string Address { get; }
    public bool CanAccept { get; }
    public string Explanation { get; }
    public string Recorded { get; }
    public string Shown { get; }
    public string RecordedPostQuantum { get; }
    public string ShownPostQuantum { get; }
    public bool IsPostQuantumChanged { get; }

    public void Accept() => server.Answer(this, isAccepted: true);
    public void Refuse() => server.Answer(this, isAccepted: false);

    /// <summary>By groups of four, to be read aloud and compared.</summary>
    internal static string Grouped(string fingerprint, ITexts texts) =>
        fingerprint.Length == 0 ? texts["Trust_None"] : string.Join(' ', fingerprint.Chunk(4).Select(group => new string(group)));
}

public sealed partial class ServerModel : Observable
{
    private readonly AppModel app;
    private readonly Dictionary<ulong, Action<string?>> requests = [];
    private SavedServer saved;
    private ulong session;
    private ServerState state;
    private string stateText;
    private string serverName = "", description = "", version = "", encryption = "";
    private byte[]? banner;
    private ServerPalette palette;
    private ChatModel? selectedChat;
    private TrustQuestion? question;
    private bool isIdentityNew;
    private readonly Dictionary<string, byte[]> icons = [];
    private readonly HashSet<uint> closedChats = [];
    private HashSet<string> privileges = [];
    private ServerEvent? about;
    private string? nick, status;
    private Section section;
    private Action<PersonCard?>? cardAsked;

    internal ServerModel(AppModel app, SavedServer saved, bool isTemporary = false)
    {
        (this.app, this.saved, IsTemporary) = (app, saved, isTemporary);
        palette = ServerPalette.Of(saved.Name);
        stateText = Texts["State_Offline"];
        HiddenPeople.Take(KeptHidden);
        Messages = new(this);
        Boards = new(this);
        Sharing = new(this);
        Transfers = new(this);
        (ChatSearch, MessageSearch) = (new(this, isPrivate: false), new(this, isPrivate: true));
        Files = new(this);
        Administration = new(this);
        Connect = new(Open, () => state is ServerState.Offline or ServerState.Problem or ServerState.Waiting);
        Reconnect = new(OpenAgain);
        Disconnect = new(Close, () => state is not ServerState.Offline and not ServerState.Problem);
    }

    internal ITexts Texts => app.Texts;
    internal IInterfaceThread Thread => app.Thread;
    internal TimeProvider Clock => app.Clock;
    internal HistoryKeeper History => app.History;
    internal uint UserId => about?.User ?? 0;
    /// <summary>That of this server, or that of the settings. "Wired" is what the bridge says for want of one.</summary>
    private string WantedNick => saved.Nick.Length > 0 ? saved.Nick : app.Preferences.Nick.Length > 0 ? app.Preferences.Nick : "Wired";
    private string WantedStatus => saved.Status.Length > 0 ? saved.Status : app.Preferences.Status;
    /// <summary>The one the others see, as the server tells it: an account may keep its own, whatever was asked for. Null when not connected.</summary>
    private string? nickInUse;
    internal string CurrentNick => nickInUse ?? nick ?? WantedNick;

    /// <summary>What the server says of the user themselves.</summary>
    internal void IsNamed(string now)
    {
        if (now.Length == 0) return;
        nickInUse = now;
        // Not the one that was asked for: said once, not at each connection.
        if (now == (nick ?? WantedNick) || !May("wired.account.user.cannot_set_nick") || toldNick == now) return;
        toldNick = now;
        Chat(1)?.Transcript.Notice(Texts.Format("Nick_Kept", now));
    }

    private string? toldNick;

    /// <summary>Why another nickname was not taken, and the one that stays.</summary>
    private string? NickProblem(string? code) => code switch
    {
        null => null,
        "permission_denied" => Texts.Format("Nick_Kept", CurrentNick),
        "invalid_message" or "empty" => Texts.Format("Nick_Unseen", CurrentNick),
        _ => Reason(code),
    };
    /// <summary>Where a text names the user, under the name they have now.</summary>
    internal Func<string, IReadOnlyList<TextPlace>> Naming()
    {
        var (bridge, named) = (app.Bridge, CurrentNick);
        return text => bridge.Find(new(text, named));
    }
    internal bool May(string privilege) => privileges.Contains(privilege);
    internal bool HasRights => privileges.Count > 0;
    internal byte[]? Icon(string? name) => name is not null ? icons.GetValueOrDefault(name) : null;
    internal byte[]? PersonIcon(uint? user) => user is null ? null : Everyone().FirstOrDefault(person => person.Id == user)?.Portrait.Picture;
    /// <summary>Once each, whatever the chats they are in.</summary>
    internal IEnumerable<PersonModel> Everyone() => Chats.SelectMany(chat => chat.People).DistinctBy(person => person.Id);
    /// <summary>The time alone for today, the day too before that.</summary>
    internal string ShortTime(DateTimeOffset time) =>
        time.ToLocalTime() is var local && local.Date == Clock.GetLocalNow().Date ? local.ToString("t", CultureInfo.CurrentCulture) : $"{local.ToString("d", CultureInfo.CurrentCulture)} {local.ToString("t", CultureInfo.CurrentCulture)}";
    public ConversationsModel Messages { get; }
    public BoardsModel Boards { get; }
    /// <summary>The cards of what is talked about in the chats and the messages.</summary>
    public Sharing Sharing { get; }
    public FilesModel Files { get; }
    public AdministrationModel Administration { get; }
    /// <summary>The servers this one knows, when it is a tracker. Null: not asked, or not told.</summary>
    public TrackerServersEvent? Tracked { get; private set; }
    internal event Action<string?>? TrackedTold;
    internal void AskTracked() => Ask(new TrackerListCommand(), problem => TrackedTold?.Invoke(problem));
    /// <summary>Connected for something else than to be there: nothing of it is kept, nor shown.</summary>
    internal event Action? StateTold;
    public TransfersModel Transfers { get; }
    public TalkSearch ChatSearch { get; }
    /// <summary>What a search of the boards or of the files gave, for Search Everywhere too.</summary>
    internal event Action<BridgeEvent>? Found;
    public TalkSearch MessageSearch { get; }
    public TransfersCenter AllTransfers => app.Transfers;
    public bool HasTransfers => Transfers.HasRunning;
    internal void TransfersChanged() => Changed(nameof(HasTransfers));
    /// <summary>A file, in its folder, on screen: asked for from the transfers, in another window or not.</summary>
    internal void ShowFile(string path)
    {
        app.Bring(this);
        Section = Section.Files;
        Files.Reveal(path);
    }
    /// <summary>Tells the user something, wherever they are in the window.</summary>
    public void Say(string text) => app.Tell(text, this);

    // Pictures and files of the messages
    internal PreviewCache Previews { get; } = new();
    /// <summary>The pictures asked for whole, to be seen large: they do not take the place of the small ones.</summary>
    internal HashSet<string> WholeAsked { get; } = [];
    internal bool IsMetered => app.IsMetered;
    internal Notices Notices => app.Notices;
    internal bool KeepsChats => app.Preferences.KeepsChats;
    internal bool ReplacesSmileys => app.Preferences.ReplacesSmileys;
    internal IReadOnlyList<WatchedWord> WatchedWords => app.Preferences.WatchedWords;
    internal AppModel App => app;
    private readonly Dictionary<string, List<WeakReference<AttachmentModel>>> attachments = [];

    internal IReadOnlyList<AttachmentModel> Joined(IReadOnlyList<Attachment> joined)
    {
        if (joined.Count == 0) return [];
        var made = joined.Select(attachment => new AttachmentModel(this, attachment)).ToList();
        if (attachments.Count > 2_000) foreach (var gone in attachments.Where(entry => entry.Value.TrueForAll(known => !known.TryGetTarget(out _))).Select(entry => entry.Key).ToList()) attachments.Remove(gone);
        foreach (var model in made)
        {
            if (!attachments.TryGetValue(model.Source.Id, out var known)) attachments[model.Source.Id] = known = [];
            known.Add(new(model));
        }
        return made;
    }

    private void Each(string id, Action<AttachmentModel> action)
    {
        foreach (var known in attachments.GetValueOrDefault(id) ?? []) if (known.TryGetTarget(out var model)) action(model);
    }

    private void Apply(AttachmentShownEvent e)
    {
        if (WholeAsked.Contains(e.Attachment)) { Previews.Keep(e.Attachment + "+", e.Data); return; }
        Previews.Keep(e.Attachment, e.Data);
        Each(e.Attachment, model => model.Shown());
    }
    public SavedServer Saved => saved;
    internal ulong Session => session;
    public string Name => saved.Name;
    public string Address => saved.Port == ServerDraft.DefaultPort ? saved.Host : $"{saved.Host}:{saved.Port}";
    public string Initials => InitialsOf(saved.Name);
    public ServerState State => state;
    public bool IsOnline => state == ServerState.Online;
    public bool IsBusy => state is ServerState.Connecting or ServerState.Waiting;
    public string StateText => stateText;
    /// <summary>What stands above the chat while the server is not there: the lines already read stay.</summary>
    public bool ShowsBanner => state != ServerState.Online && Chats.Count > 0;
    public bool ShowsEmpty => state != ServerState.Online && Chats.Count == 0;
    public string Description => description;
    public string Version => version;
    public string Encryption => encryption;
    public byte[]? Banner => banner;
    public ServerPalette Palette { get => palette; set => Set(ref palette, value); }
    public ObservableCollection<ChatModel> Chats { get; } = [];
    public TrustQuestion? Question { get => question; private set { if (Set(ref question, value)) { Changed(nameof(HasQuestion)); Changed(nameof(HasNews)); } } }
    public bool HasQuestion => question is not null;
    /// <summary>First contact: the identity was recorded, which is worth a line.</summary>
    public bool IsIdentityNew { get => isIdentityNew; set { if (Set(ref isIdentityNew, value)) Changed(nameof(HasNews)); } }
    public bool HasNews => HasQuestion || isIdentityNew || ShowsBanner || HasInvitation || mustChangePassword || isChangePending || ShowsProtocol;
    public Command Connect { get; }
    public Command Disconnect { get; }
    public int ChatUnread => Chats.Sum(chat => chat.Unread);
    public bool HasChatUnread => ChatUnread > 0;
    public bool HasMessageUnread => Messages.Unread > 0;
    public bool HasBoardUnread => Boards.Unread > 0;
    public int Unread => ChatUnread + Messages.Unread + Boards.Unread;
    public bool HasUnread => Unread > 0;
    // Those that name the user, until they are read
    public int ChatMentions => Chats.Sum(chat => chat.Mentions);
    public bool HasChatMentions => ChatMentions > 0;
    public bool HasBoardMentions => Boards.Mentions > 0;
    public int Mentions => ChatMentions + Boards.Mentions;
    public bool HasMentions => Mentions > 0;
    public string UnreadText => Unread > 99 ? "99+" : $"{Unread}";
    /// <summary>What a screen reader says of the lens.</summary>
    public string AccessibleName => (Mentions > 0 ? Texts.Format("Server_AccessibleMentions", Name, stateText, Unread, Mentions) : Unread > 0 ? Texts.Format("Server_AccessibleUnread", Name, stateText, Unread) : Texts.Format("Server_Accessible", Name, stateText)) + (IsTemporary ? $", {Texts["Server_Temporary"]}" : "") + (IsApart ? $", {Texts["Server_Apart"]}" : "");

    public ChatModel? SelectedChat
    {
        get => selectedChat;
        set
        {
            // A list that is being filled says for an instant that nothing is selected.
            if (value is null && Chats.Count > 0) return;
            if (!Set(ref selectedChat, value)) return;
            // Choosing a chat is wanting to be in it.
            if (value is not null && value.CanJoin) value.Join.Execute(null);
            app.ShownRead(this);
        }
    }

    public Section Section { get => section; set { Hidden(); if (!Set(ref section, value)) return; app.Step($"page {value}"); app.ShownRead(this); } }
    /// <summary>There is a choice to make: with one chat, no list.</summary>
    public bool HasSeveralChats => Chats.Count > 1;

    internal static string InitialsOf(string name)
    {
        var words = name.Split([' ', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries);
        return words.Length > 1 ? PersonModel.InitialOf(words[0]) + PersonModel.InitialOf(words[1]) : PersonModel.InitialOf(name);
    }

    internal bool IsShowing(Talk talk) => app.IsShowing(this) && (talk == selectedChat && section == Section.Chat || talk == Messages.Selected && section == Section.Messages);
    /// <summary>Even when another window is in front: one may keep an eye on it.</summary>
    internal bool IsWatchingActivity => IsWatchingAdministration && Administration.Part is AdministrationPart.Activity or AdministrationPart.Dashboard;
    internal bool IsWatchingAdministration => app.IsOnScreen(this) && section == Section.Administration;
    internal bool IsShowingBoards => app.IsShowing(this) && section == Section.Boards;

    internal void UnreadChanged()
    {
        foreach (var name in new[] { nameof(Unread), nameof(HasUnread), nameof(ChatUnread), nameof(HasChatUnread), nameof(HasMessageUnread), nameof(HasBoardUnread), nameof(ChatMentions), nameof(HasChatMentions), nameof(HasBoardMentions), nameof(Mentions), nameof(HasMentions) }) Changed(name);
        Messages?.Changes();
        Changed(nameof(UnreadText));
        Changed(nameof(AccessibleName));
        app.TellUnread();
    }

    /// <summary>To the next message that names the user: in the chat on screen, then in the others, then on the boards. False when there is none.</summary>
    public bool GoToMention()
    {
        if (section == Section.Chat && selectedChat?.Transcript.GoToMention() == true) return true;
        if (Chats.FirstOrDefault(chat => chat.Transcript.MentionsToSee.Count > 0) is { } other)
        {
            (SelectedChat, Section) = (other, Section.Chat);
            return other.Transcript.GoToMention();
        }
        if (!Boards.HasMentions) return false;
        Section = Section.Boards;
        Boards.GoToMention();
        return true;
    }

    // Connecting

    /// <summary>It has a window of its own, and is shown nowhere else.</summary>
    public bool IsApart { get; internal set { if (Set(ref field, value)) Changed(nameof(AccessibleName)); } }

    // Not one of the favourites

    /// <summary>Only for now: nothing of it is written, and it goes when Wired closes.</summary>
    public bool IsTemporary { get; private set; }
    /// <summary>In memory alone.</summary>
    internal byte[]? HeldPassword { get; private set; }
    internal void HoldPassword(byte[] password) => HeldPassword = password.Length > 0 ? password : null;

    /// <summary>Asked for by the user, connected or not.</summary>
    public void KeepAsFavourite() => app.Keep(this);

    internal void Kept()
    {
        (IsTemporary, HeldPassword) = (false, null);
        // What was said since is kept too.
        Messages.SaveAll();
        Boards.KeepMarks();
        Transfers.Keep();
        Changed(nameof(IsTemporary));
        Changed(nameof(AccessibleName));
    }

    internal void Open() => Open(forgets: false);

    /// <param name="forgets">Whatever identity it shows now is recorded.</param>
    internal void Open(bool forgets)
    {
        if (!app.CanConnect) return;
        if (session != 0)
        {
            if (isChangePending) { OpenAgain(); return; }
            Ask(new ConnectionRetryCommand());
            return;
        }
        byte[] password = IsTemporary ? [.. HeldPassword ?? []] : app.Secrets.Read(saved.SecretName) ?? [];
        try
        {
            SetState(ServerState.Connecting, Texts["State_Connecting"]);
            usedPassword = KeyOf(password);
            (opened, known) = (saved, (nick ?? WantedNick, status ?? WantedStatus));
            (IsChangePending, isPasswordPending) = (false, false);
            session = app.Bridge.OpenSession(new(saved.Host, saved.Port, saved.Login, CurrentNick, status ?? WantedStatus, saved.Reconnects, null, app.Preferences.Picture, forgets ? true : null), password);
            app.Opened(this);
            Messages.Restore();
        }
        catch (BridgeException error)
        {
            SetState(ServerState.Problem, Reason(error.Status == BridgeStatus.Busy ? "busy" : "failed"));
        }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(password);
        }
    }

    internal void Close()
    {
        if (session != 0)
        {
            app.Bridge.CloseSession(session);
            app.Closed(this);
            session = 0;
            Transfers.Closed();
        }
        opened = null;
        awaited = null;
        (IsChangePending, isPasswordPending) = (false, false);
        requests.Clear();
        coded.Clear();
        Question = null;
        Lost();
        SetState(ServerState.Offline, Texts["State_Offline"]);
    }

    private void Lost()
    {
        privileges = [];
        nickInUse = null;
        HiddenPeople.ForgetEverybodyPresent();
        MustChangePassword = false;
        invitations.Clear();
        InvitationsChanged();
        cardAsked?.Invoke(null);
        cardAsked = null;
        foreach (var chat in Chats) { chat.SaveHistory(); chat.ConnectionLost(); }
        Messages.ConnectionLost();
        Boards.ConnectionLost();
        Administration.ConnectionLost();
        Files.ConnectionLost();
        Sharing.ConnectionLost();
        Transfers.Refresh();
    }

    /// <summary>What the session was opened with. The settings of the server may have changed since.</summary>
    private SavedServer? opened;
    internal string UsedLogin => opened?.Login ?? saved.Login;
    private bool isChangePending;
    /// <summary>Another address, login or password was given: it serves at the next connection, or when the user says so.</summary>
    public bool IsChangePending { get => isChangePending; private set { if (Set(ref isChangePending, value)) Changed(nameof(HasNews)); } }

    /// <summary>With what was changed: another address leaves the former chats behind.</summary>
    public Command Reconnect { get; }

    private void OpenAgain()
    {
        var isElsewhere = opened is not null && (saved.Host != opened.Host || saved.Port != opened.Port || saved.Login != opened.Login);
        Close();
        if (isElsewhere) { Chats.Clear(); ListChats(); selectedChat = null; Changed(nameof(SelectedChat)); Changed(nameof(ShowsEmpty)); }
        Open();
    }

    /// <summary>The user changed the settings of the server. A connection that works is not cut for that.</summary>
    internal void Update(SavedServer now, string? password = null)
    {
        var (former, used) = (saved, opened ?? saved);
        saved = now;
        if (now.Nick != former.Nick) nick = null;
        if (now.Status != former.Status) status = null;
        if (banner is null) Palette = ServerPalette.Of(now.Name);
        HiddenMayHaveChanged();
        Changed(string.Empty);
        if (session == 0)
        {
            if (now.Host != former.Host || now.Port != former.Port || now.Login != former.Login) { Chats.Clear(); ListChats(); selectedChat = null; Changed(string.Empty); }
            return;
        }
        if (now.Reconnects != former.Reconnects) Ask(new ConnectionReconnectsCommand(now.Reconnects));
        TellIdentity();
        if (password is not null) isPasswordPending = !KeyOf(System.Text.Encoding.UTF8.GetBytes(password)).AsSpan().SequenceEqual(usedPassword);
        var isOther = now.Host != used.Host || now.Port != used.Port || now.Login != used.Login || isPasswordPending;
        if (isOther && !IsOnline) OpenAgain(); else IsChangePending = isOther;
    }

    private bool isPasswordPending;
    /// <summary>Of the password the session was opened with: enough to know it again, not to read it.</summary>
    private byte[] usedPassword = [];
    private readonly byte[] salt = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
    private byte[] KeyOf(byte[] password) => System.Security.Cryptography.HMACSHA256.HashData(salt, password);

    /// <summary>The name and the status the server was given last.</summary>
    private (string Nick, string Status) known;

    private void TellIdentity()
    {
        var now = (Nick: nick ?? WantedNick, Status: status ?? WantedStatus);
        if (now == known) return;
        // For a status alone, the nickname in use goes along: another one could be refused.
        var sent = now.Nick == known.Nick ? CurrentNick : now.Nick;
        known = now;
        AskWithCode(new IdentitySetCommand(sent, now.Status), code =>
        {
            if (code is null) { if (nickInUse is not null) nickInUse = sent; }
            else if (IsOnline) app.Tell(NickProblem(code)!, this);
        });
    }

    /// <summary><paramref name="then"/> gets null, or what to tell the user.</summary>
    internal void Ask(BridgeCommand command, Action<string?>? then = null)
    {
        var request = session == 0 ? 0 : app.Bridge.Send(session, command);
        if (request == 0) { then?.Invoke(Reason(session == 0 ? "not_connected" : "busy")); return; }
        if (then is not null) requests[request] = then;
    }

    private readonly Dictionary<ulong, Action<string?>> coded = [];

    /// <summary>As <see cref="Ask"/>, with the name of the error rather than what to tell: for what is decided by it.</summary>
    internal void AskWithCode(BridgeCommand command, Action<string?> then)
    {
        var request = session == 0 ? 0 : app.Bridge.Send(session, command);
        if (request == 0) { then(session == 0 ? "not_connected" : "busy"); return; }
        coded[request] = then;
    }

    // What is shared in the chats

    /// <summary>"host", or "host:port" when it is not the usual port: as a link said outside Wired names this server.</summary>
    public string LinkTo(SharedLink link) => (link with { Server = Address }).ToString();

    /// <summary>Shows what a link points to on this server: the post in the boards, the file in the files.</summary>
    public void Show(SharedLink link)
    {
        if (link.Path is { } path) { ShowFile(path.Length > 1 ? path.TrimEnd('/') : path); return; }
        if (link.Thread is not { } thread) return;
        app.Bring(this);
        Section = Section.Boards;
        Boards.Show(thread, link.Post, link.Board);
    }

    /// <summary>The settings changed: those who see the user see it at once.</summary>
    internal void PreferencesChanged(Preferences former)
    {
        var now = app.Preferences;
        if (!ReferenceEquals(now.SmartBoards, former.SmartBoards)) Boards.ListAgain();
        HiddenMayHaveChanged();
        if (session == 0) return;
        if (!(now.Picture ?? []).AsSpan().SequenceEqual(former.Picture)) Ask(new IdentityPictureCommand(now.Picture));
        // A name given here by a command, or kept for this server, is stronger.
        TellIdentity();
    }

    // Private chats

    private readonly List<Invitation> invitations = [];
    /// <summary>That of someone hidden waits, in case they are shown again.</summary>
    public Invitation? Invitation => invitations.Find(one => !Hides(one.Nick, user: one.User));
    public bool HasInvitation => Invitation is not null;
    public bool CanCreatePrivate => IsOnline && May("wired.account.chat.create_chats");
    public bool CanCreatePublic => IsOnline && May("wired.account.chat.create_public_chats");

    private void InvitationsChanged() { foreach (var name in new[] { nameof(Invitation), nameof(HasInvitation), nameof(HasNews) }) Changed(name); }

    internal void Answer(Invitation answered, bool isAccepted)
    {
        if (Invitation != answered) return;
        invitations.Remove(answered);
        InvitationsChanged();
        if (!HasInvitation) Notices.Remove(Notices.KeyOf(this, "invitation"));
        Ask(new ChatAnswerCommand(answered.Chat, answered.User, isAccepted), problem =>
        {
            if (problem is not null) app.Tell(problem, this);
            else if (isAccepted && Chat(answered.Chat) is { } joined) { SelectedChat = joined; Section = Section.Chat; }
        });
    }

    /// <summary>A private chat, on screen once it is made, with someone invited to it when one is given.</summary>
    public void CreatePrivate(PersonModel? guest = null)
    {
        var known = Chats.Select(chat => chat.Id).ToHashSet();
        Ask(new ChatCreateCommand(), problem =>
        {
            if (problem is not null) { app.Tell(problem, this); return; }
            if (Chats.LastOrDefault(chat => chat.IsPrivate && !known.Contains(chat.Id)) is not { } made) return;
            (SelectedChat, Section) = (made, Section.Chat);
            if (guest is not null) made.Invite(guest.Id, refused => { if (refused is not null) app.Tell(refused, this); });
        });
    }

    public void CreatePublic(string name, Action<string?> then) => Ask(new ChatCreateCommand(name.Trim()), then);

    // The password of the account

    private bool mustChangePassword;
    /// <summary>Accounts that come from an older server have to choose another password first.</summary>
    public bool MustChangePassword { get => mustChangePassword; private set { if (Set(ref mustChangePassword, value)) Changed(nameof(HasNews)); } }
    public bool CanChangePassword => IsOnline && UsedLogin != "guest" && (mustChangePassword || May("wired.account.account.change_password"));

    public void ChangePassword(string password, Action<string?> then) => Ask(new PasswordChangeCommand(password), problem =>
    {
        if (problem is null)
        {
            MustChangePassword = false;
            if (IsTemporary) HoldPassword(System.Text.Encoding.UTF8.GetBytes(password));
            else if (!app.Secrets.Write(saved.SecretName, System.Text.Encoding.UTF8.GetBytes(password))) app.Tell(Texts["App_PasswordNotSaved"], this);
        }
        then(problem);
    });

    // What the user asks

    /// <summary>For this session: what the server is told at the next start is in its settings.</summary>
    internal void Rename(string? newNick, string? newStatus, Action<string?> then)
    {
        var (wantedNick, wantedStatus) = (newNick ?? CurrentNick, newStatus ?? status ?? WantedStatus);
        AskWithCode(new IdentitySetCommand(wantedNick, wantedStatus), code =>
        {
            if (code is null)
            {
                if (newNick is not null) nick = newNick;
                if (nickInUse is not null) nickInUse = wantedNick;
                (status, known) = (wantedStatus, (nick ?? WantedNick, wantedStatus));
            }
            then(NickProblem(code));
        });
    }

    internal void Leave(ChatModel chat) => Ask(new ChatLeaveCommand(chat.Id), problem =>
    {
        // Back to the main chat: staying in front of one that was left would join it again.
        if (problem is null && selectedChat == chat && Chats.FirstOrDefault(other => other != chat && other.IsJoined) is { } main) SelectedChat = main;
    });

    /// <summary>A chat that the server has no more: its messages stay until the user closes it.</summary>
    public void CloseChat(ChatModel chat)
    {
        closedChats.Add(chat.Id);
        Chats.Remove(chat);
        ListChats();
        if (selectedChat == chat) { selectedChat = null; SelectedChat = Chats.FirstOrDefault(); }
        Changed(nameof(HasSeveralChats));
        UnreadChanged();
    }

    /// <summary>Opens the private conversation with someone of the list.</summary>
    public void WriteTo(PersonModel person) { if (person.CanBeWritten) Messages.Start(new ConversationOpenCommand(person.Id), problem => { if (problem is not null) app.Tell(problem, this); }); }

    /// <summary><paramref name="then"/> gets null when the server does not say.</summary>
    public void AskAbout(PersonModel person, Action<PersonCard?> then)
    {
        cardAsked = then;
        Ask(new PersonInfoCommand(person.Id), problem =>
        {
            if (problem is null) return;
            cardAsked = null;
            app.Tell(problem, this);
            then(null);
        });
    }

    private void Apply(PersonDetailsEvent e)
    {
        var lines = new List<KeyValuePair<string, string>>();
        void Line(string key, string value) { if (value.Length > 0) lines.Add(new(Texts[key], value)); }
        string Moment(long? time) => time is { } known ? DateTimeOffset.FromUnixTimeMilliseconds(known).ToLocalTime().ToString("g", CultureInfo.CurrentCulture) : "";
        if (e.Author is { } from) Line("Card_Server", Texts.Format("Linked_UserOf", from));
        Line("Card_Status", e.Status);
        Line("Card_Login", e.Login);
        Line("Card_Application", e.Application);
        Line("Card_System", e.System);
        Line("Card_Address", e.Host.Length > 0 && e.Host != e.Address ? $"{e.Address} ({e.Host})" : e.Address);
        Line("Card_Cipher", e.Cipher);
        Line("Card_Since", Moment(e.LoginTime));
        Line("Card_Active", Moment(e.IdleTime));
        cardAsked?.Invoke(new(e.Nick, new(e.Nick, PersonIcon(e.User)), lines));
        cardAsked = null;
    }

    /// <summary>The answer to /stats, from what the server already told.</summary>
    public string StatisticsText => about is null ? "" : Statistics();

    /// <summary>How long the server has been running.</summary>
    public string UpText
    {
        get
        {
            if (about is null) return "";
            var up = Clock.GetUtcNow() - DateTimeOffset.FromUnixTimeMilliseconds(about.StartTime);
            return Texts.Format("Stats_Up", up.TotalDays >= 1 ? Texts.Format("Stats_Days", (int)up.TotalDays, up.Hours) : Texts.Format("Stats_Hours", Math.Max(0, up.Hours), Math.Max(0, up.Minutes)));
        }
    }
    public ulong? FilesCount => about?.FilesCount;
    public ulong? FilesSize => about?.FilesSize;

    internal string Statistics()
    {
        if (about is null) return Texts["Talk_NotConnected"];
        var up = Clock.GetUtcNow() - DateTimeOffset.FromUnixTimeMilliseconds(about.StartTime);
        var lasted = up.TotalDays >= 1 ? Texts.Format("Stats_Days", (int)up.TotalDays, up.Hours) : Texts.Format("Stats_Hours", Math.Max(0, up.Hours), Math.Max(0, up.Minutes));
        return string.Join('\n', $"{ServerName} ({version})", Texts.Format("Stats_Up", lasted), Texts.Format("Stats_Files", about.FilesCount, SizeText(about.FilesSize)));
    }

    internal static string SizeText(ulong size)
    {
        var units = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fr" ? new[] { "o", "Ko", "Mo", "Go", "To", "Po" } : ["B", "KB", "MB", "GB", "TB", "PB"];
        var (value, unit) = ((double)size, 0);
        while (value >= 1000 && unit < units.Length - 1) (value, unit) = (value / 1000, unit + 1);
        return $"{value.ToString(value >= 100 || unit == 0 ? "0" : "0.#", CultureInfo.CurrentCulture)} {units[unit]}";
    }

    internal void NotSaved() => app.Tell(Texts["App_MessageNotSaved"], this);

    internal string Reason(string code) => Texts.Has($"Reason_{code}") ? Texts[$"Reason_{code}"] : Texts.Format("Reason_other", code);

    internal void Answer(TrustQuestion answered, bool isAccepted)
    {
        if (question != answered) return;
        Question = null;
        Ask(new TrustAnswerCommand(answered.Id, isAccepted));
    }

    /// <summary>The next connection records whatever the server shows then. Not in the middle of one.</summary>
    public bool CanForgetIdentity => state is not ServerState.Connecting && app.CanConnect;
    /// <summary>It goes on as it is: the next connection is the one that looks again.</summary>
    public bool ForgetsLater => IsOnline;

    public void ForgetIdentity()
    {
        if (!CanForgetIdentity) return;
        Question = null;
        if (session == 0) { Open(forgets: true); return; }
        var isLater = ForgetsLater;
        Ask(new TrustForgetCommand(), problem =>
        {
            if (isLater) { if (problem is null) IsIdentityForgotten = true; else app.Tell(problem, this); }
            else if (problem is null) Ask(new ConnectionRetryCommand());
            else SetState(ServerState.Problem, problem);
        });
    }

    public bool IsIdentityForgotten { get; private set { if (Set(ref field, value)) Changed(nameof(IdentityText)); } }

    // What the server says of itself

    public string SystemText => about?.System ?? "";
    /// <summary>The identity this connection was accepted with, to be compared with the one its owner gives.</summary>
    public string Fingerprint => about?.Fingerprint is { Length: > 0 } print ? TrustQuestion.Grouped(print, Texts) : "";
    public string PostQuantumFingerprint => about?.PostQuantumFingerprint is { Length: > 0 } print ? TrustQuestion.Grouped(print, Texts) : "";
    public bool HasFingerprint => Fingerprint.Length > 0;
    public bool HasPostQuantumFingerprint => PostQuantumFingerprint.Length > 0;
    public string IdentityText => Texts[IsIdentityForgotten ? "Identity_Forgotten" : HasFingerprint ? "Identity_Verified" : "Identity_None"];
    /// <summary>The words of the protocol: each side may know some that the other does not.</summary>
    public string Protocol => about is not { ProtocolVersion: { Length: > 0 } theirs } ? "" : IsOtherProtocol ? Texts.Format("Protocol_Both", theirs, about.OwnVersion!) : theirs;
    private bool IsOtherProtocol => about is { ProtocolVersion: { Length: > 0 } theirs, OwnVersion: { Length: > 0 } ours } && theirs != ours;
    /// <summary>Whether this server can be linked to others.</summary>
    internal bool KnowsLinks => System.Version.TryParse(about?.ProtocolVersion, out var number) && number >= new System.Version(3, 6);
    /// <summary>As the server gives it, to be compared. Empty when it has none.</summary>
    internal string RawFingerprint => about?.Fingerprint ?? "";
    /// <summary>Until beta 28, before 3.5, the servers kept the limits of the transfers and did nothing of them.</summary>
    internal bool AppliesLimits => about?.ProtocolVersion is not { Length: > 0 } theirs || !System.Version.TryParse(theirs, out var number) || number >= new System.Version(3, 5);
    public bool HasOlderKeys => about?.OlderKeys == true;
    /// <summary>Once for each version, and until the user closes it.</summary>
    public bool ShowsProtocol { get; set { if (Set(ref field, value)) Changed(nameof(HasNews)); } }
    public string ProtocolText => about is { ProtocolVersion: { } theirs, OwnVersion: { } ours } ? Texts.Format("Protocol_Other", theirs, ours) : "";
    private string? toldProtocol;

    // A file asked for by an address

    private (string Path, string Folder, DateTimeOffset Until)? awaited;

    /// <summary>Once the server is there. If it takes long, the user has gone on to something else: nothing comes by surprise.</summary>
    internal void FetchFrom(string path, string folder)
    {
        awaited = (path, folder, Clock.GetUtcNow().AddMinutes(2));
        if (IsOnline) FetchAwaited();
    }

    private void FetchAwaited()
    {
        if (awaited is not { } wanted) return;
        awaited = null;
        if (Clock.GetUtcNow() > wanted.Until) return;
        app.Selected = this;
        Section = Section.Files;
        void Found(FolderModel place, FileModel file)
        {
            Files.Revealed -= Found;
            // Not there when it was asked for: it must not come another day, when the user shows it themselves.
            if (!Paths.AreSame(file.Path, wanted.Path) || Clock.GetUtcNow() > wanted.Until) return;
            // A whole folder is only shown: what is in it was not said.
            if (file.IsFolder) return;
            if (file.CanDownload) Files.Download([file], wanted.Folder); else app.Tell(Reason("permission_denied"), this);
        }
        Files.Revealed += Found;
        Files.Reveal(wanted.Path);
    }

    // What the bridge tells

    internal void Apply(BridgeEvent received)
    {
        switch (received)
        {
            case ConnectionEvent e: Apply(e); break;
            case ServerEvent e: Apply(e); break;
            case TrustQuestionEvent e: Question = new(this, e); app.Asks(this); break;
            case TrustRecordedEvent { Fingerprint.Length: > 0 }: IsIdentityNew = true; break;
            case PrivilegesEvent e: Apply(e); break;
            case IconEvent e: if (icons.Count < 5_000) icons[e.Id] = e.Data; break;
            case PersonDetailsEvent e: Apply(e); break;
            case ConversationEvent e: Messages.Apply(e); break;
            case ConversationMessageEvent e: Messages.Apply(e); break;
            case AbsentEvent e: Messages.Apply(e); break;
            case BoardsEvent e: Boards.Apply(e); break;
            case BoardChangedEvent e: Boards.Apply(e); break;
            case ThreadsEvent e: Boards.Apply(e); break;
            case ThreadPostsEvent e: Sharing.Apply(e); Boards.Apply(e); break;
            case ThreadChangedEvent e: Boards.Apply(e); break;
            case FilesEvent e: Sharing.Apply(e); Files.Apply(e); break;
            case FilesChangedEvent e: Files.Apply(e); break;
            case FilesInfoEvent e: Sharing.Apply(e); Files.Apply(e); break;
            case FilesFoundEvent e: Files.Apply(e); Found?.Invoke(e); break;
            case FilesPreviewedEvent e: Files.Apply(e); break;
            case BoardsFoundEvent e: Boards.Apply(e); Found?.Invoke(e); break;
            case TransferEvent e: Transfers.Apply(e); break;
            case AttachmentShownEvent e: Apply(e); break;
            case AttachmentSavedEvent e: Each(e.Attachment, model => model.Saved(e.Path)); break;
            case TrackerServersEvent e: Tracked = e; break;
            case BoardRightsEvent e: Boards.Apply(e); break;
            case ActivityEvent e: Administration.Activity.Apply(e); break;
            case AccountsEvent e: Administration.Apply(e); break;
            case AccountEvent e: Administration.Apply(e); break;
            case BansEvent e: Administration.Apply(e); break;
            case LogEvent e: Administration.Apply(e); break;
            case ActsEvent e: if (!Administration.Dashboard.Takes(e)) Administration.History.Apply(e); break;
            case ActsFirstEvent e: Administration.History.Apply(e); break;
            case ActEvent e: Administration.History.Apply(e); break;
            case AccountsChangedEvent: Administration.AccountsChanged(); break;
            case SettingsEvent e: Administration.Apply(e); break;
            case LinksEvent e: Administration.Links.Apply(e); break;
            case LinksChangedEvent: Administration.Links.LinksChanged(); break;
            case LinksInvitedEvent e: Administration.Links.Apply(e); break;
            case BoardSharesEvent e: Boards.Apply(e); break;
            case ChatSharesEvent e: Apply(e); break;
            case FolderSharesEvent e: Files.Apply(e); break;
            case ChatReactionsEvent e: Chat(e.Chat)?.Apply(e); break;
            case ChatReactionChangedEvent e: Chat(e.Chat)?.Apply(e); break;
            case ThreadReactionsEvent e: Boards.Apply(e); break;
            case ThreadReactionChangedEvent e: Boards.Apply(e); break;
            case ChatInvitationEvent e:
                invitations.Add(new(this, e));
                InvitationsChanged();
                if (!Hides(e.Nick, user: e.User)) Happened(Happening.Invited, "invitation", Name, invitations[^1].Text, invitations[^1].Text, by: (e.User, e.Nick));
                break;
            case ChatDeclinedEvent e: Chat(e.Chat)?.Declined(e.Nick); Chat(e.Chat)?.Transcript.Notice(Texts.Format("Invitation_Declined", e.Nick.Length > 0 ? e.Nick : Texts["Chat_UnknownPerson"]), 0, e.Nick); break;
            case ChatTypingChangedEvent e: Chat(e.Chat)?.Apply(e); break;
            case ChatsEvent e: Apply(e); break;
            case ChatPeopleEvent e: Chat(e.Chat)?.SetPeople(e.People); break;
            case ChatPersonEvent e: Chat(e.Chat)?.Apply(e); break;
            case ChatTopicChangedEvent e: Chat(e.Chat)?.Apply(e); break;
            case ChatMessageEvent e: Chat(e.Chat)?.Apply(e); break;
            case BroadcastEvent e:
                selectedChat?.Transcript.Notice(Texts.Format("Chat_Broadcast", e.Person.Nick, e.Text));
                Messages.Announced(e);
                if (e.Person.Id != UserId && !(app.IsShowing(this) && section == Section.Chat)) Notices.Add(Happening.Announced, Notices.KeyOf(this, "announcement"), $"{e.Person.Nick} — {Name}", e.Text);
                break;
            case RequestDoneEvent e: if (requests.Remove(e.Request, out var done)) done(null); else if (coded.Remove(e.Request, out var plain)) plain(null); break;
            case RequestFailedEvent e: if (requests.Remove(e.Request, out var failed)) failed(Reason(e.Code)); else if (coded.Remove(e.Request, out var named)) named(e.Code); break;
        }
    }

    internal ChatModel? Chat(uint id) => Chats.FirstOrDefault(chat => chat.Id == id);

    /// <summary>Told as the user chose: a notification, and a line in the main chat.</summary>
    internal void Happened(Happening what, string kind, string title, string text, string? line = null, string id = "", (uint User, string Nick) by = default)
    {
        // One that is only asked what it knows, for the window of the directories.
        if (!app.Servers.Contains(this)) return;
        if (line is not null && app.Preferences.Told.InChat.Contains(what) && Chats.FirstOrDefault(chat => chat is { IsPrivate: false, IsGone: false }) is { } chat) chat.Transcript.Notice(line, by.User, by.Nick);
        Notices.Add(what, Notices.KeyOf(this, kind, id), title, text);
    }

    /// <summary>Between two attempts, it is told once.</summary>
    private bool isLostTold;

    private void TellState(ServerState former)
    {
        switch (state)
        {
            case ServerState.Online when former != ServerState.Online:
                // Back before anyone saw that it was gone.
                Notices.Remove(Notices.KeyOf(this, "state"));
                isLostTold = false;
                Happened(Happening.ServerOnline, "state", Name, Texts.Format("Told_Online", Name), Texts.Format("Told_Online", Name));
                break;
            case ServerState.Waiting or ServerState.Problem when former == ServerState.Online && !isLostTold:
                isLostTold = true;
                Happened(Happening.ServerLost, "state", Texts.Format("Told_Lost", Name), stateText, $"{Texts.Format("Told_Lost", Name)} {stateText}");
                break;
            case ServerState.Problem when former != ServerState.Problem:
                Happened(Happening.Fault, "state", Texts.Format("Told_Fault", Name), stateText, stateText);
                break;
        }
    }

    private void Apply(ConnectionEvent e)
    {
        var (reason, former) = (e.Reason is null ? "" : Reason(e.Reason), state);
        switch (e.State)
        {
            case "connecting":
                SetState(ServerState.Connecting, Texts["State_Connecting"]);
                break;
            case "online":
                Question = null;
                SetState(ServerState.Online, Texts["State_Online"]);
                break;
            // Lost by itself: the next one is made with what was changed meanwhile.
            case "waiting" when isChangePending:
                OpenAgain();
                return;
            case "waiting":
                // Once for a cut, not at each try.
                if (e.Attempt <= 1) app.Note(reason, this);
                SetState(ServerState.Waiting, Texts.Format("State_Waiting", reason, Math.Max(1, (int)Math.Round(e.Delay))));
                break;
            case "asking":
                app.Note(reason, this);
                SetState(ServerState.Asking, reason);
                break;
            default:
                if (e.Reason != "user") { app.Note(reason, this); awaited = null; }
                SetState(e.Reason == "user" ? ServerState.Offline : ServerState.Problem, e.Reason == "user" ? Texts["State_Offline"] : reason);
                break;
        }
        if (e.State is not ("online" or "connecting")) Lost();
        TellState(former);
    }

    private void SetState(ServerState now, string text)
    {
        (state, stateText) = (now, text);
        foreach (var name in new[] { nameof(State), nameof(StateText), nameof(IsOnline), nameof(IsBusy), nameof(ShowsBanner), nameof(ShowsEmpty), nameof(HasNews), nameof(AccessibleName), nameof(CanForgetIdentity), nameof(ForgetsLater), nameof(CanCreatePrivate), nameof(CanCreatePublic), nameof(CanChangePassword) }) Changed(name);
        foreach (var chat in Chats) chat.Refresh();
        foreach (var conversation in Messages.Every) conversation.Refresh();
        Messages.Changes();
        Boards.Refresh();
        Files.Tell();
        Transfers.Refresh();
        Administration.Refresh();
        Connect.Refresh();
        Disconnect.Refresh();
        StateTold?.Invoke();
    }

    private void Apply(ServerEvent e)
    {
        about = e;
        IsIdentityForgotten = false;
        if (IsOtherProtocol && toldProtocol != e.ProtocolVersion) { toldProtocol = e.ProtocolVersion; ShowsProtocol = true; }
        if (e.PasswordMustChange) MustChangePassword = true;
        (serverName, description, version) = (e.Name, e.Description, e.Version);
        encryption = Texts.Format(e.PostQuantum ? "Server_EncryptionPostQuantum" : "Server_Encryption", e.Cipher);
        if (e.Banner is not null && !e.Banner.AsSpan().SequenceEqual(banner)) banner = e.Banner;
        Changed(nameof(Banner));
        Changed(nameof(ServerName));
        Changed(nameof(Description));
        foreach (var name in new[] { nameof(SystemText), nameof(Fingerprint), nameof(PostQuantumFingerprint), nameof(HasFingerprint), nameof(HasPostQuantumFingerprint), nameof(IdentityText), nameof(Protocol), nameof(ProtocolText), nameof(HasOlderKeys) }) Changed(name);
        Changed(nameof(Version));
        Changed(nameof(Encryption));
        Changed(nameof(StatisticsText));
        Administration.Refresh();
        Administration.Links.Begin();
    }

    public string ServerName => serverName.Length > 0 ? serverName : Name;

    /// <summary>For the history, which is read when one is not connected too.</summary>
    private void KeepNames()
    {
        if (!KeepsChats) return;
        var start = $"{Saved.Id:N}/";
        var names = Chats.Where(chat => chat is { IsPrivate: false, IsGone: false }).ToDictionary(chat => $"{start}{chat.Id}/", chat => chat.Title);
        var known = app.Preferences.KnownChats;
        List<string> now = [.. known.Where(line => !names.Keys.Any(key => line.StartsWith(key, StringComparison.Ordinal))), .. names.Select(name => name.Key + name.Value)];
        if (now.Count != known.Count || now.Except(known).Any()) app.Preferences = app.Preferences with { KnownChats = now };
    }

    private void Apply(ChatsEvent e)
    {
        for (var index = Chats.Count - 1; index >= 0; index--)
            if (e.Chats.All(chat => chat.Id != Chats[index].Id)) Chats.RemoveAt(index);
        foreach (var chat in e.Chats)
        {
            if (!chat.Gone) closedChats.Remove(chat.Id);
            if (closedChats.Contains(chat.Id)) continue;
            if (Chat(chat.Id) is not { } known) Chats.Add(new(this, chat));
            else if (known.IsSame(chat)) known.Update(chat);
            else
            {
                // A server that starts again counts from the beginning: this is another chat, with other people.
                var isShown = selectedChat == known;
                Notices.Remove(known.Key);
                Chats[Chats.IndexOf(known)] = new(this, chat);
                if (isShown) { selectedChat = null; SelectedChat = Chat(chat.Id); }
            }
        }
        if (selectedChat is null || !Chats.Contains(selectedChat)) { selectedChat = null; SelectedChat = Chats.FirstOrDefault(); }
        // The main one first: it is the one that is on screen.
        if (Chats.Any(chat => chat.Id == 1 && chat.IsJoined)) foreach (var chat in Chats.ToList()) chat.Begin();
        KeepNames();
        ListChats();
        Changed(nameof(HasSeveralChats));
        Changed(nameof(ShowsBanner));
        Changed(nameof(ShowsEmpty));
        Changed(nameof(HasNews));
        UnreadChanged();
    }

    private void Apply(PrivilegesEvent e)
    {
        privileges = [.. e.Names];
        foreach (var chat in Chats) chat.Refresh();
        foreach (var conversation in Messages.Every) conversation.Refresh();
        foreach (var name in new[] { nameof(CanCreatePrivate), nameof(CanCreatePublic), nameof(CanChangePassword) }) Changed(name);
        Messages.Changes();
        Boards.Refresh();
        Files.Tell();
        Administration.Refresh();
        if (section == Section.Administration && !Administration.IsAllowed) Section = Section.Chat;
        // With the rights of the account known, what is on screen is asked for.
        Boards.Begin();
        Administration.Links.Begin();
        app.AskShown(this);
        FetchAwaited();
        Sharing.Again();
    }

    /// <summary>From a notification.</summary>
    internal void Open(string kind, string id)
    {
        if (kind == "board") Section = Section.Boards;
        else if (kind == "post" && id.Split('/') is [var thread, .. var rest])
        {
            Section = Section.Boards;
            Boards.Show(thread, rest is [{ Length: > 0 } post, ..] ? post : null);
        }
        else if (kind == "mention" && id.Split('/', 3) is [var chosen, .. var which] && uint.TryParse(chosen, NumberStyles.None, CultureInfo.InvariantCulture, out var there) && Chat(there) is { } named)
        {
            (SelectedChat, Section) = (named, Section.Chat);
            // The message is only known until Wired quits.
            if (which is [var time, var message] && long.TryParse(time, NumberStyles.None, CultureInfo.InvariantCulture, out var moment)) named.Transcript.GoTo(DateTimeOffset.FromUnixTimeMilliseconds(moment), message);
        }
        else if (kind == "transfer") app.AskTransfers();
        else if (kind == "message" && Messages.All.FirstOrDefault(conversation => conversation.Id == id) is { } conversation)
        {
            Section = Section.Messages;
            Messages.Selected = conversation;
        }
        else
        {
            if (uint.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && Chat(number) is { } chat) SelectedChat = chat;
            Section = Section.Chat;
        }
        app.ShownRead(this);
    }

    /// <summary>Another page or another server takes its place.</summary>
    internal void Hidden() { if (section == Section.Boards) Boards.Hidden(); }

    /// <summary>What is on screen asks for what it lacks, and nothing is taken as read.</summary>
    internal void Filled()
    {
        switch (section)
        {
            case Section.Boards: Boards.Fill(); break;
            case Section.Files: Files.Look(); break;
            case Section.Administration: Administration.Look(); break;
        }
    }

    /// <summary>What is on screen is read, and asks for what it lacks.</summary>
    internal void Shown()
    {
        switch (section)
        {
            case Section.Chat:
                selectedChat?.Read();
                Notices.Remove(Notices.KeyOf(this, "announcement"));
                break;
            case Section.Messages: Messages.Look(); break;
            case Section.Boards: Boards.Look(); break;
            case Section.Files: Files.Look(); break;
            case Section.Administration: Administration.Look(); break;
        }
    }

    internal void DayChanged()
    {
        foreach (var chat in Chats) chat.Transcript.DayChanged();
        foreach (var conversation in Messages.Every) { conversation.Transcript.DayChanged(); conversation.Refresh(); }
    }
}
