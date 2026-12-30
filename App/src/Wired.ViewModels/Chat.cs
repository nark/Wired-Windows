using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using Wired.Bridge;

namespace Wired.ViewModels;

/// <param name="chat">The one they are in.</param>
public sealed class PersonModel(ServerModel server, Person person, ChatModel? chat = null) : Observable
{
    private Person person = person;
    public uint Id => person.Id;
    public string Nick => person.Nick;
    /// <summary>The linked server they are on. Null for those of this one.</summary>
    public string? Origin => person.Author;
    public bool IsFromElsewhere => person.Author is not null;
    /// <summary>With their server, when it is another one.</summary>
    public string Name => ThreadModel.Signed(person.Nick, person.Author);
    /// <summary>Beside the nickname, in grey.</summary>
    public string OriginText => person.Author is { } from ? $"· {from}" : "";
    public string Status => person.Status;
    public bool HasStatus => person.Status.Length > 0;
    public bool IsIdle => person.Idle;
    public bool IsSelf => person.Id == server.UserId;
    /// <summary>That of the account, chosen by those in charge: see AccountColor.</summary>
    public uint Color => person.Color;
    public Portrait Portrait => new(person.Nick, server.Icon(person.Icon));
    public string AccessibleName => server.Texts.Format(person.Idle ? "Person_AccessibleIdle" : "Person_Accessible", Name, person.Status).TrimEnd(',', ' ') + (IsHidden ? ", " + server.Texts["Hiding_Hidden"] : "");
    /// <summary>The user does not want to see what they write. They stay in the list, to be shown again.</summary>
    public bool IsHidden => !IsSelf && server.Hides(person.Nick, person.Author, user: person.Id);
    internal void Refresh() => Changed(string.Empty);
    public override string ToString() => AccessibleName;

    // What someone in charge can do. Never on oneself, and shown to those who may.
    // Of those of another server, only what is said in a chat of this one can be looked after here.
    private bool IsLookedAfterHere => !IsFromElsewhere || chat is { IsFromElsewhere: false };
    public bool CanBeWritten => !IsSelf && !IsHidden && !IsFromElsewhere;
    public bool CanBeInvited => !IsSelf && !IsHidden && !IsFromElsewhere && server.IsOnline && server.May("wired.account.chat.create_chats");
    public bool CanBeKicked(ChatModel chat) => !IsSelf && chat is { IsJoined: true, IsFromElsewhere: false } && (chat.IsPrivate || server.May("wired.account.chat.kick_users"));
    public bool CanBeDisconnected => !IsSelf && !IsFromElsewhere && server.May("wired.account.user.disconnect_users");
    public bool CanBeBanned => !IsSelf && IsLookedAfterHere && server.May("wired.account.user.ban_users");

    public void Update(Person now)
    {
        person = now;
        Changed(string.Empty);
    }

    /// <summary>The first letter as a reader sees it, which may be several code points.</summary>
    public static string InitialOf(string nick)
    {
        var text = nick.Trim();
        return text.Length == 0 ? "?" : StringInfo.GetNextTextElement(text).ToUpper(CultureInfo.CurrentCulture);
    }
}

public sealed partial class ChatModel : Talk
{
    private static readonly TimeSpan TypingLasts = TimeSpan.FromSeconds(6.5);

    private readonly TypingTeller teller;
    private readonly Dictionary<uint, (string Nick, string? Origin, DateTimeOffset Until)> typing = [];
    private Chat chat;
    private string topic = "", topicBy = "";

    internal ChatModel(ServerModel server, Chat chat) : base(server)
    {
        this.chat = chat;
        teller = new(server.Clock, isTyping => { if (CanWrite) server.Ask(new ChatTypingCommand(Id, isTyping)); });
        Join = new Command(() => server.Ask(new ChatJoinCommand(Id), Told), () => server.IsOnline && !this.chat.Joined && !this.chat.Joining && !this.chat.Gone && !IsAway);
        started = server.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        history = new(server, $"chat-{chat.Id}");
        if (chat.PrivateChat != true)
        {
            Transcript.Former = Before;
            Transcript.HasFormer = history.HasBefore(shownFrom);
            if (server.KeepsChats) Transcript.LoadOlder();
        }
        Leave = new Command(() => server.Leave(this), () => server.IsOnline && this.chat.Joined);
        // In the order they came, as the list beside the chat.
        Completion = new(server.App.Bridge, server.Texts, () => [.. People.Where(person => !person.IsSelf && !person.IsHidden).Select(person => person.Nick)]);
    }

    public override NickCompletion? Completion { get; }

    /// <summary>Someone was hidden, or shown again: what they said goes, or comes back where it was.</summary>
    internal void HidingChanged()
    {
        var former = (Unread, Mentions);
        Transcript.HideAgain();
        foreach (var person in People) person.Refresh();
        foreach (var model in reactions.Values) model.HideAgain();
        (Mentions, Unread) = (Transcript.NewMentions, Transcript.News + reactionsUnread.Count(nick => !Server.HidesNamed(nick)));
        if (Unread < former.Unread) Server.Notices.Remove(NoticeKey);
        if (Mentions < former.Mentions) Server.Notices.Remove(MentionKey);
        foreach (var name in new[] { nameof(TypingText), nameof(HasTyping), nameof(ShowsWelcome) }) Changed(name);
    }

    private void Told(string? problem) => SendProblem = problem;

    // The former days

    private readonly ChatHistory history;
    private DateOnly shownFrom = DateOnly.MaxValue;
    private readonly long started;

    /// <summary>The day before those that were read, or the last one when none was. Null when there is none.</summary>
    private IReadOnlyList<Said>? Before()
    {
        if (history.Before(shownFrom) is not var (day, lines)) return null;
        shownFrom = day;
        Transcript.HasFormer = history.HasBefore(day);
        // What was said since is on screen already.
        return [.. lines.Where(line => line.Time <= started || day < DateOnly.FromDateTime(Server.Clock.GetLocalNow().DateTime)).Select(line => new Said("", 0, line.Own ? "" : line.Nick, line.Text, line.Own, DateTimeOffset.FromUnixTimeMilliseconds(line.Time), [], line.Action,
            Note: line.Files is { Count: > 0 } files ? Server.Texts.Format("Chat_KeptFiles", string.Join(", ", files)) : null, Web: WebPicture.In(Server, line.Text), Author: line.Author))];
    }

    internal void SaveHistory() => history.Save();
    internal ChatHistory Kept => history;

    // A private chat has no name of its own: it is known by those who are in it.

    public bool IsPrivate => chat.PrivateChat == true;
    public string Mark => IsPrivate ? "\uE72E" : "\uE8BD";
    private string PrivateName => People.Where(person => !person.IsSelf).Select(person => person.Nick).Take(3).ToList() is { Count: > 0 } nicks ? Server.Texts.Format("Chat_PrivateWith", string.Join(", ", nicks)) : Server.Texts["Chat_Private"];
    /// <summary>False when the server gave the number of this chat to another one.</summary>
    internal bool IsSame(Chat now) => now.PrivateChat == true == IsPrivate && !(IsPrivate && chat.Gone && !now.Gone);
    internal string Key => NoticeKey;
    public bool CanInvite => IsPrivate && CanWrite;
    public bool CanDelete => !IsPrivate && !IsFromElsewhere && chat.Id != 1 && !chat.Gone && Server.IsOnline && Server.May("wired.account.chat.delete_public_chats");
    public void Delete(Action<string?> then) => Server.Ask(new ChatDeleteCommand(Id), then);
    public void Invite(uint user, Action<string?> then) => Server.Ask(new ChatInviteCommand(Id, user), then);
    /// <summary>Those who are connected and not in it.</summary>
    public IReadOnlyList<Recipient> Guests(string search) => [.. Server.Messages.Recipients(search).Where(person => person.User is { } user && People.All(present => present.Id != user))];

    // Reactions, for the messages the server gave a number to. It forgets the oldest itself.

    private readonly Dictionary<string, ReactionsModel> reactions = [];
    private readonly Queue<string> reactionOrder = [];

    private ReactionsModel? ReactionsOf(string? message)
    {
        if (string.IsNullOrEmpty(message) || IsPrivate) return null;
        if (reactions.TryGetValue(message, out var known)) return known;
        var made = new ReactionsModel(Server.Texts, () => CanWrite && Server.May("wired.account.chat.add_reactions"),
            (emoji, isAdded, then) => Server.Ask(new ChatReactCommand(Id, message, emoji, isAdded), then)) { Hides = Server.HidesNamed };
        made.Refused += Server.Say;
        reactions[message] = made;
        reactionOrder.Enqueue(message);
        while (reactionOrder.Count > Transcript.Maximum) reactions.Remove(reactionOrder.Dequeue());
        return made;
    }

    internal void Apply(ChatReactionsEvent e) { if (reactions.TryGetValue(e.Message, out var known)) known.Apply(e.Reactions); }
    internal void Apply(ChatReactionChangedEvent e) { if (reactions.TryGetValue(e.Message, out var known)) known.Change(e.Emoji, e.Count, e.Added, e.Nick, isMine: false); Reacted(e); }

    /// <summary>Who reacted since the chat was read.</summary>
    private readonly List<string> reactionsUnread = [];

    /// <summary>Someone else's reaction is news, as on the Mac; taken back, it is none any more.</summary>
    private void Reacted(ChatReactionChangedEvent e)
    {
        if (e.Nick.Length == 0 || e.Nick == Server.CurrentNick) return;
        var isHidden = Server.HidesNamed(e.Nick);
        if (!e.Added) { if (reactionsUnread.Remove(e.Nick) && !isHidden) Unread = Math.Max(0, Unread - 1); return; }
        if (!Server.IsShowing(this)) { reactionsUnread.Add(e.Nick); if (!isHidden) Unread++; }
        if (isHidden) return;
        var text = Server.Texts.Format("Told_Reacted", e.Nick, e.Emoji);
        Server.Happened(Happening.ChatReacted, "chat", $"{Title} — {Server.Name}", text, text, Id.ToString(CultureInfo.InvariantCulture), (0, e.Nick));
    }

    internal override void Read() { reactionsUnread.Clear(); base.Read(); Server.Notices.Remove(MentionKey); }

    public uint Id => chat.Id;
    public string Name => IsPrivate ? PrivateName : chat.Name.Length > 0 ? chat.Name : Server.Name;
    /// <summary>Another server may have one of the same name.</summary>
    public override string Title => ThreadModel.Signed(Name, Origin);
    public bool IsJoined => chat.Joined;
    public bool IsJoining => chat.Joining;
    public bool IsGone => chat.Gone;
    public override bool CanWrite => Server.IsOnline && chat.Joined && !IsAway && !IsReadOnlyHere;
    public override string Placeholder => Server.IsOnline && IsAway ? AwayText : Server.Texts[!Server.IsOnline ? "Talk_NotConnected" : !chat.Joined ? "Chat_NotIn" : IsReadOnlyHere ? "Linked_ReadOnlyChat" : "Talk_Message"];
    private string AwayText => Server.Texts.Format("Linked_Away", Origin!);

    public string Topic => topic;
    public bool HasTopic => topic.Length > 0;
    /// <summary>On one line.</summary>
    public string TopicLine => string.Join(' ', topic.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    public string TopicBy => topicBy.Length > 0 ? Server.Texts.Format("Chat_TopicBy", topicBy) : "";
    public bool CanSetTopic => CanWrite && !IsFromElsewhere && Server.May("wired.account.chat.set_topic");

    public LongList<PersonModel> People { get; } = [];

    // Who said no to the invitation to this chat, by the name the server gives.
    private readonly HashSet<string> declined = new(StringComparer.Ordinal);
    internal void Declined(string nick) => declined.Add(nick);
    internal bool HasDeclined(string nick) => declined.Contains(nick);
    /// <summary>The accounts belong to the server, not to a private chat between a few people.</summary>
    public IReadOnlyList<Recipient> Absent => IsPrivate ? [] : Server.Messages.Absent;
    public void WriteTo(Recipient person) => Server.Messages.Start(person, problem => { if (problem is not null) Server.Say(problem); });
    public bool CanWriteToAbsent => Server.Messages.CanLeaveMessages;
    public event Action? AbsentChanged { add => Server.Messages.AbsentChanged += value; remove => Server.Messages.AbsentChanged -= value; }

    public string PeopleText => chat.Joined ? Server.Texts.Format("Chat_PeopleCount", People.Count) : Server.Texts["Chat_People"];

    // With each connection

    private string StartKey => $"{Server.Saved.Id:N}/{Id}";
    /// <summary>The main one always is; a private one is over when one leaves it.</summary>
    public bool CanJoinAtStart => !IsPrivate && Id != 1 && !IsGone;
    public bool JoinsAtStart
    {
        get => Server.App.Preferences.JoinedAtStart.Contains(StartKey);
        set
        {
            if (value == JoinsAtStart) return;
            var others = Server.App.Preferences.JoinedAtStart.Where(chat => chat != StartKey);
            Server.App.Preferences = Server.App.Preferences with { JoinedAtStart = value ? [.. others, StartKey] : [.. others] };
            Changed();
        }
    }

    private bool isStarted;
    /// <summary>Once for a connection: one that is left meanwhile stays left.</summary>
    internal void Begin()
    {
        if (isStarted || !Server.IsOnline || IsAway) return;
        isStarted = true;
        if (JoinsAtStart && CanJoinAtStart && Join.CanExecute(null)) Join.Execute(null);
    }

    public Command Join { get; }
    public Command Leave { get; }

    /// <summary>Why one is not in this chat of a server that is connected, and what is being done about it.</summary>
    public string? Standing => !Server.IsOnline ? null
        : IsAway && !chat.Gone ? AwayText
        : chat.Joined ? null
        : chat.Gone ? Server.Texts[IsPrivate ? "Chat_PrivateGone" : "Chat_Gone"]
        : chat.Joining ? Server.Texts["Chat_Joining"]
        : chat is { Origin: { } from, Problem: "permission_denied" } ? Server.Texts.Format("Linked_ChatRefused", from)
        : chat.Problem is { } problem ? $"{Server.Texts["Chat_NotIn"]} {Server.Reason(problem)}" : Server.Texts["Chat_NotIn"];
    public bool HasStanding => Standing is not null;
    public bool CanJoin => Join.CanExecute(null);
    public bool CanClose => Server.IsOnline && chat.Gone;

    // Commands

    public IReadOnlyList<CommandSuggestion> Suggestions { get; private set; } = [];
    public bool HasSuggestions => Suggestions.Count > 0;

    private string? noticed;
    protected override void DraftChanged()
    {
        teller.Changed(Draft);
        var found = CanWrite ? ChatCommand.Matching(Draft, may => Server.May(may) && (CanSetTopic || may != "wired.account.chat.set_topic")) : [];
        if (Notice != noticed) { noticed = Notice; Changed(nameof(Notice)); }
        if (found.Count == 0 && Suggestions.Count == 0) return;
        Suggestions = [.. found.Select(command => new CommandSuggestion(command.Word, Usage(command), command.NeedsText ? command.Word + " " : command.Word))];
        Changed(nameof(Suggestions));
        Changed(nameof(HasSuggestions));
    }

    private string Usage(ChatCommand command) => Server.Texts[$"Command_{command.Word[1..]}"];

    private protected override string NoticeKey => Notices.KeyOf(Server, "chat", Id.ToString(CultureInfo.InvariantCulture));
    /// <summary>A chat goes on by itself: only what names the user calls them, unless they wish it for everything.</summary>
    private protected override bool IsForUser(Said said) => true;
    private WatchedWord? Watched(string text) => Server.WatchedWords.FirstOrDefault(word => word.IsIn(text));

    private string MentionKey => Notices.KeyOf(Server, "mention", Id.ToString(CultureInfo.InvariantCulture));

    /// <summary>Once, whatever it is: one that names the user, holds a word they watch, and is a message.</summary>
    private protected override void Announce(Said said)
    {
        List<Happening> whats = [Happening.ChatSaid];
        if (said.Color is not null) whats.Insert(0, Happening.Watched);
        if (said.IsMention)
        {
            whats.Insert(0, Happening.Mentioned);
            // In the main chat it is a line already.
            if (Id != 1 && Server.App.Preferences.Told.InChat.Contains(Happening.Mentioned) && Server.Chats.FirstOrDefault(chat => chat.Id == 1) is { } main)
                main.Transcript.Notice(Server.Texts.Format("Told_Mentioned", said.Name, Title, TextOf(said)), said.Person, said.Nick, said.Author);
            if (Server.App.Preferences.Told.Notified.Contains(Happening.Mentioned))
            {
                Server.Notices.Add(whats, MentionKey, Server.Texts.Format("Notice_Mentioned", said.Name), TextOf(said), $"{MentionKey}/{said.Time.ToUnixTimeMilliseconds()}/{said.Id}", $"{Title} · {Server.Name}", showsInFront: true);
                return;
            }
        }
        Server.Notices.Add(whats, NoticeKey, NoticeTitle(said), TextOf(said));
    }

    /// <summary>Too long for the other server, it would be refused.</summary>
    private string? SayAway(string text) => Origin is { } from && Encoding.UTF8.GetByteCount(text) > LongestAway ? Server.Texts.Format("Linked_TooLong", from) : null;
    private string? SayIt(BridgeCommand command, Action<string?> then) { Say(command, then); return null; }

    protected override string? Post(string text, IReadOnlyList<string>? files, Action<string?> then)
    {
        if (!text.StartsWith('/')) return SayAway(text) ?? SayIt(new ChatSayCommand(Id, text, files), then);
        if (files is not null) return Server.Texts["Command_NoFiles"];
        if (ChatCommand.Parse(text) is not var (command, rest))
        {
            var word = text.Split((char[]?)null, 2)[0];
            return Server.Texts.Format("Command_Unknown", word.Length > 40 ? word[..40] : word);
        }
        if (command.NeedsText && rest.Length == 0) return Server.Texts.Format("Command_NeedsText", command.Word);
        switch (command.Word)
        {
            case "/me": return SayAway(rest) ?? SayIt(new ChatMeCommand(Id, rest), then);
            case "/nick": Server.Rename(rest, null, then); break;
            case "/status": Server.Rename(null, rest, then); break;
            case "/topic": SetTopic(rest, then); break;
            case "/broadcast": Server.Ask(new BroadcastSendCommand(rest), then); break;
            case "/afk": Server.Ask(new IdleSetCommand(), then); break;
            // Answered here: nothing goes to the server, nobody else sees the answer.
            case "/clear": Transcript.Clear(); Changed(nameof(ShowsWelcome)); break;
            case "/stats": Transcript.Notice(Server.Statistics()); break;
            case "/help":
                Transcript.Notice(string.Join('\n', new[] { Server.Texts["Command_Title"] }.Concat(ChatCommand.All.Select(known => $"{known.Word} — {Usage(known)}"))));
                break;
        }
        return null;
    }

    public void SetTopic(string text, Action<string?> then) => Server.Ask(new ChatTopicCommand(Id, text), then);

    // What the bridge tells

    public bool ShowsWelcome => Transcript.IsEmpty && chat.Joined;

    internal void Update(Chat now)
    {
        chat = now;
        Refresh();
        if (!wasCut || !now.Joined || IsPrivate) return;
        wasCut = false;
        // Those given during the cut were told to nobody here. Those of the last messages: the servers forget the others.
        foreach (var id in Transcript.Lines.Reverse().Select(line => line.Said).OfType<Said>().Where(said => said.Reactions is not null).Take(20).Select(said => said.Id).ToList())
            Server.Ask(new ChatReactionsCommand(Id, id), _ => { });
    }

    private bool wasCut;

    internal override void Refresh()
    {
        base.Refresh();
        Join.Refresh();
        Leave.Refresh();
        foreach (var model in reactions.Values) model.Refresh();
    }

    internal void SetPeople(IReadOnlyList<Person> people)
    {
        // In the order they came, as everywhere in Wired: the servers number people as they arrive.
        foreach (var person in people) if (person.Id != Server.UserId) Server.HiddenPeople.Follow(person.Id, person.Nick, person.Author);
        People.Replace(people.OrderBy(person => person.Author ?? "", StringComparer.CurrentCultureIgnoreCase).ThenBy(person => person.Id).Select(person => new PersonModel(Server, person, this)));
        PeopleChanged();
        if (Id == 1 && people.FirstOrDefault(person => person.Id == Server.UserId) is { } self) Server.IsNamed(self.Nick);
    }

    private void PeopleChanged()
    {
        Changed(nameof(PeopleText));
        Server.Messages.TellAbsent();
        if (!IsPrivate) return;
        Changed(nameof(Name));
        Changed(nameof(Title));
        Changed(nameof(AccessibleName));
    }

    internal void Apply(ChatPersonEvent change)
    {
        var known = People.FirstOrDefault(person => person.Id == change.Person.Id);
        var isPresent = change.Change is "joined" or "changed";
        var (name, from) = (ThreadModel.Signed(change.Person.Nick, change.Person.Author), change.Person.Author);
        if (isPresent)
        {
            if (change.Person.Id != Server.UserId) Server.HiddenPeople.Follow(change.Person.Id, change.Person.Nick, change.Person.Author);
            else if (Id == 1) Server.IsNamed(change.Person.Nick);
            var (former, formerStatus) = (known?.Name, known?.Status);
            // Another name, status or picture moves nobody. Who comes, comes last.
            if (known is not null) known.Update(change.Person); else Enter(new(Server, change.Person, this));
            if (former is not null && former != name) Tell(Happening.Renamed, Server.Texts.Format("Chat_Renamed", former, name), change.Person);
            else if (formerStatus is not null && formerStatus != change.Person.Status) Tell(Happening.StatusChanged, Server.Texts.Format("Told_Status", name, change.Person.Status), change.Person);
        }
        else
        {
            if (known is not null) People.Remove(known);
            Typing(change.Person.Id, "", isTyping: false);
        }
        PeopleChanged();
        // The session the server had not forgotten yet: the user did not leave.
        if (change.FormerSelf || change.Change == "changed") return;
        if (change.Change is "joined" or "left")
        {
            var isArrival = change.Change == "joined";
            // Of someone hidden, under the nickname they were hidden by.
            var hidden = change.Person.Id == Server.UserId ? null : Server.HiddenPeople.Find(change.Person.Nick, from, user: change.Person.Id);
            // In no chat any more: their number is given to others.
            if (!isArrival) Server.PersonLeft(change.Person.Id);
            var what = isArrival ? Happening.Arrived : Happening.Left;
            if (Server.App.Preferences.Told.InChat.Contains(what)) Transcript.CameOrLeft(hidden?.Nick ?? change.Person.Nick, isArrival, from);
            // One who connects comes in the main chat first: once is enough.
            if (Id == 1 && change.Person.Id != Server.UserId && hidden is null) Server.Notices.Add(what, Notices.KeyOf(Server, "people"), Server.Name, Server.Texts.Format(isArrival ? "Chat_joined" : "Chat_left", name));
        }
        else
        {
            var text = change.By is { Length: > 0 } by ? Server.Texts.Format($"Chat_{change.Change}_by", name, by) : Server.Texts.Format($"Chat_{change.Change}", name);
            var whole = change.Reason is { Length: > 0 } reason ? $"{text} — {reason}" : text;
            Transcript.Notice(whole, change.Person.Id == Server.UserId ? 0 : change.Person.Id, change.Person.Id == Server.UserId ? null : change.Person.Nick, from);
            Server.PersonLeft(change.Person.Id);
            // Told where one is: this chat may not be on screen.
            if (change.Person.Id == Server.UserId) { Server.Say($"{Title} : {whole}"); Server.Notices.Add(Happening.Fault, NoticeKey, $"{Title} — {Server.Name}", whole); }
        }
        Changed(nameof(ShowsWelcome));
    }

    /// <summary>A line here when the user wishes one; a notification once, from the main chat.</summary>
    private void Tell(Happening what, string text, Person person)
    {
        var isSelf = person.Id == Server.UserId;
        if (Server.App.Preferences.Told.InChat.Contains(what)) Transcript.Notice(text, isSelf ? 0 : person.Id, isSelf ? null : person.Nick, person.Author);
        if (Id == 1 && (isSelf || !Server.Hides(person.Nick, person.Author, user: person.Id))) Server.Notices.Add(what, Notices.KeyOf(Server, "people"), Server.Name, text);
    }

    internal void Apply(ChatTopicChangedEvent change)
    {
        // The first is the one that was there; another is news.
        var isNews = topic.Length > 0 && topic != change.Text && change.Nick.Length > 0;
        var by = ThreadModel.Signed(change.Nick, change.Author);
        (topic, topicBy) = (change.Text, by);
        foreach (var name in new[] { nameof(Topic), nameof(HasTopic), nameof(TopicLine), nameof(TopicBy) }) Changed(name);
        if (isNews) Transcript.Notice(change.Text.Length > 0 ? Server.Texts.Format("Chat_TopicChanged", by, TopicLine) : Server.Texts.Format("Chat_TopicRemoved", by), 0, change.Author is null && change.Nick == Server.CurrentNick ? null : change.Nick, change.Author);
    }

    internal void Apply(ChatMessageEvent message)
    {
        Typing(message.Person.Id, "", isTyping: false);
        var nick = message.Person.Nick.Length > 0 ? message.Person.Nick : Server.Texts["Chat_UnknownPerson"];
        var watched = message.Own ? null : Watched(message.Text);
        Hear(new(message.Message ?? "", message.Person.Id, nick, message.Text, message.Own, DateTimeOffset.FromUnixTimeMilliseconds(message.Time), Server.Joined(message.Attachments), message.Action, Server.Icon(message.Person.Icon), Reactions: ReactionsOf(message.Message), Web: WebPicture.In(Server, message.Text), Color: watched?.Color, Naming: message.Mention == true ? Server.Naming() : null, Sharing: message.Action ? null : Server.Sharing, Author: message.Person.Author));
        if (!IsPrivate) history.Add(new(nick, message.Text, message.Own, message.Action, message.Time, message.Attachments.Count > 0 ? [.. message.Attachments.Select(file => file.Name)] : null, message.Person.Author));
        Changed(nameof(ShowsWelcome));
    }

    // Who is writing

    private List<string> Typists => [.. typing.Where(one => !Server.Hides(one.Value.Nick, one.Value.Origin, user: one.Key)).Select(one => ThreadModel.Signed(one.Value.Nick, one.Value.Origin))];
    public string TypingText => Typists switch
    {
        [] => "",
        [var only] => Server.Texts.Format("Chat_Typing", only),
        [var first, var second] => Server.Texts.Format("Chat_TypingTwo", first, second),
        _ => Server.Texts["Chat_TypingMany"],
    };

    public bool HasTyping => Typists.Count > 0;

    internal void Apply(ChatTypingChangedEvent change) => Typing(change.User, change.Nick, change.Typing);

    private void Typing(uint user, string nick, bool isTyping)
    {
        if (isTyping)
        {
            typing[user] = (nick, People.FirstOrDefault(person => person.Id == user)?.Origin, Server.Clock.GetUtcNow() + TypingLasts);
            Server.Thread.PostAfter(TypingLasts, ForgetTyping);
        }
        else if (!typing.Remove(user)) return;
        Changed(nameof(TypingText));
        Changed(nameof(HasTyping));
    }

    private void ForgetTyping()
    {
        var now = Server.Clock.GetUtcNow();
        foreach (var user in typing.Where(entry => entry.Value.Until <= now).Select(entry => entry.Key).ToList()) Typing(user, "", isTyping: false);
    }

    internal void ConnectionLost()
    {
        (wasCut, isStarted) = (true, false);
        People.Clear();
        Transcript.ForgetNumbers();
        typing.Clear();
        teller.Forget();
        Refresh();
    }
}
