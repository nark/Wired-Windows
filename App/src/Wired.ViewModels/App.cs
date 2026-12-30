using System.Collections.ObjectModel;
using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>The program lacks its part that talks to the servers, or has that of another version.</summary>
public enum Obstacle { Missing, OtherVersion }

/// <summary>The whole application, without its windows.</summary>
public sealed partial class AppModel : Observable, IDisposable
{
    private readonly IServerStore store;
    private readonly IPreferenceStore choices;
    private Preferences preferences;
    private readonly EventPump pump;
    private readonly Dictionary<ulong, ServerModel> sessions = [];
    private ServerModel? selected;
    private bool isActive = true;

    public AppModel(IWiredBridge bridge, IServerStore store, ISecretStore secrets, IHistoryStore history, IPreferenceStore choices, ITexts texts, IInterfaceThread thread, TimeProvider? clock = null)
    {
        (this.choices, preferences, Notices) = (choices, choices.LoadPreferences(), new(this));
        (Bridge, this.store, Secrets, History, Texts, Thread, Clock) = (bridge, store, secrets, new HistoryKeeper(history, thread, error => Faulted?.Invoke(error, "the history")), texts, thread, clock ?? TimeProvider.System);
        Errors = new(texts, thread, Clock);
        Transfers = new(this);
        pump = new(thread, Apply);
        bridge.Received += pump.Add;
        foreach (var server in store.Load()) Servers.Add(new(this, server));
        selected = Servers.FirstOrDefault(server => server.Saved.Id == preferences.LastServer) ?? Servers.FirstOrDefault();
        DraftFiles.ForgetAll();
        WaitForMidnight();
    }

    /// <summary>For the pictures of the web that the user asks for.</summary>
    public IWebFetcher Web { get => field ??= new WebFetcher(); set; }
    /// <summary>The files of the messages, for as long as the program is open.</summary>
    public AttachmentStore Attachments { get => field ??= new AttachmentStore(); set; }
    public TransfersCenter Transfers { get; }
    internal IWiredBridge Bridge { get; }
    internal ISecretStore Secrets { get; }
    internal ITexts Texts { get; }
    internal HistoryKeeper History { get; }
    internal IInterfaceThread Thread { get; }
    internal TimeProvider Clock { get; }
    public ObservableCollection<ServerModel> Servers { get; } = [];
    public bool HasServers => Servers.Count > 0;

    /// <summary>
    /// Why this program can connect to nothing, in plain words; null when all is well. It is told once,
    /// instead of buttons that would lead nowhere.
    /// </summary>
    public Obstacle? Obstacle
    {
        get;
        set
        {
            if (!Set(ref field, value)) return;
            Changed(nameof(CanConnect));
            // What was asked while the library was being loaded leads nowhere.
            if (value is not null) foreach (var server in Servers) server.Close();
        }
    }

    public bool CanConnect => Obstacle is null;

    /// <summary>What would be cut by closing now.</summary>
    public int TransfersUnderWay => Servers.Sum(server => server.Transfers.Running);

    // Servers in a window of their own

    /// <summary>The server is shown in its own window, or comes back in the main one.</summary>
    public event Action<ServerModel>? ApartChanged;
    /// <summary>The window that shows a server must come in front. Null: the main one, whatever it shows.</summary>
    public event Action<ServerModel?>? ForwardAsked;

    /// <summary>In a window of its own, and there alone. Asked for again, that window comes in front.</summary>
    public void TakeApart(ServerModel server)
    {
        if (!Servers.Contains(server)) return;
        if (!server.IsApart)
        {
            // Out of the main window first: two pages for one server would both follow it.
            server.IsApart = true;
            if (selected == server) { selected = null; Leaves(server); Select(Beside(Servers.IndexOf(server))); }
            KeepApart();
            ApartChanged?.Invoke(server);
            AskShown(server);
        }
        ForwardAsked?.Invoke(server);
    }

    /// <summary>Its window is closed: nothing is cut nor lost, the server is again one of those of the main window.</summary>
    public void BringBack(ServerModel server)
    {
        if (!server.IsApart) return;
        Leaves(server);
        server.IsApart = false;
        if (front == server) front = null;
        KeepApart();
        ApartChanged?.Invoke(server);
        if (selected is null && Servers.Contains(server)) Select(server);
    }

    private static void Leaves(ServerModel server) => server.Hidden();

    /// <summary>The nearest one that the main window may show.</summary>
    private ServerModel? Beside(int index) => Servers.Select((server, at) => (server, at)).Where(one => !one.server.IsApart).OrderBy(one => Math.Abs(one.at - index)).Select(one => one.server).FirstOrDefault();

    private void Select(ServerModel? server)
    {
        selected = server;
        Changed(nameof(Selected));
        Changed(nameof(HasSelected));
        if (server is not null) AskShown(server);
    }

    private static string KeyOf(ServerModel server) => server.Saved.Id.ToString("N");
    private void KeepApart()
    {
        string[] now = [.. Servers.Where(server => server is { IsApart: true, IsTemporary: false }).Select(KeyOf)];
        if (!now.SequenceEqual(preferences.ApartOpen)) Preferences = preferences with { ApartOpen = now };
    }

    /// <summary>Where the window of a server was, the last time.</summary>
    public WindowPlace? PlaceOf(ServerModel server) => preferences.ApartPlaces.GetValueOrDefault(KeyOf(server));
    public void KeepPlace(ServerModel server, WindowPlace? place)
    {
        if (place is null || server.IsTemporary || !Servers.Contains(server) || PlaceOf(server) == place) return;
        Preferences = preferences with { ApartPlaces = new Dictionary<string, WindowPlace>(preferences.ApartPlaces) { [KeyOf(server)] = place } };
    }

    /// <summary>Those that had their window when Wired was closed. The main one is there already, and stays in front.</summary>
    public void OpenFormerWindows()
    {
        foreach (var server in Servers.Where(server => preferences.ApartOpen.Contains(KeyOf(server)) && !server.IsApart).ToList()) TakeApart(server);
        ForwardAsked?.Invoke(null);
    }

    /// <summary>On screen, wherever: in the main window or in its own.</summary>
    internal bool IsOnScreen(ServerModel server) => server.IsApart || selected == server;

    /// <summary>To the window that shows it, which comes in front.</summary>
    /// <summary>On screen: chosen in the main window, or its own window brought in front.</summary>
    public void Bring(ServerModel server) { if (!server.IsApart) Selected = server; ForwardAsked?.Invoke(server); }

    /// <summary>For the window, when the application ends.</summary>
    public void Leaving(WindowPlace? window)
    {
        foreach (var chat in Servers.SelectMany(server => server.Chats)) chat.SaveHistory();
        foreach (var server in Servers) server.Transfers.Keep();
        Preferences = preferences with { LastServer = selected is { IsTemporary: false } ? selected.Saved.Id : null, Window = window ?? preferences.Window };
    }

    /// <summary>What was kept of the public chats, on all the servers.</summary>
    public void ForgetChats() => History.ForgetChats();

    /// <summary>The list on screen was put in another order.</summary>
    public void KeepOrder() => SaveServers();

    public void Move(ServerModel server, int by)
    {
        var (from, to) = (Servers.IndexOf(server), Servers.IndexOf(server) + by);
        if (from < 0 || to < 0 || to >= Servers.Count) return;
        Servers.Move(from, to);
        SaveServers();
    }

    internal ServerModel? Find(string host, uint port) => Servers.FirstOrDefault(server => server.Saved.Host.Equals(host, StringComparison.OrdinalIgnoreCase) && server.Saved.Port == port);
    internal static SavedServer Visitor(string host, uint port, string name = "") => new(Guid.NewGuid(), name.Length > 0 ? name : host, host, port, "guest", "", "", ConnectsAtStart: false, Reconnects: true);
#pragma warning disable CA1822 // Read as what the application offers.
    internal SavedServer VisitorAt(string host, uint port) => Visitor(host, port);
#pragma warning restore CA1822

    /// <summary>An address that waits for an answer. One at a time: a page that opens a hundred of them opens one question.</summary>
    public LinkRequest? Link { get; private set; }
    public event Action<LinkRequest>? LinkAsked;
    internal void Answered(LinkRequest request) { if (Link == request) Link = null; }

    /// <summary>An address another program gives: of a server, of something shared on one, or an invitation.</summary>
    public bool FollowFromOutside(string address) => address.StartsWith("wired3:", StringComparison.OrdinalIgnoreCase) ? FollowShared(address) : Follow(address);

    /// <summary>A wired:// address was clicked, here or in another program. It connects to nothing and fetches nothing: a question is asked.</summary>
    /// <returns>False when no window comes forward for it.</returns>
    public bool Follow(string address)
    {
        if (InvitationLink.Is(address)) return FollowInvitation(address);
        if (!CanConnect || Link is not null) return false;
        if (WiredLink.Parse(address) is not { } link) { Tell(Texts["Link_Invalid"]); return false; }
        var known = link.Host.Length == 0 ? Current is { IsOnline: true } here ? here : null : Find(link.Host, link.Port);
        if (link.Host.Length == 0 && known is null) { Tell(Texts["Link_Nowhere"]); return false; }
        // There already, and nothing to fetch: there is nothing to accept.
        if (known is { IsOnline: true } && link.Path is null) { Bring(known); return true; }
        Link = new(this, link, known);
        LinkAsked?.Invoke(Link);
        return true;
    }

    /// <summary>
    /// A thread, a post, a file or a folder, from a link in a message: shown on the server it was said on, or on the connected one it
    /// names. A file of a server one is not on is asked for as the wired:// addresses are.
    /// </summary>
    public bool FollowShared(string address)
    {
        if (InvitationLink.Is(address)) return FollowInvitation(address);
        if (SharedLink.Parse(address) is not { } link) { Tell(Texts["Link_Invalid"]); return false; }
        var server = link.Server is not { } named ? Current is { IsOnline: true } here ? here : null
            : Servers.FirstOrDefault(one => one.IsOnline && one.Address.Equals(named, StringComparison.OrdinalIgnoreCase));
        if (server is not null) { server.Show(link.OnItsServer); return true; }
        if (link is { Server: not null, Path: not null }) return Follow("wired" + link.ToString()["wired3".Length..]);
        Tell(Texts["Chat_LinkElsewhere"]);
        return false;
    }

    // Servers one only passes by

    /// <summary>Connects without adding to the favourites: gone when Wired closes, with nothing written. One that is known is used as it is.</summary>
    internal ServerModel? ConnectOnce(SavedServer server, byte[]? password)
    {
        if (!CanConnect) return null;
        if (Servers.FirstOrDefault(known => known.Saved.Host == server.Host && known.Saved.Port == server.Port && known.Saved.Login == server.Login) is { } there)
        {
            if (password is not null && there.IsTemporary) there.HoldPassword(password);
            Bring(there);
            if (there.Connect.CanExecute(null)) there.Connect.Execute(null);
            return there;
        }
        History.PassBy(server.Id);
        var made = new ServerModel(this, server with { ConnectsAtStart = false }, isTemporary: true);
        if (password is not null) made.HoldPassword(password);
        Servers.Add(made);
        Changed(nameof(HasServers));
        Selected = made;
        made.Open();
        return made;
    }

    /// <summary>The same as Save, without keeping it.</summary>
    public bool ConnectOnly(ServerDraft draft) => draft.Server is { } server && ConnectOnce(server, draft is { IsPasswordTouched: true, Password.Length: > 0 } ? System.Text.Encoding.UTF8.GetBytes(draft.Password) : null) is not null;

    /// <summary>To the favourites, connected or not: nothing is cut.</summary>
    public void Keep(ServerModel server)
    {
        if (!server.IsTemporary) return;
        History.Keep(server.Saved.Id);
        if (server.HeldPassword is { } password && !Secrets.Write(server.Saved.SecretName, password)) Tell(Texts["App_PasswordNotSaved"], server);
        server.Kept();
        SaveServers();
        choices.SavePreferences(WithoutPassing(preferences));
    }

    /// <summary>What was folded on a server one passes by is remembered as long as it is there, and not written.</summary>
    private Preferences WithoutPassing(Preferences all)
    {
        HashSet<string> passing = [.. Servers.Where(server => server.IsTemporary).Select(server => $"{server.Saved.Id:N}/")];
        return passing.Count == 0 ? all : all with { FoldedBoards = Others(all.FoldedBoards), PublishedBoards = Others(all.PublishedBoards), JoinedAtStart = Others(all.JoinedAtStart), KnownChats = Others(all.KnownChats) };
        // Each of them begins with the number of its server.
        IReadOnlyList<string> Others(IReadOnlyList<string> lines) => [.. lines.Where(line => !passing.Any(start => line.StartsWith(start, StringComparison.Ordinal)))];
    }

    /// <summary>How wide the user made a list. Null: as it was made.</summary>
    public double? WidthOf(string list) => preferences.Widths.TryGetValue(list, out var width) && double.IsFinite(width) ? width : null;
    public void KeepWidth(string list, double? width)
    {
        if (WidthOf(list) == width) return;
        var now = preferences.Widths.Where(known => known.Key != list).ToDictionary(known => known.Key, known => known.Value);
        if (width is { } wanted) now[list] = Math.Round(wanted);
        Preferences = preferences with { Widths = now };
    }

    public ServerDraft NewDraft() => new(null, usualNick: preferences.Nick);
    public ServerDraft DraftOf(ServerModel server) => new(server.Saved, usualNick: preferences.Nick);

    public Notices Notices { get; }

    /// <summary>The shortcut of each action, for every window: a change is written at once.</summary>
    public ShortcutTable Shortcuts => field ??= ClientActions.Table(preferences.Shortcuts, chosen => Preferences = preferences with { Shortcuts = chosen });

    public Preferences Preferences
    {
        get => preferences;
        set
        {
            var former = preferences;
            if (!Set(ref preferences, value)) return;
            // What is already on the screen of someone who hides it, or wants none, goes at once.
            if (former.Notifies && !value.Notifies || former.ShowsText && !value.ShowsText) Notices.RemoveAll();
            foreach (var server in Servers) server.PreferencesChanged(former);
            if (!choices.SavePreferences(WithoutPassing(value))) Tell(Texts["App_PreferencesNotSaved"]);
        }
    }

    /// <summary>A notification was clicked: what it was about comes on screen. One of a server that is gone leads nowhere.</summary>
    /// <returns>False when there was nothing to show.</returns>
    public bool Open(string key)
    {
        if (key.Split('/', 3) is not [var number, var kind, var id] || Servers.FirstOrDefault(server => server.Saved.Id.ToString("N") == number) is not { } server) return false;
        Bring(server);
        server.Open(kind, id);
        return true;
    }

    /// <summary>The list of the transfers, wherever it is shown.</summary>
    public event Action? TransfersAsked;
    internal void AskTransfers() => TransfersAsked?.Invoke();

    /// <summary>What is not read, on all the servers.</summary>
    public int Unread => Servers.Sum(server => server.Unread);
    public event Action? UnreadChanged;
    internal void TellUnread() => UnreadChanged?.Invoke();

    /// <summary>A question of a server needs an answer: the window may have to show it.</summary>
    public event Action<ServerModel>? QuestionAsked;

    /// <summary>Something to tell, about a server or about none.</summary>
    public event Action<string, ServerModel?>? Told;

    public ServerModel? Selected
    {
        get => selected;
        set
        {
            // One that has its own window is not shown here too.
            if (value is null && Servers.Count > 0 || value is { IsApart: true }) return;
            var former = selected;
            if (!Set(ref selected, value)) return;
            former?.Hidden();
            Changed(nameof(HasSelected));
            selected?.Shown();
        }
    }

    /// <summary>The network of the moment is paid for by what it carries: nothing large is fetched without being asked.</summary>
    public bool IsMetered { get; set; }

    public bool HasSelected => selected is not null;

    /// <summary>The main window is in front: what it shows is read.</summary>
    public bool IsActive { get => isActive; set { if (value) wasApart = false; if (Set(ref isActive, value) && value) selected?.Shown(); } }

    /// <summary>The server whose own window is in front.</summary>
    private ServerModel? front;
    private bool wasApart;
    private ServerModel? last;

    /// <summary>The window of a server comes in front, or leaves it. What it shows is read only then.</summary>
    public void Front(ServerModel server, bool isActive)
    {
        if (!isActive) { if (front == server) front = null; return; }
        if (!server.IsApart || front == server) return;
        (front, last, wasApart) = (server, server, true);
        server.Shown();
    }

    /// <summary>The server of the window the user was in last: an address without a server is about that one.</summary>
    public ServerModel? Current => wasApart && last is { IsApart: true } ? last : selected;

    internal bool IsShowing(ServerModel server) => server.IsApart ? front == server : isActive && selected == server;
    /// <summary>The user sees that something is not read: by the numbers beside the servers in the main window, or in the window of that server.</summary>
    internal bool IsSeen(ServerModel server) => isActive || front == server;
    internal void ShownRead(ServerModel server) { if (IsShowing(server)) server.Shown(); }
    /// <summary>What is on screen is asked for even while another window is in front; it is read only by who looks at it.</summary>
    internal void AskShown(ServerModel server) { if (IsOnScreen(server)) { if (IsShowing(server)) server.Shown(); else server.Filled(); } }
    internal void Tell(string text, ServerModel? server = null) { Note(text, server); Told?.Invoke(text, server); }
    /// <summary>Something that went well, or that someone else did: said, and not kept among the errors.</summary>
    public event Action<string, ServerModel?>? Announced;
    internal void Announce(string text, ServerModel? server = null) => Announced?.Invoke(text, server);
    /// <summary>What did not work, to be read again later.</summary>
    public ErrorLog Errors { get; }
    internal void Note(string text, ServerModel? server) => Errors.Add(server?.Name ?? "", text, isKept: server is not { IsTemporary: true });

    private void WaitForMidnight()
    {
        var now = Clock.GetLocalNow();
        Thread.PostAfter(now.Date.AddDays(1) - now.DateTime + TimeSpan.FromSeconds(1), () =>
        {
            if (isOver) return;
            foreach (var server in Servers) server.DayChanged();
            WaitForMidnight();
        });
    }

    private bool isOver;
    internal void Opened(ServerModel server) => sessions[server.Session] = server;
    internal void Closed(ServerModel server) => sessions.Remove(server.Session);
    internal void Asks(ServerModel server) => QuestionAsked?.Invoke(server);

    public void Start()
    {
        foreach (var server in Servers.Where(server => server.Saved.ConnectsAtStart).ToList()) server.Open();
    }

    /// <summary>Adds the server of a draft, or changes it. False when the address is not one.</summary>
    public bool Save(ServerDraft draft)
    {
        if (draft.Server is not { } server || !CanConnect) return false;
        // The first name one gives is the one used everywhere, until told otherwise.
        if (preferences.Nick.Length == 0 && server.Nick.Length > 0)
        {
            Preferences = preferences with { Nick = server.Nick };
            server = server with { Nick = "" };
        }
        // One is there already without being kept: it becomes the favourite, rather than standing twice in the list.
        var adopted = draft.IsNew ? Servers.FirstOrDefault(known => known.IsTemporary && known.Saved.Host == server.Host && known.Saved.Port == server.Port && known.Saved.Login == server.Login) : null;
        if (adopted is not null) server = server with { Id = adopted.Saved.Id };
        if (draft.IsPasswordTouched && Servers.FirstOrDefault(known => known.Saved.Id == server.Id) is { IsTemporary: true } passing) passing.HoldPassword(System.Text.Encoding.UTF8.GetBytes(draft.Password));
        else if (draft.IsPasswordTouched)
        {
            if (draft.Password.Length == 0) Secrets.Remove(server.SecretName);
            else if (!Secrets.Write(server.SecretName, System.Text.Encoding.UTF8.GetBytes(draft.Password))) Tell(Texts["App_PasswordNotSaved"]);
        }
        if (Servers.FirstOrDefault(known => known.Saved.Id == server.Id) is { } changed) changed.Update(server, draft.IsPasswordTouched ? draft.Password : null);
        else
        {
            Servers.Add(new(this, server));
            Changed(nameof(HasServers));
            Selected = Servers[^1];
        }
        if (adopted is not null) { Keep(adopted); Selected = adopted; } else SaveServers();
        return true;
    }

    public void Remove(ServerModel server)
    {
        server.Close();
        server.Transfers.Forget();
        Notices.RemoveAll(server);
        Secrets.Remove(server.Saved.SecretName);
        History.Forget(server.Saved.Id);
        var index = Servers.IndexOf(server);
        // Its window goes first.
        if (server.IsApart) { server.IsApart = false; if (front == server) front = null; ApartChanged?.Invoke(server); }
        Servers.Remove(server);
        if (preferences.ApartOpen.Contains(KeyOf(server)) || preferences.ApartPlaces.ContainsKey(KeyOf(server))) Preferences = preferences with { ApartOpen = [.. preferences.ApartOpen.Where(one => one != KeyOf(server))], ApartPlaces = preferences.ApartPlaces.ContainsKey(KeyOf(server)) ? preferences.ApartPlaces.Where(one => one.Key != KeyOf(server)).ToDictionary() : preferences.ApartPlaces };
        if (selected == server)
        {
            selected = null;
            Selected = Beside(index);
            Changed(nameof(Selected));
            Changed(nameof(HasSelected));
        }
        Changed(nameof(HasServers));
        SaveServers();
    }

    private void SaveServers() => store.Save([.. Servers.Where(server => !server.IsTemporary).Select(server => server.Saved)]);

    /// <summary>The computer woke up, or joined another network.</summary>
    public void NetworkChanged()
    {
        foreach (var server in sessions.Values.ToList())
        {
            if (server.State == ServerState.Online) server.Ask(new ConnectionVerifyCommand());
            else if (server.State == ServerState.Waiting) server.Ask(new ConnectionRetryCommand());
        }
    }

    private void Apply(BridgeEvent received)
    {
        // What was on its way when a session closed.
        if (!sessions.TryGetValue(received.Session, out var server)) return;
        Steps?.Invoke(received.GetType().Name);
        Guard(() => server.Apply(received), received.GetType().Name);
    }

    /// <summary>The name of what happens, for the log of the errors. Nothing of what it holds.</summary>
    public event Action<string>? Steps;
    /// <summary>An error, and in what. Without anyone to hear it, as in the tests, it goes its way.</summary>
    public event Action<Exception, string>? Faulted;
    internal void Step(string what) => Steps?.Invoke(what);

    internal void Guard(Action action, string where)
    {
        if (Faulted is not { } told) { action(); return; }
#pragma warning disable CA1031 // One thing that goes wrong must not take the program along.
        try { action(); } catch (Exception error) { told(error, where); }
#pragma warning restore CA1031
    }

    public void Dispose()
    {
        isOver = true;
        pump.Dispose();
        History.Dispose();
        Errors.Dispose();
        Attachments.Dispose();
        Bridge.Dispose();
    }
}
