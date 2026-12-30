using System.Globalization;

namespace Wired.ViewModels;

/// <summary>A public chat of which something was kept.</summary>
public sealed record ArchiveRoom(ServerModel Server, uint Chat, string Name)
{
    internal string Key => $"chat-{Chat}";
    public override string ToString() => Name == Server.Name ? Name : $"{Name} — {Server.Name}";
}

public sealed record ArchiveDay(DateOnly Day, int Found)
{
    public string Text => Day.ToString("D", CultureInfo.CurrentCulture);
    public string FoundText => Found > 0 ? $"{Found}" : "";
    public override string ToString() => Found > 0 ? $"{Text}, {Found}" : Text;
}

public sealed record ArchiveLine(string TimeText, string Nick, IReadOnlyList<TextPiece> Pieces, bool IsFound, string Spoken)
{
    public override string ToString() => Spoken;
}

/// <summary>What was kept of the public chats, day by day. It is read from the disk away from the window, connected or not.</summary>
public sealed class ArchiveModel : Observable
{
    private readonly AppModel app;
    private int askedDays, askedLines;

    public AppModel App => app;

    public ArchiveModel(AppModel app, ServerModel? server = null, uint chat = 1)
    {
        this.app = app;
        Rooms = [.. app.Servers.SelectMany(RoomsOf)];
        Room = Rooms.FirstOrDefault(room => room.Server == server && room.Chat == chat) ?? Rooms.FirstOrDefault(room => room.Server == server) ?? (Rooms.Count > 0 ? Rooms[0] : null);
    }

    /// <summary>Those that were seen, and the main one, which every server has.</summary>
    internal static IEnumerable<ArchiveRoom> RoomsOf(ServerModel server)
    {
        var start = $"{server.Saved.Id:N}/";
        var known = server.App.Preferences.KnownChats.Where(line => line.StartsWith(start, StringComparison.Ordinal)).Select(line => line[start.Length..].Split('/', 2))
            .Where(parts => parts.Length == 2 && uint.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out _)).ToDictionary(parts => uint.Parse(parts[0], CultureInfo.InvariantCulture), parts => parts[1]);
        known.TryAdd(1, server.Name);
        return known.OrderBy(chat => chat.Key).Select(chat => new ArchiveRoom(server, chat.Key, chat.Value));
    }

    public IReadOnlyList<ArchiveRoom> Rooms { get; }
    public ArchiveRoom? Room { get; set { if (Set(ref field, value)) ReadDays(); } }
    public string Words { get; private set; } = "";
    public IReadOnlyList<ArchiveDay> Days { get; private set; } = [];
    public ArchiveDay? Day { get; set { if (Set(ref field, value)) ReadLines(); } }
    public IReadOnlyList<ArchiveLine> Lines { get; private set; } = [];
    public bool IsLooking { get; private set; }
    /// <summary>What stands in the place of the days.</summary>
    public string? Text => IsLooking ? app.Texts["Archive_Looking"] : Days.Count > 0 ? null : Words.Length > 0 ? app.Texts.Format("Archive_NotFound", Words) : app.Texts[app.Preferences.KeepsChats ? "Archive_None" : "Archive_NotKept"];

    public void Find(string text)
    {
        if (text.Trim() == Words) return;
        Words = text.Trim();
        Changed(nameof(Words));
        ReadDays();
    }

    private static bool Fits(KeptLine line, string[] wanted) => wanted.Length > 0 && wanted.All(word => line.Text.Contains(word, StringComparison.CurrentCultureIgnoreCase) || line.Name.Contains(word, StringComparison.CurrentCultureIgnoreCase));
    private string[] Wanted => Words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The day to show once they are read, rather than the one shown now.</summary>
    private DateOnly? wantedDay;

    /// <summary>From Search Everywhere: a chat, a day, and the words found that day.</summary>
    public void GoTo(ServerModel server, uint chat, DateOnly day, string words)
    {
        if (Rooms.FirstOrDefault(room => room.Server == server && room.Chat == chat) is not { } place) return;
        wantedDay = day;
        if (Words != words.Trim()) { Words = words.Trim(); Changed(nameof(Words)); }
        if (Room == place) ReadDays(); else Room = place;
    }

    private void ReadDays()
    {
        var (turn, former) = (++askedDays, wantedDay ?? Day?.Day);
        wantedDay = null;
        if (Room is not { } room) { Show([]); return; }
        var (wanted, days) = (Wanted, new List<ArchiveDay>());
        (IsLooking, Days, Day) = (true, [], null);
        var isHidden = room.Server.HiddenPeople.Now();
        Tell();
        app.Thread.Aside(() =>
        {
            foreach (var day in app.History.ChatDays(room.Server.Saved.Id, room.Key).OrderDescending())
            {
                if (turn != Volatile.Read(ref askedDays)) return;
                var found = wanted.Length == 0 ? 0 : app.History.ChatDay(room.Server.Saved.Id, room.Key, day).Count(line => (line.Own || !isHidden(line.Nick, line.Author)) && Fits(line, wanted));
                if (wanted.Length == 0 || found > 0) days.Add(new(day, found));
            }
        }, () => { if (turn == askedDays) Show(days); });

        void Show(List<ArchiveDay> found)
        {
            (IsLooking, Days) = (false, found);
            Tell();
            // The same day, in what is found now; or the last one.
            Day = Days.FirstOrDefault(day => day.Day == former) ?? (Days.Count > 0 ? Days[0] : null);
            if (Day is null) { Lines = []; Changed(nameof(Lines)); }
        }
    }

    private void ReadLines()
    {
        var turn = ++askedLines;
        if (Room is not { } room || Day is not { } day) return;
        var (wanted, words) = (Wanted, Words);
        IReadOnlyList<KeptLine> read = [];
        var isHidden = room.Server.HiddenPeople.Now();
        app.Thread.Aside(() => read = app.History.ChatDay(room.Server.Saved.Id, room.Key, day.Day), () =>
        {
            if (turn != askedLines) return;
            Lines = [.. read.Where(line => line.Own || !isHidden(line.Nick, line.Author)).Select(line =>
            {
                var time = DateTimeOffset.FromUnixTimeMilliseconds(line.Time).ToLocalTime().ToString("t", CultureInfo.CurrentCulture);
                var text = line.Files is { Count: > 0 } files ? $"{line.Text} [{string.Join(", ", files)}]".Trim() : line.Text;
                var isFound = Fits(line, wanted);
                IReadOnlyList<TextPiece> pieces = MessageText.Pieces(text);
                return new ArchiveLine(time, line.Name, isFound ? MessageText.Mark([new(false, pieces)], words)[0].Pieces : pieces, isFound, $"{time}, {line.Name}: {text}");
            })];
            Changed(nameof(Lines));
        });
    }

    /// <summary>Someone was hidden, or shown again.</summary>
    public void Again() => ReadDays();

    private void Tell() { foreach (var name in new[] { nameof(IsLooking), nameof(Days), nameof(Text) }) Changed(name); }
}
