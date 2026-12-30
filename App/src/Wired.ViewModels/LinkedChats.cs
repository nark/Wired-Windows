using System.Text;
using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>The title above the public chats another server shares.</summary>
public sealed class ChatSection : Observable
{
    private readonly ServerModel server;
    internal ChatSection(ServerModel server, string origin) => (this.server, Origin) = (server, origin);

    public string Origin { get; }
    public string Name => server.Texts.Format("Linked_BoardName", Origin);
    internal IReadOnlyList<ChatModel> Chats { get; set; } = [];
    /// <summary>That server does not answer.</summary>
    public bool IsAway => Chats.Count > 0 && Chats.All(chat => chat.IsAway);
    public bool IsFolded => server.App.Preferences.FoldedBoards.Contains(FoldKey);
    internal string FoldKey => $"{server.Saved.Id:N}/chats/{Origin}";
    // Open, each chat says its own.
    public int Unread => IsFolded ? Chats.Sum(chat => chat.Unread) : 0;
    public bool HasUnread => Unread > 0;
    public int Mentions => IsFolded ? Chats.Sum(chat => chat.Mentions) : 0;
    public bool HasMentions => Mentions > 0;

    /// <summary>For who runs this server.</summary>
    internal LinkedServerModel? Link => server.Administration.Links is { IsAllowed: true } links ? links.All.FirstOrDefault(link => link.Name == Origin) : null;
    public bool CanHide => Link is not null;
    public void Hide(Action<string?> then) { if (Link is { } link) server.Administration.Links.Hide(link, then); }

    internal void Refresh() => Changed(string.Empty);
    public override string ToString() => Name;
}

/// <summary>The public chats other servers share, after those of this one: read and written in like the others, by people of both.</summary>
public sealed partial class ServerModel
{
    private readonly Dictionary<string, ChatSection> chatSections = [];

    /// <summary>The chats (<see cref="ChatModel"/>), and the titles of those of other servers (<see cref="ChatSection"/>).</summary>
    public LongList<object> ListedChats { get; } = [];

    private void ListChats()
    {
        List<object> wanted = [.. Chats.Where(chat => !chat.IsFromElsewhere)];
        foreach (var group in Chats.Where(chat => chat.IsFromElsewhere).GroupBy(chat => chat.Origin!).OrderBy(group => group.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            if (!chatSections.TryGetValue(group.Key, out var section)) chatSections[group.Key] = section = new(this, group.Key);
            section.Chats = [.. group.OrderBy(chat => chat.Name, StringComparer.CurrentCultureIgnoreCase)];
            wanted.Add(section);
            if (!section.IsFolded) wanted.AddRange(section.Chats);
            section.Refresh();
        }
        if (!wanted.SequenceEqual(ListedChats)) ListedChats.Become(wanted);
        // In sight again, the one that is read is the chosen one.
        ChatsListed?.Invoke();
    }

    public event Action? ChatsListed;
    internal void SectionsChanged() { foreach (var section in chatSections.Values) section.Refresh(); }

    public void Fold(ChatSection section, bool isFolded)
    {
        if (section.IsFolded == isFolded) return;
        var others = app.Preferences.FoldedBoards.Where(key => key != section.FoldKey);
        app.Preferences = app.Preferences with { FoldedBoards = isFolded ? [.. others, section.FoldKey] : [.. others] };
        ListChats();
    }

    // Sharing one of this server

    private (uint Chat, Action<ShareDraft?, string?> Then)? chatSharesAsked;

    /// <summary>With whom it is shared is asked first.</summary>
    public void Share(ChatModel chat, Action<ShareDraft?, string?> then)
    {
        chatSharesAsked = (chat.Id, then);
        Ask(new ChatSharesCommand(chat.Id), problem =>
        {
            if (chatSharesAsked is not { } asked || asked.Chat != chat.Id) return;
            chatSharesAsked = null;
            asked.Then(null, problem ?? Reason("invalid_answer"));
        });
    }

    private void Apply(ChatSharesEvent e)
    {
        if (chatSharesAsked is not { } asked || asked.Chat != e.Chat) return;
        chatSharesAsked = null;
        if (Chat(e.Chat) is { } chat) asked.Then(new(this, chat, e.Links, e.Writable), null); else asked.Then(null, Reason("chat_not_found"));
    }

    /// <summary>Why another server did not take a text, which is still there.</summary>
    internal string LinkedProblem(string code, string origin) => code switch
    {
        "link_unreachable" => Texts.Format("Linked_WriteAway", origin),
        "link_busy" => Texts.Format("Linked_WriteBusy", origin),
        "permission_denied" => Texts.Format("Linked_WriteRefused", origin),
        "board_not_found" or "thread_not_found" or "post_not_found" or "chat_not_found" => Texts["Linked_WriteGone"],
        _ => Reason(code),
    };

    /// <summary>For a reaction, a name comes with its server: "Paul · The Workshop".</summary>
    internal bool HidesNamed(string name) => HidesSomebody && (Hides(name) || name.LastIndexOf(" · ", StringComparison.Ordinal) is > 0 and var at && Hides(name[..at], name[(at + 3)..]));
}

public sealed partial class ChatModel
{
    /// <summary>What goes to the other servers in one message.</summary>
    internal const int LongestAway = 32 * 1024;

    /// <summary>The linked server that shares it. Null: it is of this one.</summary>
    public string? Origin => chat.Origin;
    public bool IsFromElsewhere => chat.Origin is not null;
    /// <summary>That server does not answer. One is in it all the same, and it goes on when it is back.</summary>
    public bool IsAway => IsFromElsewhere && chat.Available == false;
    public bool IsDim => IsGone || IsAway;
    private bool IsReadOnlyHere => IsFromElsewhere && chat.Writable == false;
    /// <summary>The linked servers it can be read on too.</summary>
    private IReadOnlyList<string> Readers => chat.SharedWith ?? [];
    public bool CanShare => !IsPrivate && !IsGone && !IsFromElsewhere && Server.Administration.Links is { IsAllowed: true, HasAny: true };

    /// <summary>Under the title: where what one writes goes. Null for most.</summary>
    public string? SourceText => Origin is { } from ? Server.Texts.Format(IsReadOnlyHere ? "Linked_ChatReadOnly" : "Linked_ChatShared", from)
        : Readers.Count > 0 ? Server.Texts.Format("Linked_AlsoRead", Server.Boards.Named(Readers)) : null;
    /// <summary>All of it: the line is cut when there is no room.</summary>
    public string? SourceTip => Readers.Count > 1 ? string.Join(", ", Readers) : SourceText;
    public bool HasSource => SourceText is not null;
    public string SourceGlyph => IsFromElsewhere ? FilesModel.LinkGlyph : FilesModel.ReadersGlyph;
    /// <summary>In the list, before what is not read: one of this server that others read too.</summary>
    public bool IsSharedHere => !IsFromElsewhere && Readers.Count > 0;
    public string? MarkTip => IsSharedHere ? Server.Texts.Format("Linked_AlsoRead", string.Join(", ", Readers)) : null;
    public override string AccessibleName => IsSharedHere ? $"{base.AccessibleName}, {MarkTip}" : base.AccessibleName;

    public override bool CanAttach => base.CanAttach && !IsFromElsewhere;
    public override string? AttachProblem => Origin is { } from && CanWrite ? Server.Texts.Format("Linked_NoChatFiles", from) : null;

    private bool IsTooLong => Draft.Length > LongestAway / 4 && Encoding.UTF8.GetByteCount(Draft) > LongestAway;
    /// <summary>Said here, and not on the servers it is shared with.</summary>
    public override string? Notice => Readers.Count == 0 || !CanWrite ? null
        : IsTooLong ? Server.Texts.Format("Linked_TooLong", Server.Boards.Named(Readers))
        : Files.HasAny ? Server.Texts.Format("Linked_FilesStay", Server.Boards.Named(Readers)) : null;

    /// <summary>To another server, what is refused comes back with what to do.</summary>
    private void Say(BridgeCommand command, Action<string?> then)
    {
        if (Origin is { } from) Server.AskWithCode(command, code => then(code is null ? null : Server.LinkedProblem(code, from))); else Server.Ask(command, then);
    }

    /// <summary>Those of here, then those of each other server, in the order they came.</summary>
    private void Enter(PersonModel person)
    {
        var at = People.Count;
        while (at > 0 && Compare(People[at - 1], person) > 0) at--;
        People.Insert(at, person);
    }

    private static int Compare(PersonModel one, PersonModel other) => StringComparer.CurrentCultureIgnoreCase.Compare(one.Origin ?? "", other.Origin ?? "");
}
