using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>A directory the user keeps: a server that knows others. Its password is elsewhere, as that of a server.</summary>
public sealed record SavedTracker(Guid Id, string Name, string Host, uint Port, string Login)
{
    [JsonIgnore] public string SecretName => $"tracker:{Id:N}";
    [JsonIgnore] public string Address => Port == ServerDraft.DefaultPort ? Host : $"{Host}:{Port}";
    /// <summary>As the versions before kept them: an address alone. Null for what is none.</summary>
    internal static SavedTracker? From(string address) => ServerDraft.Parse(address) is { } place ? new(Guid.NewGuid(), place.Host, place.Host, place.Port, "guest") : null;
}

/// <summary>A server found through a tracker.</summary>
public sealed class FoundServer(ITexts texts, TrackedServer told)
{
    public string Name => told.Name.Length > 0 ? told.Name : told.Url;
    public string Category => told.Category;
    public string Description => told.Description;
    public bool HasDescription => told.Description.Length > 0;
    public string Url => told.Url;
    /// <summary>Another tracker: one can look into it too.</summary>
    public bool IsTracker => told.Tracker;
    public string Detail => texts.Format("Tracker_Detail", told.Users, told.FilesCount, ServerModel.SizeText(told.FilesSize));
    public override string ToString() => $"{Name}, {Detail}, {Description}";
    /// <summary>Null when it does not say where it is. An account in its address is not used.</summary>
    public (string Host, uint Port)? Address => Uri.TryCreate(told.Url, UriKind.Absolute, out var url) ? url.Scheme == "wired" && WiredLink.Parse(told.Url) is { Host.Length: > 0 } link ? (link.Host, link.Port) : null : ServerDraft.Parse(told.Url);
    public string Place => Address is not { } place ? "" : place.Port == ServerDraft.DefaultPort ? place.Host : $"{place.Host}:{place.Port}";

    /// <summary>All that the tracker says of it, line by line.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Lines => [.. new KeyValuePair<string, string>[]
    {
        new(texts["Tracked_Description"], told.Description), new(texts["Tracked_Address"], Place.Length > 0 ? Place : told.Url), new(texts["Tracked_Category"], told.Category),
        new(texts["Tracked_People"], $"{told.Users:N0}"), new(texts["Tracked_Files"], $"{told.FilesCount:N0}"), new(texts["Tracked_Size"], ServerModel.SizeText(told.FilesSize)),
        new(texts["Tracked_Kind"], told.Tracker ? texts["Tracked_IsTracker"] : ""),
    }.Where(line => line.Value.Length > 0)];
}

public enum FoundKind { Tracker, Category, Server, Note }

/// <summary>A line of the tree: a tracker, one of its categories, a server, or a word on what did not come.</summary>
public sealed class FoundRow : Observable
{
    private readonly ITexts texts;
    private bool isUnfolded;
    private string detail = "";

    internal FoundRow(ITexts texts, FoundKind kind, int level, TrackedList from, string title, FoundServer? server = null) =>
        (this.texts, Kind, Level, From, Title, Server, isUnfolded) = (texts, kind, level, from, title, server, kind == FoundKind.Tracker);

    public FoundKind Kind { get; }
    public int Level { get; }
    internal TrackedList From { get; }
    public string Title { get; internal set { if (Set(ref field, value)) Changed(nameof(AccessibleName)); } }
    public FoundServer? Server { get; }
    internal List<FoundRow> Inside { get; } = [];
    public bool IsServer => Kind == FoundKind.Server;
    public bool IsTracker => Kind == FoundKind.Tracker;
    public bool CanUnfold => Kind is FoundKind.Tracker or FoundKind.Category;
    public bool IsUnfolded { get => isUnfolded; internal set { if (Set(ref isUnfolded, value)) Changed(nameof(AccessibleName)); } }
    public bool IsLoading { get; internal set => Set(ref field, value); }
    public string Glyph => Kind switch { FoundKind.Tracker => "", FoundKind.Category => "", FoundKind.Server => Server!.IsTracker ? "" : "", _ => "" };
    public string Detail { get => Server?.Detail ?? detail; internal set { if (Set(ref detail, value)) { Changed(nameof(HasDetail)); Changed(nameof(AccessibleName)); } } }
    public bool HasDetail => Detail.Length > 0;
    public string Description => Server?.Description ?? "";
    /// <summary>Where a double click would lead: it is seen before.</summary>
    public string Place => Server?.Place ?? "";
    public string AccessibleName => $"{Title}{(HasDetail ? $", {Detail}" : "")}{(Place.Length > 0 ? $", {Place}" : "")}{(Description.Length > 0 ? $", {Description}" : "")}{(CanUnfold ? $", {texts[isUnfolded ? "Tree_Open" : "Tree_Closed"]}" : "")}";
    public override string ToString() => AccessibleName;

    internal bool Fits(string wanted) => $"{Title}\n{Server?.Category}\n{Description}\n{Place}".Contains(wanted, StringComparison.CurrentCultureIgnoreCase);
}

/// <summary>One tracker of the window, and what it answered.</summary>
internal sealed class TrackedList(SavedTracker saved, ITexts texts)
{
    private const int Deepest = 6;
    public SavedTracker Saved { get; set; } = saved;
    public FoundRow Row { get; private set; } = null!;
    /// <summary>While it is being asked.</summary>
    public ServerModel? Session { get; set; }
    public bool IsLoaded { get; set; }
    public int Count { get; private set; }

    public void Begin() => Row = new(texts, FoundKind.Tracker, 0, this, Saved.Name) { Detail = Saved.Address };

    public void Say(string text)
    {
        (Count, Row.Detail) = (0, Saved.Address);
        Row.Inside.Clear();
        Row.Inside.Add(new(texts, FoundKind.Note, 1, this, text));
    }

    public void Fill(TrackerServersEvent told)
    {
        // What was folded stays so.
        var open = new HashSet<string>();
        void Note(FoundRow row, string path) { foreach (var one in row.Inside.Where(one => one.Kind == FoundKind.Category)) { if (one.IsUnfolded) open.Add($"{path}/{one.Title}"); Note(one, $"{path}/{one.Title}"); } }
        Note(Row, "");
        Row.Inside.Clear();
        FoundRow Place(string category)
        {
            var (at, path) = (Row, "");
            foreach (var name in category.Split('/', Deepest, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                path += "/" + name;
                var next = at.Inside.FirstOrDefault(row => row.Kind == FoundKind.Category && row.Title == name);
                if (next is null) at.Inside.Add(next = new(texts, FoundKind.Category, at.Level + 1, this, name) { IsUnfolded = !hasFolded || open.Contains(path) });
                at = next;
            }
            return at;
        }
        foreach (var category in told.Categories) Place(category);
        var known = told.Categories.Select(Plain).ToHashSet();
        foreach (var server in told.Servers.Select(server => new FoundServer(texts, server)))
        {
            // One of a category that the tracker does not have stands beside them, as on the Mac.
            var place = known.Contains(Plain(server.Category)) ? Place(server.Category) : Row;
            place.Inside.Add(new(texts, FoundKind.Server, place.Level + 1, this, server.Name, server));
        }
        (Count, IsLoaded, hasFolded) = (told.Servers.Count, true, true);
        Sort(Row);
        Row.Detail = $"{Saved.Address} — {texts.Format("Tracker_Servers", Count)}";
        if (Count == 0) Row.Inside.Add(new(texts, FoundKind.Note, 1, this, texts["Tracker_Empty"]));
    }

    private bool hasFolded;
    private static string Plain(string category) => string.Join('/', category.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    private void Sort(FoundRow row)
    {
        row.Inside.Sort((one, other) => one.Kind != other.Kind ? one.Kind.CompareTo(other.Kind) : StringComparer.CurrentCultureIgnoreCase.Compare(one.Title, other.Title));
        foreach (var category in row.Inside.Where(one => one.Kind == FoundKind.Category)) { category.Detail = texts.Format("Tracker_Servers", CountIn(category)); Sort(category); }
    }

    private static int CountIn(FoundRow row) => row.Inside.Sum(one => one.Kind == FoundKind.Server ? 1 : CountIn(one));
}

/// <summary>
/// The trackers of the user, together, with what they know. One connects to each for the time of the question, as a visitor or
/// with the account given for it. Its identity is recorded and checked as that of any server.
/// </summary>
public sealed class TrackerBrowser : Observable, IDisposable
{
    /// <summary>At the same time: twenty handshakes at once would be felt on a small computer.</summary>
    private const int Together = 3;
    private readonly AppModel app;
    private readonly List<TrackedList> lists = [];
    private readonly Queue<(TrackedList List, bool Forgets)> waiting = [];
    private string search = "";

    public TrackerBrowser(AppModel app)
    {
        this.app = app;
        foreach (var saved in app.Preferences.Directories) lists.Add(Made(saved));
        Show();
    }

    private TrackedList Made(SavedTracker saved) { var list = new TrackedList(saved, app.Texts); list.Begin(); return list; }

    /// <summary>What is unfolded, line after line. Changed in place: neither the choice nor the place moves.</summary>
    public LongList<FoundRow> Rows { get; } = [];
    public bool IsEmpty => lists.Count == 0;
    /// <summary>What stands in the place of the tree.</summary>
    public string? Text => IsEmpty ? app.Texts["Tracker_NoneKept"] : Rows.Count == 0 ? app.Texts.Format("Tracker_NothingFits", search.Trim(), lists.Sum(list => list.Count)) : null;
    public string Search { get => search; set { if (Set(ref search, value)) Show(); } }

    /// <summary>Asks those that did not answer yet.</summary>
    public void Look() { foreach (var list in lists.Where(list => !list.IsLoaded).ToList()) Ask(list); }
    public void LookAgain() { foreach (var list in lists.ToList()) Ask(list); }
    public void LookAgain(FoundRow row) => Ask(row.From);
    /// <summary>After the owner of the tracker said that it changed.</summary>
    public void ForgetIdentity(FoundRow row) => Ask(row.From, forgets: true);

    private void Ask(TrackedList list, bool forgets = false)
    {
        if (list.Session is not null || waiting.Any(one => one.List == list)) return;
        list.Row.IsLoading = true;
        waiting.Enqueue((list, forgets));
        Next();
    }

    private void Next()
    {
        while (lists.Count(list => list.Session is not null) < Together && waiting.TryDequeue(out var next)) Open(next.List, next.Forgets);
    }

    private void Open(TrackedList list, bool forgets)
    {
        // Not one of the servers of the user: nothing of it is written, nor shown elsewhere.
        var id = Guid.NewGuid();
        app.History.PassBy(id);
        var saved = list.Saved;
        var asked = list.Session = new(app, new(id, saved.Name, saved.Host, saved.Port, saved.Login, "", "", ConnectsAtStart: false, Reconnects: false), isTemporary: true);
        if (saved.Login != "guest" && app.Secrets.Read(saved.SecretName) is { } password) asked.HoldPassword(password);
        var isAsked = false;
        void Over(string? problem)
        {
            if (list.Session != asked) return;
            if (problem is null && asked.Tracked is { } told) list.Fill(told); else { list.Say(problem ?? app.Texts["Tracker_Empty"]); list.IsLoaded = false; }
            Leave(list);
            Show();
            Next();
        }
        asked.TrackedTold += Over;
        asked.StateTold += () =>
        {
            if (list.Session != asked) return;
            if (asked.IsOnline && !isAsked) { isAsked = true; asked.AskTracked(); }
            // Who a tracker is matters as much as for a server.
            else if (asked.State == ServerState.Asking) Over(app.Texts["Tracker_Identity"]);
            else if (asked.State == ServerState.Problem) Over(asked.StateText);
        };
        asked.Open(forgets);
    }

    private void Leave(TrackedList list)
    {
        var former = list.Session;
        (list.Session, list.Row.IsLoading) = (null, false);
        former?.Close();
        if (former is not null) app.History.Keep(former.Saved.Id);
    }

    // The tree

    public void Fold(FoundRow row, bool isUnfolded)
    {
        if (!row.CanUnfold || row.IsUnfolded == isUnfolded) return;
        row.IsUnfolded = isUnfolded;
        Show();
    }

    private void Show()
    {
        var (shown, wanted) = (new List<FoundRow>(), search.Trim());
        // While one looks for something, what holds it is open whatever was folded.
        bool Add(FoundRow row, bool isWithin)
        {
            var isFound = isWithin || wanted.Length == 0 || row.Kind is FoundKind.Server or FoundKind.Category && row.Fits(wanted);
            var at = shown.Count;
            shown.Add(row);
            var isInside = false;
            if (wanted.Length > 0 || row.IsUnfolded) foreach (var one in row.Inside) isInside |= Add(one, isWithin || wanted.Length > 0 && row.Kind == FoundKind.Category && isFound);
            if (isFound && row.Kind != FoundKind.Note || isInside || wanted.Length == 0) return true;
            shown.RemoveRange(at, shown.Count - at);
            return false;
        }
        foreach (var list in lists) Add(list.Row, false);
        Rows.Become(shown);
        Changed(nameof(IsEmpty));
        Changed(nameof(Text));
    }

    // Those of the user

    private void Save() => app.Preferences = app.Preferences with { Directories = [.. lists.Select(list => list.Saved)] };

    /// <summary>The one offered at first, as on the Mac.</summary>
    public const string OfferedHost = "wired.read-write.fr";

    /// <summary>Once in the life of the settings, to who has none. Taken away, it does not come back.</summary>
    public static void Offer(AppModel app)
    {
        var now = app.Preferences;
        if (now.WasDirectoryOffered) return;
        app.Preferences = now with { WasDirectoryOffered = true, Directories = now.Directories.Count > 0 ? now.Directories : [new(Guid.NewGuid(), "Wired Tracker", OfferedHost, ServerDraft.DefaultPort, "guest")] };
    }

    public static ServerDraft NewTracker() => new();
    public static ServerDraft DraftOf(FoundRow row) => new(new(row.From.Saved.Id, row.From.Saved.Name, row.From.Saved.Host, row.From.Saved.Port, row.From.Saved.Login, "", "", false, false));

    /// <summary>A new one, or one that was changed. False when its address is none.</summary>
    public bool Keep(ServerDraft draft)
    {
        if (draft.Server is not { } server) return false;
        var saved = new SavedTracker(server.Id, server.Name, server.Host, server.Port, server.Login);
        if (draft.IsPasswordTouched)
        {
            if (draft.Password.Length == 0) app.Secrets.Remove(saved.SecretName);
            else if (!app.Secrets.Write(saved.SecretName, System.Text.Encoding.UTF8.GetBytes(draft.Password))) app.Tell(app.Texts["App_PasswordNotSaved"]);
        }
        var known = lists.Find(list => list.Saved.Id == saved.Id) ?? lists.Find(list => list.Saved.Host == saved.Host && list.Saved.Port == saved.Port && draft.IsNew);
        if (known is null) lists.Add(known = Made(saved));
        else
        {
            Leave(known);
            (known.Saved, known.Row.Title, known.Row.Detail) = (saved with { Id = known.Saved.Id }, saved.Name, saved.Address);
        }
        Save();
        Show();
        Ask(known);
        return true;
    }

    /// <summary>One that another tracker knows, among those of the user.</summary>
    public void KeepTracker(FoundServer server)
    {
        if (server.Address is not { } place) return;
        Keep(new ServerDraft { Address = place.Port == ServerDraft.DefaultPort ? place.Host : $"{place.Host}:{place.Port}", Name = server.Name });
    }

    public void Remove(FoundRow row)
    {
        var list = row.From;
        Leave(list);
        lists.Remove(list);
        app.Secrets.Remove(list.Saved.SecretName);
        Save();
        Show();
        Next();
    }

    // What is found

    /// <summary>At once, as a visitor and without adding it. One of the favourites is used as it is.</summary>
    public bool Connect(FoundServer server)
    {
        if (server.Address is not { } place) return false;
        if (app.Find(place.Host, place.Port) is { } known)
        {
            app.Bring(known);
            if (!known.IsOnline && known.Connect.CanExecute(null)) known.Connect.Execute(null);
            return true;
        }
        return app.ConnectOnce(AppModel.Visitor(place.Host, place.Port, server.Name), null) is not null;
    }

    /// <summary>What to fill in to add it. Its name is a proposal: anyone can call their server as they like.</summary>
    public ServerDraft? DraftOf(FoundServer server)
    {
        if (server.Address is null) return null;
        var draft = app.NewDraft();
        (draft.Address, draft.Name) = (server.Place, server.Name);
        return draft;
    }

    public void Dispose()
    {
        waiting.Clear();
        foreach (var list in lists) Leave(list);
    }
}
