using System.Collections.ObjectModel;
using Wired.Bridge;

namespace Wired.ViewModels;

public enum Presence { Unknown, Connected, Absent }

/// <summary>Private messages with one person, from one session to the next.</summary>
public sealed class ConversationModel : Talk
{
    private readonly List<StoredMessage> messages;

    internal ConversationModel(ServerModel server, StoredConversation stored) : base(server)
    {
        (Id, Nick, Login) = (stored.Id, stored.Nick, stored.Login);
        IsAnnouncements = stored.Id == Announcements;
        messages = [.. stored.Messages];
        Transcript.Replace(messages.Select(Display));
        Unread = stored.Unread;
    }

    /// <summary>What those in charge tell everyone, kept as a conversation of its own.</summary>
    internal const string Announcements = "announcements";
    public bool IsAnnouncements { get; }
    public string Id { get; }
    public string Nick { get => IsAnnouncements ? Server.Texts["Announcements_Title"] : field; private set; }
    /// <summary>The account of the person, when it tells who they are.</summary>
    public string? Login { get; private set; }
    public uint? User { get; private set; }
    public Presence Presence { get; private set; }
    public bool IsConnected => Presence == Presence.Connected;
    public override string Title => Nick;
    public Portrait Portrait => new(Nick, Server.PersonIcon(User));

    private bool CanLeaveMessages => Login is not null && Server.May("wired.account.message.send_offline_messages");
    /// <summary>Someone who may be there is written to: the bridge looks for them before it gives up.</summary>
    public override bool CanWrite => IsAnnouncements ? Server.IsOnline && Server.May("wired.account.message.broadcast") : Server.IsOnline && Server.May("wired.account.message.send_messages") && (Presence != Presence.Absent || CanLeaveMessages);
    public override string Placeholder => Server.Texts[!Server.IsOnline ? "Talk_NotConnected" : IsAnnouncements ? CanWrite ? "Announcements_Write" : "Announcements_Read" : CanWrite ? "Talk_Message" : "Talk_CannotWrite"];

    /// <summary>What becomes of a message written now, when the person is away.</summary>
    public string? Standing => !Server.IsOnline || Presence != Presence.Absent ? null : Server.Texts.Format(CanLeaveMessages ? "Conversation_Away" : "Conversation_Gone", Nick);
    public bool HasStanding => Standing is not null;

    public string Preview => messages.LastOrDefault() is not { } last ? "" : last.Text.Length > 0 ? SharedLink.ByTitle(last.Text, Server.Texts).ReplaceLineEndings(" ") : last.Readable ? string.Join(", ", last.Attachments.Select(attachment => attachment.Name)) : Server.Texts["Conversation_Unreadable"];
    public long LastTime => messages.LastOrDefault()?.Time ?? 0;
    public string LastTimeText => messages.Count == 0 ? "" : Server.ShortTime(DateTimeOffset.FromUnixTimeMilliseconds(LastTime));
    public string AccessibleRow => $"{AccessibleName}, {Server.Texts[IsConnected ? "Person_Connected" : "Person_NotConnected"]}, {Preview}";
    public override string ToString() => AccessibleRow;

    internal void Save() => Server.History.Save(Server.Saved.Id, Stored);
    /// <summary>The messages as they are kept, for Search Everywhere.</summary>
    internal IReadOnlyList<StoredMessage> Kept => messages;
    private StoredConversation Stored => new(Id, Nick, Login, Unread, messages);

    private Said Display(StoredMessage message) => new(message.Id, 0, message.Own ? "" : message.Nick, message.Readable ? message.Text : Server.Texts["Conversation_Unreadable"], message.Own,
        DateTimeOffset.FromUnixTimeMilliseconds(message.Time), Server.Joined(message.Attachments), Picture: message.Own ? null : Server.PersonIcon(User), Note: message is { Offline: true, Own: true } ? Server.Texts["Conversation_Left"] : null, Web: message.Readable ? WebPicture.In(Server, message.Text) : null, Sharing: message.Readable ? Server.Sharing : null);

    private protected override string NoticeKey => Notices.KeyOf(Server, "message", Id);
    /// <summary>An announcement has a notification of its own.</summary>
    private protected override bool IsForUser(Said said) => !IsAnnouncements && !IsHidden;
    /// <summary>The user does not want to see what this person writes. It is kept, and comes back whole.</summary>
    internal bool IsHidden => !IsAnnouncements && Server.Hides(Nick, login: Login, user: User);

    /// <summary>Only text can wait, encrypted, for someone who is away.</summary>
    public override bool CanAttach => base.CanAttach && Presence != Presence.Absent && !IsAnnouncements;

    protected override string? Post(string text, IReadOnlyList<string>? files, Action<string?> then)
    {
        if (IsAnnouncements) Server.Ask(new BroadcastSendCommand(text), then); else Server.Ask(new ConversationSendCommand(Id, text, files), then);
        return null;
    }

    internal void Apply(ConversationEvent e)
    {
        var isRenamed = Nick != e.Nick || Login != e.Login;
        // Of someone hidden who has another nickname for now, the one they were hidden by stays: they are known by it once they have left.
        var keepsNick = IsHidden && !Server.Hides(e.Nick);
        (Nick, Login, User) = (e.Nick.Length > 0 && !keepsNick ? e.Nick : Nick, e.Login ?? Login, e.User);
        Presence = e.Presence switch { "connected" => Presence.Connected, "absent" => Presence.Absent, _ => Presence.Unknown };
        if (isRenamed && messages.Count > 0) Server.History.Save(Server.Saved.Id, Stored);
        Refresh();
    }

    /// <summary>False when it is there already: the server sends again what was not confirmed.</summary>
    internal bool Apply(ConversationMessageEvent e)
    {
        var isNew = messages.All(known => known.Id != e.Message);
        if (isNew)
        {
            var message = new StoredMessage(e.Message, e.Nick, e.Text, e.Own, e.Time, e.Offline, e.Readable, e.Attachments);
            var isLate = messages.Count > 0 && messages[^1].Time > e.Time;
            messages.Add(message);
            if (isLate)
            {
                messages.Sort((first, second) => first.Time.CompareTo(second.Time));
                Transcript.Replace(messages.Select(Display));
                if (!message.Own && !Server.IsShowing(this)) { Unread++; if (!IsHidden) Announce(Display(message)); }
            }
            else Hear(Display(message));
            if (messages.Count > Transcript.Maximum) messages.RemoveRange(0, messages.Count - Transcript.Maximum);
        }
        // Only once it is on the disk for good does the server delete its copy. One that could not be read stays there.
        Server.History.Save(Server.Saved.Id, Stored, e is not { Offline: true, Own: false, Readable: true } ? null : isSaved =>
        {
            if (isSaved) Server.Ask(new MessageSavedCommand(e.Message));
            else Server.NotSaved();
        });
        Refresh();
        return isNew;
    }

    internal override void Read()
    {
        if (Unread == 0) return;
        base.Read();
        Server.History.Save(Server.Saved.Id, Stored);
        Changed(nameof(AccessibleRow));
    }

    internal void ConnectionLost()
    {
        (User, Presence) = (null, Presence.Unknown);
        Refresh();
    }
}

/// <summary>Someone to write to.</summary>
public sealed record Recipient(string Nick, uint? User, string? Login, Portrait Portrait, string Detail)
{
    public override string ToString() => $"{Nick}, {Detail}";
}

/// <summary>The private messages of a server.</summary>
public sealed class ConversationsModel : Observable
{
    private readonly ServerModel server;
    private IReadOnlyList<Absent> absent = [];
    private ConversationModel? selected;
    /// <summary>Asked for by the user, and to be shown when the bridge gives it.</summary>
    private bool isExpectingOne;

    internal ConversationsModel(ServerModel server)
    {
        this.server = server;
        foreach (var stored in server.History.Conversations(server.Saved.Id).OrderByDescending(stored => stored.Messages.Count > 0 ? stored.Messages[^1].Time : 0))
        {
            var made = new ConversationModel(server, stored);
            if (made.IsHidden) aside.Add(made); else All.Add(made);
        }
    }

    /// <summary>With the people the user does not want to see. What they write is kept there, and told to nobody.</summary>
    private readonly List<ConversationModel> aside = [];
    internal IEnumerable<ConversationModel> Every => All.Concat(aside);

    internal void HidingChanged()
    {
        foreach (var gone in All.Where(conversation => conversation.IsHidden).ToList())
        {
            if (selected == gone) Selected = null;
            All.Remove(gone);
            aside.Add(gone);
            server.Notices.Remove(Notices.KeyOf(server, "message", gone.Id));
        }
        foreach (var back in aside.Where(conversation => !conversation.IsHidden).ToList())
        {
            aside.Remove(back);
            All.Insert(All.TakeWhile(other => other.LastTime > back.LastTime).Count(), back);
        }
        TellAbsent();
        Changes();
    }

    public ObservableCollection<ConversationModel> All { get; } = [];
    public bool IsEmpty => All.Count == 0;
    public string? Text => IsEmpty ? server.Texts["Conversation_None"] : null;
    public int Unread => All.Sum(conversation => conversation.Unread);

    public ConversationModel? Selected
    {
        get => selected;
        set
        {
            if (!Set(ref selected, value)) return;
            Changed(nameof(HasSelected));
            Look();
        }
    }

    public bool HasSelected => selected is not null;

    /// <summary>The server becomes one of the favourites: what was only in memory is written.</summary>
    internal void SaveAll() { foreach (var conversation in Every) conversation.Save(); }

    /// <summary>The conversation is on screen: it is read, and the person is looked for.</summary>
    internal void Look()
    {
        if (selected is null || !server.IsShowing(selected)) return;
        selected.Read();
        if (server.IsOnline && selected is { IsConnected: false, Login: not null }) server.Ask(new ConversationFindCommand(selected.Id), _ => { });
    }

    public IReadOnlyList<Recipient> Recipients(string search)
    {
        bool Fits(string nick) => search.Trim().Length == 0 || nick.Contains(search.Trim(), StringComparison.CurrentCultureIgnoreCase);
        var connected = server.Everyone().Where(person => person is { IsSelf: false, IsHidden: false, IsFromElsewhere: false } && Fits(person.Nick))
            .Select(person => new Recipient(person.Nick, person.Id, null, person.Portrait, server.Texts["Person_Connected"]));
        var away = server.May("wired.account.message.send_offline_messages") ? absent.Where(person => Fits(person.Nick) && !server.Hides(person.Nick, login: person.Login)) : [];
        return [.. connected.OrderBy(person => person.User),
                .. away.Select(person => new Recipient(person.Nick, null, person.Login, new(person.Nick, null), server.Texts["Person_NotConnected"])).OrderBy(person => person.Nick, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Those who have an account here and are not connected. By their name too: the server does not say the account of who is there.</summary>
    public IReadOnlyList<Recipient> Absent
    {
        get
        {
            if (!server.IsOnline || !server.May("wired.account.user.list_offline_users") && !server.May("wired.account.message.send_offline_messages")) return [];
            var there = server.Everyone().Where(person => !person.IsFromElsewhere).Select(person => person.Nick).ToHashSet();
            return [.. absent.Where(person => !there.Contains(person.Nick) && !server.Hides(person.Nick, login: person.Login)).Select(person => new Recipient(person.Nick, null, person.Login, new(person.Nick, null), server.Texts["Person_NotConnected"])).OrderBy(person => person.Nick, StringComparer.CurrentCultureIgnoreCase)];
        }
    }
    public bool CanLeaveMessages => server.IsOnline && server.May("wired.account.message.send_offline_messages");
    internal event Action? AbsentChanged;
    internal void TellAbsent() => AbsentChanged?.Invoke();

    public bool CanStart => server.IsOnline && server.May("wired.account.message.send_messages");

    public void Start(Recipient recipient, Action<string?> then) =>
        Start(recipient.User is { } user ? new ConversationOpenCommand(user) : new ConversationOpenAccountCommand(recipient.Login ?? "", recipient.Nick), then);

    internal void Start(BridgeCommand command, Action<string?> then)
    {
        isExpectingOne = true;
        server.Ask(command, problem =>
        {
            isExpectingOne = false;
            then(problem);
        });
    }

    public void Remove(ConversationModel conversation)
    {
        if (selected == conversation) Selected = null;
        All.Remove(conversation);
        server.Notices.Remove(Notices.KeyOf(server, "message", conversation.Id));
        server.History.Remove(server.Saved.Id, conversation.Id);
        Changes();
    }

    // What the bridge tells

    /// <summary>A new session of the bridge knows nothing of those of the former days.</summary>
    internal void Restore() { foreach (var conversation in Every.Where(conversation => !conversation.IsAnnouncements)) server.Ask(new ConversationRestoreCommand(conversation.Id, conversation.Nick, conversation.Login)); }

    private ConversationModel Of(string id, string nick, string? login)
    {
        if (Every.FirstOrDefault(known => known.Id == id) is { } known) return known;
        var made = new ConversationModel(server, new(id, nick, login, 0, []));
        if (made.IsHidden) { aside.Add(made); return made; }
        All.Insert(0, made);
        Changes();
        return made;
    }

    internal void Apply(ConversationEvent e)
    {
        var known = Every.FirstOrDefault(known => known.Id == e.Id);
        // One that was closed, and in which nothing is said: it comes back with the next message.
        if (known is null && !isExpectingOne) return;
        known ??= Of(e.Id, e.Nick, e.Login);
        known.Apply(e);
        // Their account is known now, or they have another nickname.
        if (known.IsHidden == All.Contains(known)) HidingChanged();
        if (!isExpectingOne || !All.Contains(known)) return;
        isExpectingOne = false;
        server.Section = Section.Messages;
        Selected = known;
    }

    internal void Apply(ConversationMessageEvent e)
    {
        var conversation = Of(e.Conversation, e.Nick, null);
        if (conversation.Apply(e) && All.IndexOf(conversation) is > 0 and var index) All.Move(index, 0);
        Changes();
    }

    internal void Apply(AbsentEvent e) { absent = e.People; TellAbsent(); }

    public bool CanAnnounce => server.IsOnline && server.May("wired.account.message.broadcast");

    /// <summary>Those that came, and the place to write one.</summary>
    public void ShowAnnouncements()
    {
        var conversation = Of(ConversationModel.Announcements, "", null);
        server.Section = Section.Messages;
        Selected = conversation;
    }

    internal void Announced(BroadcastEvent e) => Apply(new ConversationMessageEvent(ConversationModel.Announcements, Guid.NewGuid().ToString(), e.Person.Nick, e.Text, e.Person.Id == server.UserId, e.Time, false, false, true, []));

    internal void ConnectionLost()
    {
        absent = [];
        TellAbsent();
        foreach (var conversation in Every) conversation.ConnectionLost();
        Changes();
    }

    internal void Changes()
    {
        foreach (var name in new[] { nameof(IsEmpty), nameof(Text), nameof(Unread), nameof(CanStart), nameof(CanAnnounce) }) Changed(name);
    }
}
