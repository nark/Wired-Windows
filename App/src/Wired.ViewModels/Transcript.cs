using System.Collections.ObjectModel;
using System.Globalization;

namespace Wired.ViewModels;

public enum LineKind { Day, Unread, Message, Action, Notice }

/// <summary>Who a line, a person or a post is from: the picture they chose, or their initial.</summary>
public sealed record Portrait(string Nick, byte[]? Picture)
{
    public string Initial => PersonModel.InitialOf(Nick);
}

/// <summary>Someone who came or left.</summary>
internal readonly record struct Named(string Nick, string? Origin)
{
    public string Name => ThreadModel.Signed(Nick, Origin);
}

/// <summary>What is known of a message, wherever it comes from.</summary>
public sealed record Said(string Id, uint Person, string Nick, string Text, bool IsOwn, DateTimeOffset Time, IReadOnlyList<AttachmentModel> Attachments, bool IsAction = false, byte[]? Picture = null, string? Note = null, ReactionsModel? Reactions = null, IReadOnlyList<WebPicture>? Web = null, WatchColor? Color = null, Func<string, IReadOnlyList<Wired.Bridge.TextPlace>>? Naming = null, Sharing? Sharing = null, string? Author = null)
{
    /// <summary>With their server, when it is another one.</summary>
    public string Name => ThreadModel.Signed(Nick, Author);
    /// <summary>It names the user, who is told where.</summary>
    public bool IsMention => Naming is not null;
}

/// <summary>
/// A line of a chat or of a conversation. Its text does not change; how it touches its neighbours
/// does, and people who come one after the other share one line.
/// </summary>
/// <summary>Words of a message that come after something it shares.</summary>
public sealed record TextPart(IReadOnlyList<TextPiece> Pieces);

public sealed class Line : Observable
{
    private readonly ITexts texts;
    private bool joinsAbove, joinsBelow;
    private string text;
    private IReadOnlyList<TextPiece>? pieces;

    internal Line(ITexts texts, LineKind kind, DateTimeOffset time, string text, Said? said = null)
    {
        (this.texts, Kind, Time, this.text, Said) = (texts, kind, time, text, said);
        if (said is { IsOwn: false }) (Who, Whose, From) = (said.Person, said.Nick, said.Author);
    }

    public LineKind Kind { get; }
    public DateTimeOffset Time { get; }
    public Said? Said { get; }
    internal List<Named>? Nicks { get; init; }
    internal bool IsArrival { get; init; }

    // For those the user does not want to see

    /// <summary>Whom it is about, and under which nickname: that of the message, or the one they were hidden by.</summary>
    internal uint Who { get; set; }
    internal string Whose { get; set; } = "";
    /// <summary>Their server, when it is another one.</summary>
    internal string? From { get; init; }
    /// <summary>Its place among all of them, on screen or not.</summary>
    internal long Order { get; set; }
    /// <summary>It came when nobody was looking, and was not read since.</summary>
    internal bool IsNew { get; set; }

    public string Text { get => text; internal set { if (Set(ref text, value)) { (pieces, isCut, parts) = (null, false, null); Changed(nameof(Pieces)); } } }
    /// <summary>Those that were looked for, and are shown where they are.</summary>
    public string Words { get; internal set { if (!Set(ref field, value)) return; pieces = null; Changed(nameof(Pieces)); } } = "";
    public string Nick => Said?.Name ?? "";
    public bool IsOwn => Said?.IsOwn ?? false;
    public bool IsMention => Said?.IsMention ?? false;
    /// <summary>Zero for none, otherwise that of the watched word it holds, from 1.</summary>
    public int Mark => Said?.Color is { } color ? (int)color + 1 : 0;
    public bool IsTinted => Mark > 0;
    public Portrait? Portrait => Said is null ? null : new(Said.Nick, Said.Picture);
    public string TimeText => Time.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);
    public IReadOnlyList<TextPiece> Pieces => pieces ??= Kind == LineKind.Message || Kind == LineKind.Action ? Words.Length > 0 ? MessageText.Mark([new(false, Named)], Words)[0].Pieces : Named : [new(text)];
    private IReadOnlyList<TextPiece> Named => Said?.Naming is { } find ? MessageText.Name(MessageText.Pieces(Bubbled), find) : MessageText.Pieces(Bubbled);
    public bool IsLargeEmoji => Kind == LineKind.Message && MessageText.IsShortEmoji(Bubbled);
    /// <summary>There are words to show in a bubble.</summary>
    public bool HasText => Bubbled.Length > 0;

    // What it shares: the words before it in the bubble, then each thing as a card, and the words after it

    private IReadOnlyList<SharedPiece>? shared;
    private bool isCut;
    private IReadOnlyList<SharedPiece>? Shared
    {
        get
        {
            if (!isCut) (shared, isCut) = (Kind == LineKind.Message && Said?.Sharing is not null ? SharedLink.SharedIn(text) : null, true);
            return shared;
        }
    }
    /// <summary>The words of the bubble: all of them, or those before the first thing shared.</summary>
    private string Bubbled => Shared is [{ Link: null, Text: { } first }, ..] ? first : Shared is null ? text : "";
    private IReadOnlyList<object>? parts;
    /// <summary>After the bubble: cards (<see cref="SharedCard"/>) and words (<see cref="TextPart"/>).</summary>
    public IReadOnlyList<object> Parts => parts ??= Shared is not { } shared || Said?.Sharing is not { } sharing ? []
        : [.. shared.SkipWhile((piece, at) => at == 0 && piece.Link is null).Select(piece => piece.Link is { } link ? sharing.Card(piece.Title, link) : (object)new TextPart(MessageText.Pieces(piece.Text ?? "")))];
    public bool HasParts => Shared is not null;
    /// <summary>What it shares, by its title.</summary>
    private string Plain => Shared is null ? text : parts?.OfType<SharedCard>().FirstOrDefault(card => card.State == CardState.Hidden) is { } hidden ? hidden.Heading : SharedLink.ByTitle(text, texts);
    /// <summary>Null where nobody can react: a notice, a private message.</summary>
    public ReactionsModel? Reactions => Said?.Reactions;
    public IReadOnlyList<AttachmentModel> Attachments => Said?.Attachments ?? [];
    public string AttachmentText => Said is null ? "" : string.Join(", ", Said.Attachments);
    /// <summary>Those whose address is in the text. They wait to be asked for.</summary>
    public IReadOnlyList<WebPicture> Web => Said?.Web ?? [];
    public bool HasWeb => Said is { Web.Count: > 0 };
    public bool HasAttachments => Said is { Attachments.Count: > 0 };
    /// <summary>"Left on the server, encrypted", or that it could not be read.</summary>
    public string? Note => Said?.Note;
    public bool HasNote => Note is not null;

    /// <summary>It goes on what the same person was saying: the name and the time are written once.</summary>
    public bool JoinsAbove { get => joinsAbove; internal set { if (Set(ref joinsAbove, value)) Changed(nameof(ShowsHeading)); } }
    public bool JoinsBelow { get => joinsBelow; internal set { if (Set(ref joinsBelow, value)) Changed(nameof(ShowsPortrait)); } }
    public bool ShowsHeading => Kind == LineKind.Message && !joinsAbove;
    /// <summary>The picture stands once, at the foot of what one person said.</summary>
    public bool ShowsPortrait => Kind == LineKind.Message && !IsOwn && !joinsBelow;

    /// <summary>What a screen reader says: who, when and what, even where the name is not written.</summary>
    public string Spoken => Kind switch
    {
        LineKind.Message => (IsMention ? texts["Line_Mentions"] + " " : "") + texts.Format(HasAttachments ? "Line_SpokenFiles" : "Line_Spoken", IsOwn ? texts["Line_You"] : Nick, TimeText, Plain, AttachmentText),
        LineKind.Action => (IsMention ? texts["Line_Mentions"] + " " : "") + Acted,
        _ => Text,
    };

    /// <summary>"Bob waters the tomatoes".</summary>
    public string Acted => $"{Nick} {Text}";
    /// <summary>As it was typed, with the name of the user set off.</summary>
    public IReadOnlyList<TextPiece> ActedPieces => Said?.Naming is { } find ? [new($"{Nick} "), .. MessageText.Name([new(Text)], find)] : [new(Acted)];

    public override string ToString() => Spoken;

    internal bool Continues(Line? previous) => previous is { Kind: LineKind.Message, Said: { } before } && Kind == LineKind.Message && Said is { } now
        && before.Nick == now.Nick && before.Author == now.Author && before.Person == now.Person && before.IsOwn == now.IsOwn && Time - previous.Time < TimeSpan.FromMinutes(5) && Time >= previous.Time;
}

/// <summary>
/// What was said, day by day. Only the last page is given to the list on screen; the rest waits in memory,
/// and before it on the disk, until someone goes up to read it.
/// </summary>
public sealed class Transcript(ITexts texts, TimeProvider clock)
{
    /// <summary>What stays in memory. A chat lasts for days; its history is another matter.</summary>
    public const int Maximum = 1_000;
    /// <summary>What is shown at first, and added each time one comes to the top.</summary>
    public const int Page = 60;
    /// <summary>What the list holds while one stays at its end.</summary>
    private const int ShownAtMost = Page * 4;

    public LongList<Line> Lines { get; } = [];
    /// <summary>What comes before the lines on screen.</summary>
    private readonly List<Line> before = [];
    /// <summary>The messages in memory, on screen or not.</summary>
    internal IEnumerable<Said> Everything() => before.Concat(Lines).Select(line => line.Said).OfType<Said>();

    // What is not to be seen: put aside, and back in its place when its author is shown again

    /// <summary>Someone hidden, by their number or by their nickname. Null where nobody is: a private message goes with its conversation.</summary>
    internal Func<uint, string, string?, HiddenPerson?>? Hidden { get; init; }
    private readonly List<Line> aside = [];
    internal IEnumerable<Said> PutAside => aside.Select(line => line.Said).OfType<Said>();
    private long newest, oldest;

    private bool IsHidden(Named one) => Hidden?.Invoke(0, one.Nick, one.Origin) is not null;
    private bool IsHidden(Line line)
    {
        if (Hidden is null) return false;
        if (line.Nicks is { } nicks) return nicks.TrueForAll(IsHidden);
        if (line.Whose.Length == 0 || Hidden(line.Who, line.Whose, line.From) is not { } person) return false;
        // Once they have left, only the nickname they were hidden by tells it.
        line.Whose = person.Nick;
        return true;
    }

    /// <summary>The numbers of those who were there are given to others.</summary>
    internal void ForgetNumbers(uint? user = null) { foreach (var line in before.Concat(Lines).Concat(aside)) if (user is null || line.Who == user) line.Who = 0; }

    internal int News => before.Concat(Lines).Count(line => line.IsNew);
    internal int NewMentions => before.Concat(Lines).Count(line => line is { IsNew: true, IsMention: true });
    /// <summary>What is hidden was not seen.</summary>
    internal void AllRead() { foreach (var line in before.Concat(Lines)) line.IsNew = false; }

    /// <summary>Someone was hidden, or shown again.</summary>
    internal void HideAgain()
    {
        if (Hidden is null) return;
        var shown = before.Concat(Lines).Where(line => line.Kind != LineKind.Day).ToList();
        var (gone, back) = (shown.Where(IsHidden).ToHashSet(), aside.Where(line => !IsHidden(line)).ToHashSet());
        foreach (var line in shown.Concat(back)) if (line.Nicks is { } nicks && !gone.Contains(line)) line.Text = Crowd(nicks, line.IsArrival);
        if (gone.Count == 0 && back.Count == 0) return;
        var first = Lines.FirstOrDefault(line => line.Kind != LineKind.Day)?.Order ?? long.MaxValue;
        aside.RemoveAll(back.Contains);
        aside.AddRange(gone);
        aside.Sort((one, other) => one.Order.CompareTo(other.Order));
        List<Line> whole = [.. shown.Where(line => !gone.Contains(line)).Concat(back).OrderBy(line => line.Order)];
        // Nothing new is left under the mark.
        if (whole.FindIndex(line => line.Kind == LineKind.Unread) is >= 0 and var mark && !whole.Skip(mark).Any(line => line.IsNew)) whole.RemoveAt(mark);
        var made = ByDay(whole, before.Concat(Lines).Where(line => line.Kind == LineKind.Day));
        var at = made.FindIndex(line => line.Kind != LineKind.Day && line.Order >= first);
        at = Math.Max(0, Math.Min(at < 0 ? made.Count : at, made.Count - Page));
        if (at > 0 && made[at - 1].Kind == LineKind.Day) at--;
        before.Clear();
        before.AddRange(made.Take(at));
        borrowed = null;
        Lines.Become(made.Skip(at).ToList());
        Head();
        var seen = toSee.Count;
        toSee.RemoveAll(gone.Contains);
        toSee.AddRange(back.Where(line => line is { IsNew: true, IsMention: true }));
        toSee.Sort((one, other) => one.Order.CompareTo(other.Order));
        if (seen > 0 || toSee.Count > 0) MentionsChanged?.Invoke();
    }

    /// <summary>With the heading of each day, those there are when they still serve.</summary>
    private List<Line> ByDay(IReadOnlyList<Line> lines, IEnumerable<Line> headings)
    {
        var known = headings.DistinctBy(line => Day(line.Time)).ToDictionary(line => Day(line.Time));
        var made = new List<Line>();
        foreach (var line in lines)
        {
            if (made.Count == 0 || Day(made[^1].Time) != Day(line.Time)) made.Add(known.Remove(Day(line.Time), out var heading) ? heading : DayOf(line));
            Touch(made[^1], line);
            made.Add(line);
        }
        if (made.Count > 0) made[^1].JoinsBelow = false;
        return made;
    }

    /// <summary>One to be brought into view, until the view has done it.</summary>
    public Line? Wanted { get; set; }
    public event Action? WantedChanged;

    /// <summary>A message found by a search: what comes before it is read again as far as needed, and it is on screen with some of that.</summary>
    public void GoTo(DateTimeOffset time, string text, string words) =>
        GoTo(line => line.Said is { } said && said.Time.ToUnixTimeMilliseconds() == time.ToUnixTimeMilliseconds() && (said.Text == text || said.Text.Length == 0), time, words);

    /// <summary>One that came since Wired was opened, from a notification. Nothing happens when it is gone.</summary>
    internal void GoTo(DateTimeOffset time, string id)
    {
        bool Is(Line line) => line.Said is { } said && said.Time.ToUnixTimeMilliseconds() == time.ToUnixTimeMilliseconds() && said.Id == id;
        if (before.Concat(Lines).Any(Is)) GoTo(Is, time, "");
    }

    // The messages that name the user, until they have been on screen

    private readonly List<Line> toSee = [];
    /// <summary>The oldest first.</summary>
    public IReadOnlyList<Line> MentionsToSee => toSee;
    public event Action? MentionsChanged;
    /// <summary>Someone has this transcript in front of them.</summary>
    internal Func<bool> IsLookedAt { get; init; } = () => true;
    /// <summary>They have it again: what is in view is seen now.</summary>
    internal void LookAgain() { if (toSee.Count > 0) MentionsChanged?.Invoke(); }

    /// <summary>It is in view. That counts only for who looks.</summary>
    public void Seen(Line line) { if (toSee.Count > 0 && IsLookedAt() && toSee.Remove(line)) MentionsChanged?.Invoke(); }

    /// <summary>To the oldest one that was not seen. False when there is none.</summary>
    public bool GoToMention()
    {
        while (toSee.Count > 0)
        {
            var next = toSee[0];
            if (before.Contains(next) || Lines.Contains(next)) { GoTo(line => line == next, next.Time, ""); return true; }
            // The memory let it go.
            toSee.RemoveAt(0);
            MentionsChanged?.Invoke();
        }
        return false;
    }

    private void GoTo(Func<Line, bool> isWanted, DateTimeOffset time, string words)
    {
        while (!Lines.Concat(before).Any(isWanted))
        {
            // Those of the former days, up to that one.
            if (!HasFormer || before.Concat(Lines).FirstOrDefault(line => line.Kind != LineKind.Day) is { } first && first.Time < time.AddDays(-1) || !ReadFormer()) return;
        }
        if (before.FindIndex(line => isWanted(line)) is >= 0 and var at)
        {
            var from = Math.Max(0, at - Page / 2);
            var page = before.GetRange(from, before.Count - from);
            before.RemoveRange(from, page.Count);
            if (borrowed is not null && Lines.Count > 0 && Lines[0] == borrowed) Lines.RemoveAt(0);
            borrowed = null;
            if (page.Count > 0 && Lines.Count > 0 && Lines[0].Kind == LineKind.Day && Day(Lines[0].Time) == Day(page[^1].Time)) Lines.RemoveAt(0);
            if (page.Count > 0 && Lines.Count > 0) Touch(page[^1], Lines[0]);
            Lines.Replace([.. page, .. Lines]);
            Head();
        }
        if (Lines.FirstOrDefault(isWanted) is not { } found) return;
        foreach (var line in Lines) if (line.Words.Length > 0) line.Words = "";
        found.Words = words;
        (IsReadingBack, Wanted) = (true, found);
        WantedChanged?.Invoke();
    }

    /// <summary>The heading of a day that goes on above what is shown: it goes when the rest of that day comes.</summary>
    private Line? borrowed;

    /// <summary>After a line is added: whether the user wrote it brings the end into view.</summary>
    public event Action<Line>? Added;
    public bool IsEmpty => Lines.Count == 0;
    /// <summary>Those that are known, on screen or not.</summary>
    internal int Count => before.Count + Lines.Count;
    public Line? LastSaid => Lines.LastOrDefault(line => line.Said is not null) ?? before.FindLast(line => line.Said is not null);
    /// <summary>Someone reads back: nothing is taken from under their eyes.</summary>
    public bool IsReadingBack { get; set; }

    /// <param name="isNew">Nobody is looking.</param>
    public void Add(Said said, bool isNew = false) => Append(new(texts, said.IsAction ? LineKind.Action : LineKind.Message, said.Time, said.Text, said) { IsNew = isNew });

    /// <param name="nick">Whom it is about, if it is not to be read when they are hidden.</param>
    public void Notice(string text, uint user = 0, string? nick = null, string? origin = null) => Append(new(texts, LineKind.Notice, clock.GetUtcNow(), text) { Who = user, Whose = nick ?? "", From = origin });

    /// <summary>
    /// People who come, or who leave, one after the other share one line: on a busy server these
    /// would otherwise bury what is said.
    /// </summary>
    public void CameOrLeft(string who, bool isArrival, string? origin = null)
    {
        var nick = new Named(who, origin);
        var now = clock.GetUtcNow();
        if (Lines.LastOrDefault() is { Nicks: { } nicks } last && last.IsArrival == isArrival && Day(last.Time) == Day(now) && !IsHidden(nick))
        {
            nicks.Remove(nick);
            nicks.Add(nick);
            last.Text = Crowd(nicks, isArrival);
            return;
        }
        Append(new(texts, LineKind.Notice, now, Crowd([nick], isArrival)) { Nicks = [nick], IsArrival = isArrival });
    }

    private string Crowd(List<Named> all, bool isArrival)
    {
        // Of one that is put aside, all of them are hidden.
        var seen = all.Where(one => !IsHidden(one)).ToList();
        List<string> nicks = [.. (seen.Count == 0 ? all : seen).Select(one => one.Name)];
        var key = isArrival ? "Chat_joined" : "Chat_left";
        if (nicks.Count == 1) return texts.Format(key, nicks[0]);
        var shown = nicks.Count > 4 ? [.. nicks.Take(3), texts.Format("List_Others", nicks.Count - 3)] : nicks;
        return texts.Format(key + "_many", texts.Format("List_And", string.Join(", ", shown.Take(shown.Count - 1)), shown[^1]));
    }

    /// <summary>Where the reading stopped. There is one mark at most, and it goes with one's own next message.</summary>
    public void MarkUnread()
    {
        RemoveMark();
        Append(new(texts, LineKind.Unread, clock.GetUtcNow(), texts["Line_Unread"]));
    }

    private void RemoveMark()
    {
        before.RemoveAll(line => line.Kind == LineKind.Unread);
        for (var index = Lines.Count - 1; index >= 0; index--)
        {
            if (Lines[index].Kind != LineKind.Unread) continue;
            Lines.RemoveAt(index);
            if (index < Lines.Count) Join(index);
            return;
        }
    }

    public void Clear()
    {
        Lines.Clear();
        before.Clear();
        aside.Clear();
        (older, borrowed, FillsItself, Wanted) = (0, null, false, null);
        if (toSee.Count > 0) { toSee.Clear(); MentionsChanged?.Invoke(); }
    }

    /// <summary>A window taller than the page asks for more by itself. Not after "/clear": one has just put it away.</summary>
    public bool FillsItself { get; private set; } = true;

    // What comes before

    /// <summary>The lines of the day before those that are known, or null. Asked for only when they are needed.</summary>
    internal Func<IReadOnlyList<Said>?>? Former { get; set; }
    /// <summary>There may be more there: known without reading it.</summary>
    internal bool HasFormer { get; set; }
    public bool CanLoadOlder => before.Count > 0 || HasFormer;

    /// <summary>How many lines of former days were read again: they are not counted, or the next message would take them away.</summary>
    private int older;

    /// <summary>One day more, in memory. False when there is none.</summary>
    private bool ReadFormer()
    {
        if (Former?.Invoke() is not { } day) return HasFormer = false;
        var made = Made(day, oldest -= day.Count);
        // Read back in the day that is under way: it has one heading, not two.
        if (made.Count > 0)
        {
            if (before.Count > 0 && before[0].Kind == LineKind.Day && Day(before[0].Time) == Day(made[^1].Time)) before.RemoveAt(0);
            if (before.Count > 0) Touch(made[^1], before[0]);
        }
        older += made.Count;
        before.InsertRange(0, made);
        return true;
    }

    /// <summary>One page more, above. The list stays where it is.</summary>
    public void LoadOlder()
    {
        while (before.Count < Page && HasFormer) if (!ReadFormer()) break;
        if (before.Count == 0) return;
        var page = before.GetRange(Math.Max(0, before.Count - Page), Math.Min(Page, before.Count));
        before.RemoveRange(before.Count - page.Count, page.Count);
        if (borrowed is not null && Lines.Count > 0 && Lines[0] == borrowed) Lines.RemoveAt(0);
        borrowed = null;
        // The day of the first line on screen may have its heading in what comes now.
        if (Lines.Count > 0 && Lines[0].Kind == LineKind.Day && Day(Lines[0].Time) == Day(page[^1].Time)) Lines.RemoveAt(0);
        for (var index = 0; index < page.Count; index++) Lines.Insert(index, page[index]);
        Join(page.Count);
        Head();
    }

    /// <summary>The first line on screen is always that of a day.</summary>
    private void Head()
    {
        if (Lines.Count == 0 || Lines[0].Kind == LineKind.Day) return;
        Lines.Insert(0, borrowed = DayOf(Lines[0]));
        Lines[1].JoinsAbove = false;
    }

    /// <summary>Another chat is on screen: this one goes back to its last page, and will open at its end at once.</summary>
    public void Rest()
    {
        (IsReadingBack, Wanted) = (false, null);
        if (Lines.Count > Page + Page / 2) PutAway(Lines.Count - Page, atOnce: true);
    }

    /// <summary>The first lines wait in memory again.</summary>
    private void PutAway(int count, bool atOnce)
    {
        var away = Lines.Take(count).ToList();
        if (atOnce) Lines.Replace(Lines.Skip(count).ToList()); else for (var index = 0; index < count; index++) Lines.RemoveAt(0);
        if (away.Count > 0 && away[0] == borrowed) { away.RemoveAt(0); borrowed = null; }
        before.AddRange(away);
        if (before.Count > 1 && away.Count > 0 && before.Count > away.Count) Touch(before[^(away.Count + 1)], away[0]);
        Head();
    }

    /// <summary>From the beginning: messages kept from another day, or one that came late.</summary>
    public void Replace(IEnumerable<Said> all)
    {
        aside.Clear();
        var made = Made([.. all.OrderBy(said => said.Time).TakeLast(Maximum)], 0);
        newest = Maximum;
        before.Clear();
        borrowed = null;
        var from = Math.Max(0, made.Count - Page);
        before.AddRange(made.Take(from));
        Lines.Replace(made.Skip(from).ToList());
        Head();
    }

    /// <summary>With the heading of each day. The first line is always one.</summary>
    private List<Line> Made(IReadOnlyList<Said> all, long order)
    {
        List<Line> lines = [.. all.Select(said => new Line(texts, said.IsAction ? LineKind.Action : LineKind.Message, said.Time, said.Text, said) { Order = order++ })];
        aside.InsertRange(0, lines.Where(IsHidden));
        return ByDay([.. lines.Where(line => !IsHidden(line))], []);
    }

    private static DateOnly Day(DateTimeOffset time) => DateOnly.FromDateTime(time.LocalDateTime);

    private void Append(Line line)
    {
        line.Order = ++newest;
        if (IsHidden(line))
        {
            aside.Add(line);
            if (aside.Count > Maximum * 2) aside.RemoveRange(0, Maximum);
            return;
        }
        if (line.IsOwn) RemoveMark();
        // A few at a time: the list on screen moves at each removal.
        if (Lines.Count >= ShownAtMost + Page && !IsReadingBack) PutAway(Lines.Count - ShownAtMost, atOnce: false);
        // What is beyond the memory goes, the oldest first.
        if (before.Count + Lines.Count >= Maximum + older + Maximum / 10)
        {
            var much = before.Count + Lines.Count - Maximum - older;
            var first = Math.Min(much, before.Count);
            before.RemoveRange(0, first);
            for (var index = first; index < much; index++) Lines.RemoveAt(0);
            // The rest of a day that lost its heading.
            if (before.Count > 0 && before[0].Kind != LineKind.Day) before.Insert(0, DayOf(before[0]));
            Head();
        }
        if (Lines.Count == 0 || Day(Lines[^1].Time) != Day(line.Time)) Lines.Add(DayOf(line));
        Lines.Add(line);
        Join(Lines.Count - 1);
        if (line.IsMention)
        {
            toSee.Add(line);
            if (toSee.Count > 99) toSee.RemoveAt(0);
            MentionsChanged?.Invoke();
        }
        Added?.Invoke(line);
    }

    /// <summary>How a line and the one above it touch.</summary>
    private void Join(int index) { if (index > 0 && index < Lines.Count) Touch(Lines[index - 1], Lines[index]); }

    private static void Touch(Line above, Line line)
    {
        var joins = line.Continues(above);
        (line.JoinsAbove, above.JoinsBelow) = (joins, joins);
    }

    private Line DayOf(Line line) => new(texts, LineKind.Day, line.Time, DayText(line.Time));

    /// <summary>"Today", "Yesterday", then the date.</summary>
    internal string DayText(DateTimeOffset time)
    {
        var (day, today) = (Day(time), Day(clock.GetUtcNow()));
        if (day == today) return texts["Day_Today"];
        if (day == today.AddDays(-1)) return texts["Day_Yesterday"];
        return day.Year == today.Year ? $"{day.ToString("dddd", CultureInfo.CurrentCulture)} {day.ToString("M", CultureInfo.CurrentCulture)}" : day.ToString("D", CultureInfo.CurrentCulture);
    }

    /// <summary>Midnight: what was today is yesterday.</summary>
    internal void DayChanged()
    {
        foreach (var line in Lines.Concat(before).ToList()) if (line.Kind == LineKind.Day) line.Text = DayText(line.Time);
    }
}

/// <summary>
/// Whether a list keeps to its end. Only the user's hand changes this. A list tells its height before
/// its rows are measured, then corrects it: asked once to go to the end, it stops short of it, and
/// taking that for a wish to read back would leave one's own message out of
/// sight. So the end is asked for again after each measure, until it is there.
/// </summary>
public sealed class EndFollower
{
    private const double Near = 12;
    private int tries;
    private double former;

    public bool IsFollowing { get; private set; } = true;
    /// <summary>What came while one was reading back.</summary>
    public int Unseen { get; private set; }
    public bool HasNews => Unseen > 0;

    /// <summary>After each measure or movement. True when the list must go to its end.</summary>
    /// <param name="offset">Where the list is.</param>
    /// <param name="end">Where it can go, as far as it knows now.</param>
    /// <param name="isTouched">The wheel, a finger, a key or the scroll bar was used just now.</param>
    public bool Moved(double offset, double end, bool isTouched)
    {
        var distanceToEnd = end - offset;
        var isGoingUp = offset < former - 0.5;
        former = offset;
        // A hand that goes up. A message that arrives under a hand at rest is not a wish to read back.
        if (isTouched && isGoingUp && distanceToEnd > Near)
        {
            (IsFollowing, tries) = (false, 0);
            return false;
        }
        if (distanceToEnd <= 1)
        {
            tries = 0;
            // The end came to someone who was reading back: the lines below are gone, or the window grew.
            (IsFollowing, Unseen) = (true, 0);
            return false;
        }
        if (isTouched && distanceToEnd <= Near) (IsFollowing, Unseen) = (true, 0);
        // A list that never settles must not hold the window.
        return IsFollowing && ++tries <= 60;
    }

    /// <summary>What the user says always brings them to the end. True when the list must go there.</summary>
    /// <param name="isSaid">Someone came or left: worth a line, not a number on the button.</param>
    public bool Added(bool isOwn, bool isSaid = true)
    {
        tries = 0;
        if (isOwn) IsFollowing = true;
        if (!IsFollowing && isSaid) Unseen++;
        return IsFollowing;
    }

    /// <summary>To something that was found, above: the end no longer calls.</summary>
    public void ReadBack() => (IsFollowing, tries) = (false, 0);

    /// <summary>The button that goes down, or another chat on screen: where the former one was says nothing of this one.</summary>
    public void GoToEnd() => (IsFollowing, Unseen, tries, former) = (true, 0, 0, 0);
}
