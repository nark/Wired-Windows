using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Wired.ViewModels;

/// <summary>What can be told of, with the numbers of the Mac: the settings keep them.</summary>
public enum Happening
{
    ServerOnline = 1, ServerLost = 2, Fault = 3, Arrived = 4, Renamed = 5, Left = 6, ChatSaid = 7, Private = 8, Posted = 9, Announced = 10,
    TransferStarted = 11, TransferDone = 12, StatusChanged = 13, Watched = 14, Invited = 15, PostReacted = 17, ChatReacted = 18, Mentioned = 19, MentionedOnBoard = 20,
}

/// <summary>How each thing is told: by a notification, by the button of the taskbar, by a line in the chat, and whether the notification is heard.</summary>
/// <param name="Sounding">Null in what the versions before beta 29 wrote: they had one choice for all.</param>
public sealed record Tidings(IReadOnlyList<Happening> Notified, IReadOnlyList<Happening> Flashing, IReadOnlyList<Happening> InChat, IReadOnlyList<Happening>? Sounding = null)
{
    /// <summary>Until beta 28, one choice was for a message that names the user as for one that holds a word they watch. It goes on for each.</summary>
    internal Tidings WithMentions()
    {
        static IReadOnlyList<Happening> Carried(IReadOnlyList<Happening> all) => all.Contains(Happening.Watched) ? [.. all.Union([Happening.Mentioned, Happening.MentionedOnBoard])] : all;
        return this with { Notified = Carried(Notified), Flashing = Carried(Flashing) };
    }

    /// <summary>In the order they are shown to be chosen.</summary>
    public static IReadOnlyList<Happening> All { get; } =
    [
        Happening.Private, Happening.Mentioned, Happening.MentionedOnBoard, Happening.Watched, Happening.Invited, Happening.Announced, Happening.ChatSaid, Happening.ChatReacted, Happening.Posted, Happening.PostReacted,
        Happening.TransferDone, Happening.TransferStarted, Happening.ServerLost, Happening.ServerOnline, Happening.Fault, Happening.Arrived, Happening.Left, Happening.Renamed, Happening.StatusChanged,
    ];

    /// <summary>A message is already a line of its chat.</summary>
    public static bool HasLine(Happening what) => what is not (Happening.Private or Happening.Watched or Happening.ChatSaid or Happening.Announced);
}

/// <summary>What the user chose for the whole application.</summary>
public sealed record Preferences
{
    public bool Notifies { get; init; } = true;
    /// <summary>Without it a notification says who and where, not what.</summary>
    public bool ShowsText { get; init; } = true;
    /// <summary>For all of them at once: what the versions before beta 29 asked.</summary>
    public bool HasSound { get; init; }
    public bool NotifiesPrivate { get; init; } = true;
    public bool NotifiesMentions { get; init; } = true;
    public bool NotifiesBoards { get; init; }

    /// <summary>Null as long as nothing was chosen: what the former versions asked, and what is lost without being told.</summary>
    public Tidings? Tidings { get; init; }
    /// <summary>What is above was written by a version that tells of mentions apart.</summary>
    public bool KnowsMentions { get; init; } = true;
    /// <summary>Someone who names the user is heard from the start, with the sound of Windows, which is silent when it is asked for silence.</summary>
    [JsonIgnore] public Tidings Told => (Tidings ?? Usual) is var told && told.Sounding is not null ? told : told with { Sounding = HasSound ? Tidings.All : [Happening.Mentioned, Happening.MentionedOnBoard] };
    private Tidings Usual => new([.. new (Happening What, bool Is)[]
        {
            (Happening.Private, NotifiesPrivate), (Happening.Mentioned, NotifiesMentions), (Happening.MentionedOnBoard, NotifiesMentions), (Happening.Watched, NotifiesMentions), (Happening.Posted, NotifiesBoards), (Happening.Invited, true), (Happening.Announced, true), (Happening.TransferDone, true), (Happening.ServerLost, true),
        }.Where(one => one.Is).Select(one => one.What)], [], [Happening.Arrived, Happening.Left, Happening.Renamed]);

    // Who one is, on the servers that do not say otherwise.
    public string Nick { get; init; } = "";
    public string Status { get; init; } = "";
    /// <summary>A small PNG picture.</summary>
    public byte[]? Picture { get; init => field = value is { Length: > 0 } ? value : null; }

    /// <summary>Null: the downloads folder of Windows.</summary>
    public string? DownloadFolder { get; init; }

    // The chats
    /// <summary>Without being asked, for each: its site then learns who looks, and from where.</summary>
    public bool ShowsWebPictures { get; init; }
    public bool ReplacesSmileys { get; init; } = true;
    /// <summary>Those of the versions before the colours, separated by commas: read once, and put in WatchedWords.</summary>
    public string Highlights { get; init; } = "";
    /// <summary>Words to be told of as of one's own name.</summary>
    public IReadOnlyList<WatchedWord> WatchedWords { get; init; } = [];
    /// <summary>The signs that become emojis. Null: the usual ones.</summary>
    public IReadOnlyList<Smiley>? Smileys { get; init; }
    /// <summary>Not unless it is asked for: those who speak there did not choose it.</summary>
    public bool KeepsChats { get; init; }
    /// <summary>The public chats joined with each connection: the number of the server, then that of the chat.</summary>
    public IReadOnlyList<string> JoinedAtStart { get; init; } = [];
    /// <summary>What was seen of the public chats that are kept: the server, the chat and its name. Their files say nothing of it.</summary>
    public IReadOnlyList<string> KnownChats { get; init; } = [];
    /// <summary>Those the user does not want to see, by the address of their server. Nobody else knows of it.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<HiddenPerson>> HiddenPeople { get; init; } = NobodyHidden;
    private static readonly Dictionary<string, IReadOnlyList<HiddenPerson>> NobodyHidden = [];
    /// <summary>Of the lists, as the user pulled them.</summary>
    public IReadOnlyDictionary<string, double> Widths { get; init; } = AsMade;
    /// <summary>The same one for all: two sets of choices are the same when nothing was pulled.</summary>
    private static readonly Dictionary<string, double> AsMade = [];
    public ThreadOrder ThreadOrder { get; init; }
    public bool IsThreadOrderReversed { get; init; }
    /// <summary>The boards whose inside is not shown, each after the number of its server.</summary>
    public IReadOnlyList<string> FoldedBoards { get; init; } = [];
    /// <summary>The boards of linked servers where the user said once that they publish.</summary>
    public IReadOnlyList<string> PublishedBoards { get; init; } = [];

    // The files
    public FilesLayout FilesLayout { get; init; }
    public FileOrder FileOrder { get; init; }
    public bool IsFileOrderReversed { get; init; }

    /// <summary>The shortcuts the user chose, by the number of the action in the catalogue: "" for none. The others are those of the catalogue.</summary>
    public IReadOnlyDictionary<string, string> Shortcuts { get; init; } = NoShortcuts;
    private static readonly Dictionary<string, string> NoShortcuts = [];

    // Search Everywhere
    /// <summary>Its shortcut opens it even when another program is in front. Not unless it is asked for: Windows gives that key to Wired alone.</summary>
    public bool SearchesFromAnywhere { get; init; }
    /// <summary>The last searches that led somewhere, the last first.</summary>
    public IReadOnlyList<string> RecentSearches { get; init; } = [];
    /// <summary>Where its window was, as the user moved and pulled it.</summary>
    public WindowPlace? SearchPlace { get; init; }

    // The updates
    public bool ChecksUpdates { get; init; } = true;
    /// <summary>Null: as the version that runs.</summary>
    public bool? WantsBetas { get; init; }
    public DateTimeOffset? LastUpdateCheck { get; init; }

    /// <summary>What opened the wired:// addresses before Wired did, to be given back.</summary>
    public string FormerLinkProgram { get; init; } = "";

    public IReadOnlyList<SmartBoard> SmartBoards { get; init; } = [];
    /// <summary>Those of the versions before the accounts and the names: read once, and put in Directories.</summary>
    public IReadOnlyList<string> Trackers { get; init; } = [];
    public IReadOnlyList<SavedTracker> Directories { get; init; } = [];
    /// <summary>The first directory was put there once, or was not needed.</summary>
    public bool WasDirectoryOffered { get; init; }
    /// <summary>The user said whether Wired opens the wired:// addresses. Not asked again.</summary>
    public bool WereLinksAnswered { get; init; }

    /// <summary>With what an earlier version wrote in its own way.</summary>
    internal Preferences Brought()
    {
        var words = Highlights.Split([',', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(word => new WatchedWord(word));
        return this with
        {
            Trackers = [], Directories = [.. Directories.Where(tracker => tracker is { Name: not null, Host.Length: > 0, Login: not null }).Concat(Trackers.Where(address => address is not null).Select(SavedTracker.From).OfType<SavedTracker>())],
            HiddenPeople = HiddenPeople.Any(one => one.Value is null || one.Value.Any(person => person is not { Nick: not null })) ? HiddenPeople.Where(one => one.Value is not null).ToDictionary(one => one.Key, one => (IReadOnlyList<HiddenPerson>)[.. one.Value.Where(person => person is { Nick: not null })]) : HiddenPeople,
            Highlights = "", WatchedWords = [.. WatchedWords.Where(word => word is { Word.Length: > 0 } && Enum.IsDefined(word.Color)).Concat(words)],
            Smileys = Smileys is null ? null : [.. Smileys.Where(smiley => smiley is { Sign.Length: > 0, Emoji.Length: > 0 })],
        };
    }

    // How the application was left.
    public Guid? LastServer { get; init; }
    public WindowPlace? Window { get; init; }
    /// <summary>The servers that had a window of their own, and where each one was, by the number of the server.</summary>
    public IReadOnlyList<string> ApartOpen { get; init; } = [];
    public IReadOnlyDictionary<string, WindowPlace> ApartPlaces { get; init; } = Nowhere;
    private static readonly Dictionary<string, WindowPlace> Nowhere = [];

    public bool IsAllowed(Happening what) => Notifies && Told.Notified.Contains(what);
}

public sealed record WindowPlace(int X, int Y, int Width, int Height, bool IsMaximized);

public interface IPreferenceStore
{
    Preferences LoadPreferences();
    /// <summary>False when it could not be written.</summary>
    bool SavePreferences(Preferences preferences);
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(Preferences))]
internal sealed partial class PreferencesJson : JsonSerializerContext;

public sealed class PreferenceFile(string path) : IPreferenceStore
{
    public Preferences LoadPreferences()
    {
        try { return File.Exists(path) ? Read(File.ReadAllBytes(path)) : new(); }
        // Choices easily made again. When in doubt, the text stays hidden.
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException) { return new() { ShowsText = false }; }
    }

    /// <summary>
    /// What the file does not say, because an earlier version wrote it, is as at first. Read directly, it would be null, or
    /// false: the reader made in advance does not know what a property is worth when nothing is given.
    /// </summary>
    private static Preferences Read(byte[] content)
    {
        if (JsonNode.Parse(content) is not JsonObject written) return new() { ShowsText = false };
        var whole = JsonSerializer.SerializeToNode(new Preferences(), PreferencesJson.Default.Preferences)!.AsObject();
        foreach (var (name, value) in written) if (value is not null) whole[name] = value.DeepClone();
        var read = whole.Deserialize(PreferencesJson.Default.Preferences) ?? new();
        if (read.Tidings is { } told && (told.Notified is null || told.Flashing is null || told.InChat is null)) read = read with { Tidings = null };
        if (!written.ContainsKey(nameof(Preferences.KnowsMentions))) read = read with { Tidings = read.Tidings?.WithMentions() };
        read = read with { KnowsMentions = true };
        return read.Brought() with { SmartBoards = [.. read.SmartBoards.Where(board => board is { Id: not null, Name: not null, Board: not null, Subject: not null, Words: not null, Nick: not null })], FoldedBoards = [.. read.FoldedBoards.Where(path => path is not null)], JoinedAtStart = [.. read.JoinedAtStart.Where(chat => chat is not null)], KnownChats = [.. read.KnownChats.Where(chat => chat is not null)], ApartOpen = [.. read.ApartOpen.Where(server => server is not null)], ApartPlaces = read.ApartPlaces.Any(one => one.Value is null) ? read.ApartPlaces.Where(one => one.Value is not null).ToDictionary() : read.ApartPlaces };
    }

    public bool SavePreferences(Preferences preferences)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path + ".new", JsonSerializer.SerializeToUtf8Bytes(preferences, PreferencesJson.Default.Preferences));
            File.Move(path + ".new", path, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }
}

/// <summary>One notification. A later one with the same key takes its place.</summary>
/// <param name="IsQuiet">Goes to the notification centre without coming up again.</param>
/// <param name="Target">What a click opens: more exact than the key, which is the same for all that take the place of one another.</param>
/// <param name="Place">Where, on a line of its own. Empty: the title says it.</param>
public sealed record Notice(string Key, string Title, string Text, bool IsQuiet, bool HasSound, string Target, string Place = "");

/// <summary>
/// Little, and about what is for the user: private messages, a message that names them, an announcement, an invitation.
/// One notification for each conversation, which counts; it comes up once a minute at most, and goes
/// away when the conversation is read.
/// </summary>
public sealed class Notices
{
    private static readonly TimeSpan Together = TimeSpan.FromSeconds(1), Rest = TimeSpan.FromMinutes(1), RestOfMentions = TimeSpan.FromSeconds(10);

    private sealed class Waiting
    {
        public string Title = "", Text = "", Target = "", Place = "";
        public int Count;
        public bool IsComing, IsShown, HasSound;
        public DateTimeOffset? CameUp;
    }

    private readonly AppModel app;
    private readonly Dictionary<string, Waiting> all = [];

    internal Notices(AppModel app) => this.app = app;

    public event Action<Notice>? Raised;
    public event Action<string>? Withdrawn;
    /// <summary>The button of the taskbar calls, until one comes.</summary>
    public event Action<ServerModel?>? Called;

    /// <summary>The key says where a click leads: a server, then a conversation, a chat, or nothing.</summary>
    internal static string KeyOf(ServerModel server, string kind = "", string id = "") => $"{server.Saved.Id:N}/{kind}/{id}";

    internal void Add(Happening what, string key, string title, string text) => Add([what], key, title, text);

    /// <param name="whats">The same thing may be several: a message that names the user is a message. It is told once, if one of them is to be.</param>
    /// <param name="showsInFront">Even over the window that is used: what it tells of is not on screen, which who calls has seen to.</param>
    internal void Add(IReadOnlyList<Happening> whats, string key, string title, string text, string? target = null, string place = "", bool showsInFront = false)
    {
        var server = app.Servers.FirstOrDefault(known => key.StartsWith(KeyOf(known)[..33], StringComparison.Ordinal));
        bool IsInFront() => server is null ? app.IsActive : app.IsSeen(server);
        bool IsSeen() => !showsInFront && IsInFront();
        var told = app.Preferences.Told;
        if (!IsInFront() && whats.Any(told.Flashing.Contains)) Called?.Invoke(server);
        // In front, the numbers beside the servers and the sections are enough.
        if (!whats.Any(app.Preferences.IsAllowed) || IsSeen()) return;
        if (!all.TryGetValue(key, out var waiting)) all[key] = waiting = new();
        (waiting.Title, waiting.Text, waiting.Target, waiting.Place) = (title, text, target ?? key, place);
        waiting.HasSound = whats.Any(told.Sounding!.Contains);
        waiting.Count++;
        if (waiting.IsComing) return;
        waiting.IsComing = true;
        // Ten messages in a second are one notification.
        app.Thread.PostAfter(Together, () =>
        {
            waiting.IsComing = false;
            // Read, or turned off, meanwhile.
            if (!all.TryGetValue(key, out var now) || now != waiting || !app.Preferences.Notifies || IsSeen()) return;
            var time = app.Clock.GetUtcNow();
            var isQuiet = waiting.CameUp is { } last && time - last < (showsInFront ? RestOfMentions : Rest);
            if (!isQuiet) waiting.CameUp = time;
            waiting.IsShown = true;
            var body = !app.Preferences.ShowsText ? waiting.Count == 1 ? app.Texts["Notice_One"] : app.Texts.Format("Notice_Many", waiting.Count)
                : waiting.Count == 1 ? Short(waiting.Text) : $"{Short(waiting.Text)}\n{app.Texts.Format("Notice_Many", waiting.Count)}";
            Raised?.Invoke(new(key, waiting.Title, body, isQuiet, waiting.HasSound && !isQuiet, waiting.Target, waiting.Place));
        });
    }

    private static string Short(string text)
    {
        var line = MessageText.WithoutPlaces(text).ReplaceLineEndings(" ").Trim();
        if (line.Length <= 160) return line;
        // Never in the middle of a letter made of two.
        var end = char.IsHighSurrogate(line[158]) ? 158 : 159;
        return line[..end] + "…";
    }

    internal void Remove(string key)
    {
        if (all.Remove(key, out var gone) && gone.IsShown) Withdrawn?.Invoke(key);
    }

    internal void RemoveAll(ServerModel? server = null)
    {
        foreach (var key in all.Keys.Where(key => server is null || key.StartsWith(KeyOf(server)[..33], StringComparison.Ordinal)).ToList()) Remove(key);
    }
}
