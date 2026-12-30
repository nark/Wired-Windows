namespace Wired.ViewModels;

/// <summary>Someone the user chose not to see, as they were named then.</summary>
/// <param name="Login">Their account, when it is known and theirs alone.</param>
/// <param name="Origin">The linked server they come from. Null for those of the server itself.</param>
public sealed record HiddenPerson(string Nick, string? Login = null, string? Origin = null);

/// <summary>
/// The people the user chose not to see on one server. The same rule in all the clients, which is that of HiddenPeople in
/// WiredSwift, with its cases: a nickname is hidden, whatever its case; somebody of another server is known by its name too;
/// and who changes their nickname stays hidden until they leave.
/// </summary>
public sealed class HiddenPeople
{
    private readonly record struct Key(string Nick, string? Origin);

    /// <summary>Those connected now, as they were hidden. Their numbers are given to others later: they are not kept.</summary>
    private readonly Dictionary<uint, Key> present = [];
    /// <summary>Made anew at each change: a search reads it away from the window.</summary>
    private Dictionary<Key, HiddenPerson> known = [];

    /// <summary>In the order they were hidden.</summary>
    public IReadOnlyList<HiddenPerson> People { get; private set; } = [];
    public bool IsEmpty => People.Count == 0;

    private static string Simplified(string text)
    {
#pragma warning disable CA1308 // As WiredSwift does.
        try { return text.Trim().Normalize().ToLowerInvariant(); } catch (ArgumentException) { return text; }
#pragma warning restore CA1308
    }

    private static Key KeyOf(string nick, string? origin) => new(Simplified(nick), origin is null || Simplified(origin) is not { Length: > 0 } from ? null : from);
    private static Key KeyOf(HiddenPerson person) => KeyOf(person.Nick, person.Origin);
    /// <summary>"guest" is that of all the visitors, and the accounts of another server are not those of this one.</summary>
    private static string? Known(string? login, Key key) => login is not { Length: > 0 } || login == "guest" || key.Origin is not null ? null : login;

    private void Become(IReadOnlyList<HiddenPerson> people)
    {
        People = people;
        Dictionary<Key, HiddenPerson> made = [];
        foreach (var person in people) made.TryAdd(KeyOf(person), person);
        known = made;
        foreach (var gone in present.Where(one => !made.ContainsKey(one.Value)).Select(one => one.Key).ToList()) present.Remove(gone);
    }

    /// <summary>Those that were kept, or that another connection to the same server has just changed.</summary>
    public void Take(IReadOnlyList<HiddenPerson> people) => Become(people);

    /// <summary>False when the nickname is empty, or that of the user.</summary>
    public bool Hide(string nick, string? origin = null, string? login = null, uint? user = null, string? ownNick = null)
    {
        var key = KeyOf(nick, origin);
        if (key.Nick.Length == 0 || ownNick is not null && key == KeyOf(ownNick, null)) return false;
        login = Known(login, key);
        if (!known.ContainsKey(key)) Become([.. People, new(nick.Trim(), login, key.Origin is null ? null : origin!.Trim())]);
        else if (login is not null) Become([.. People.Select(person => KeyOf(person) == key ? person with { Login = login } : person)]);
        if (user is { } number) present[number] = key;
        return true;
    }

    public void Show(string nick, string? origin = null, string? login = null, uint? user = null)
    {
        // They may have another nickname now than the one they were hidden by.
        HashSet<Key> keys = [KeyOf(nick, origin)];
        login = Known(login, keys.First());
        if (user is { } number && present.Remove(number, out var former)) keys.Add(former);
        if (login is not null) keys.UnionWith(People.Where(person => person.Login == login).Select(KeyOf));
        Become([.. People.Where(person => !keys.Contains(KeyOf(person)))]);
    }

    /// <summary>As they were hidden, or null when they are not.</summary>
    public HiddenPerson? Find(string nick, string? origin = null, string? login = null, uint? user = null)
    {
        if (known.Count == 0) return null;
        if (user is { } number && present.TryGetValue(number, out var former)) return known.GetValueOrDefault(former);
        var key = KeyOf(nick, origin);
        if (known.TryGetValue(key, out var found)) return found;
        return Known(login, key) is { } account ? People.FirstOrDefault(person => person.Login == account) : null;
    }

    public bool Hides(string nick, string? origin = null, string? login = null, uint? user = null) => Find(nick, origin, login, user) is not null;

    /// <summary>For what is read away from the window: those of now, whatever is hidden meanwhile.</summary>
    public Func<string, string?, bool> Now()
    {
        var those = known;
        return (nick, origin) => those.Count > 0 && those.ContainsKey(KeyOf(nick, origin));
    }

    /// <summary>Somebody comes, or has another nickname.</summary>
    public void Follow(uint user, string nick, string? origin = null) { if (!present.ContainsKey(user) && Find(nick, origin) is { } person) present[user] = KeyOf(person); }
    public void Forget(uint user) => present.Remove(user);
    public void ForgetEverybodyPresent() => present.Clear();
}

/// <summary>Whom a menu speaks of, and what they wrote when there is something. All that is needed to hide them, or to report them.</summary>
/// <param name="User">Only while they are connected.</param>
/// <param name="Quote">A picture or a file is only named.</param>
public sealed record Concerned(string Nick, string? Origin = null, string? Login = null, uint? User = null, uint? Chat = null, string? Thread = null, string? Post = null, string Quote = "")
{
    /// <summary>With their server, when it is another one.</summary>
    public string Name => ThreadModel.Signed(Nick, Origin);
}

/// <summary>Someone hidden, in the settings.</summary>
public sealed class HiddenRow(AppModel app, string server, HiddenPerson person)
{
    public string Name => ThreadModel.Signed(person.Nick, person.Origin);
    /// <summary>What a screen reader says of the button.</summary>
    public string ShowText => app.Texts.Format("Hiding_Show", Name);
    public void Show() => app.ShowAgain(server, person);
}

/// <summary>A server on which someone is hidden.</summary>
public sealed record HiddenGroup(string Name, IReadOnlyList<HiddenRow> People);

public sealed partial class AppModel
{
    /// <summary>Someone was hidden, or shown again.</summary>
    public event Action? HidingChanged;

    /// <summary>By server, under the name the user gave it. One that is no longer a favourite goes by its address.</summary>
    public IReadOnlyList<HiddenGroup> Hidden =>
    [
        .. preferences.HiddenPeople.Where(one => one.Value.Count > 0)
            .Select(one => new HiddenGroup(Servers.FirstOrDefault(server => server.HidingKey == one.Key)?.Name ?? one.Key, [.. one.Value.Select(person => new HiddenRow(this, one.Key, person))]))
            .OrderBy(group => group.Name, StringComparer.CurrentCultureIgnoreCase),
    ];

    internal void ShowAgain(string server, HiddenPerson person) => KeepHidden(server, [.. (preferences.HiddenPeople.GetValueOrDefault(server) ?? []).Where(known => known != person)]);

    /// <summary>On this computer alone, for all the connections to that server.</summary>
    internal void KeepHidden(string server, IReadOnlyList<HiddenPerson> people)
    {
        var all = preferences.HiddenPeople.Where(one => one.Key != server).ToDictionary(one => one.Key, one => one.Value);
        if (people.Count > 0) all[server] = people;
        Preferences = preferences with { HiddenPeople = all };
        HidingChanged?.Invoke();
    }
}

public sealed partial class ServerModel
{
    internal HiddenPeople HiddenPeople { get; } = new();
    /// <summary>The server itself, whatever the account: the same people are on it.</summary>
#pragma warning disable CA1308 // The names of hosts are written so.
    internal string HidingKey => Address.ToLowerInvariant();
#pragma warning restore CA1308

    internal bool HidesSomebody => !HiddenPeople.IsEmpty;
    internal bool Hides(string nick, string? origin = null, string? login = null, uint? user = null) => HiddenPeople.Hides(nick, origin, login, user);

    private IReadOnlyList<HiddenPerson> KeptHidden => app.Preferences.HiddenPeople.GetValueOrDefault(HidingKey) ?? [];

    /// <summary>In the settings, on another connection to the same server, or because this one has another address now.</summary>
    private void HiddenMayHaveChanged()
    {
        if (KeptHidden.SequenceEqual(HiddenPeople.People)) return;
        HiddenPeople.Take(KeptHidden);
        foreach (var person in Everyone().Where(person => !person.IsSelf)) HiddenPeople.Follow(person.Id, person.Nick, person.Origin);
        ShowHiding();
    }

    public bool CanHide(Concerned person) => !IsHidden(person) && new HiddenPeople().Hide(person.Nick, person.Origin, ownNick: CurrentNick);
    public bool IsHidden(Concerned person) => Hides(person.Nick, person.Origin, person.Login, person.User);

    /// <summary>At once, and without a question: it is as easily undone.</summary>
    public void Hide(Concerned person)
    {
        if (!HiddenPeople.Hide(person.Nick, person.Origin, person.Login, person.User, CurrentNick)) return;
        app.KeepHidden(HidingKey, HiddenPeople.People);
        ShowHiding();
    }

    public void ShowAgain(Concerned person)
    {
        HiddenPeople.Show(person.Nick, person.Origin, person.Login, person.User);
        app.KeepHidden(HidingKey, HiddenPeople.People);
        ShowHiding();
    }

    /// <summary>Everywhere on this server: nothing is lost, what is hidden waits.</summary>
    private void ShowHiding()
    {
        foreach (var chat in Chats) chat.HidingChanged();
        Messages.HidingChanged();
        Boards.HidingChanged();
        Sharing.HidingChanged();
        InvitationsChanged();
        if (!HasInvitation) Notices.Remove(Notices.KeyOf(this, "invitation"));
        ChatSearch.Again();
        MessageSearch.Again();
        UnreadChanged();
        // What came back on screen is read.
        app.ShownRead(this);
    }

    /// <summary>Whether that person is still there under that name: the number of who leaves goes to another.</summary>
    private uint? Present(uint user, string nick) => user != 0 && Everyone().Any(person => person.Id == user && person.Nick == nick) ? user : null;

    /// <summary>In no chat any more: their number is given to others later.</summary>
    internal void PersonLeft(uint user)
    {
        if (Everyone().Any(person => person.Id == user)) return;
        HiddenPeople.Forget(user);
        foreach (var chat in Chats) chat.Transcript.ForgetNumbers(user);
    }

    // Whom one can hide or report. Null for what is the user's own.

    public Concerned? About(PersonModel person) => person.IsSelf ? null : new(person.Nick, person.Origin, User: Present(person.Id, person.Nick));

    public Concerned? About(ChatModel chat, Line line) => line is not { Said: { IsOwn: false, Nick: { Length: > 0 } nick } said } || nick == Texts["Chat_UnknownPerson"] ? null
        : new(said.Nick, said.Author, User: Present(said.Person, said.Nick), Chat: chat.Id, Quote: Quoting(said.Text, said.Attachments));

    /// <summary>A private message, or without one the person the conversation is with.</summary>
    public Concerned? About(ConversationModel talk, Line? line = null)
    {
        if (line is null ? talk.IsAnnouncements : line.Said is not { IsOwn: false }) return null;
        var quote = line?.Said is not { } said || said.Text == Texts["Conversation_Unreadable"] ? "" : Quoting(said.Text, said.Attachments);
        return talk.IsAnnouncements ? line!.Nick.Length == 0 ? null : new(line.Nick, Quote: quote) : new(talk.Nick, Login: talk.Login, User: talk.User, Quote: quote);
    }

    public Concerned? About(ThreadModel thread)
    {
        if (thread.IsOwn || thread.Nick.Length == 0) return null;
        var first = Boards.Posts.FirstOrDefault(post => post.HasSubject && post.Thread == thread);
        return new(thread.Nick, thread.Summary.Author, Thread: thread.Id, Quote: Short(string.Join('\n', new[] { thread.Subject, first is null ? "" : Quoting(first.Text, first.Attachments) }.Where(part => part.Length > 0))));
    }

    public Concerned? About(PostModel post) => post.HasSubject ? About(post.Thread)
        : post.IsOwn || post.Nick.Length == 0 ? null : new(post.Nick, post.Raw.Author, Thread: post.Thread.Id, Post: post.Id, Quote: Quoting(post.Text, post.Attachments));

    /// <summary>What was written, and the names of what is with it: a picture is not sent.</summary>
    private static string Quoting(string text, IReadOnlyList<AttachmentModel> files) =>
        Short(string.Join('\n', files.Select(file => file.IsImage ? $"[picture: {file.Name}]" : $"[file: {file.Name}]").Prepend(MessageText.WithoutPlaces(text).Trim()).Where(part => part.Length > 0)));

    private static string Short(string text) => text.Length <= ReportDraft.LongestQuote ? text : text[..(char.IsHighSurrogate(text[ReportDraft.LongestQuote - 1]) ? ReportDraft.LongestQuote - 1 : ReportDraft.LongestQuote)];
}
