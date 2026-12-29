using System.Globalization;
using System.Text;

namespace Wired.ViewModels;

/// <summary>The parts of Search Everywhere, in the order they are shown.</summary>
public enum SearchSection { Servers, People, Chats, Messages, Boards, Files }

public static class SearchSections
{
    public static IReadOnlyList<SearchSection> All { get; } = [SearchSection.Servers, SearchSection.People, SearchSection.Chats, SearchSection.Messages, SearchSection.Boards, SearchSection.Files];

    /// <summary>Answered by the servers, not from what this computer knows.</summary>
    public static bool IsAskedOfServers(this SearchSection section) => section is SearchSection.Boards or SearchSection.Files;

    /// <summary>The right an account needs before its server searches.</summary>
    public static string? Right(this SearchSection section) => section switch
    {
        SearchSection.Boards => "wired.account.board.search_boards",
        SearchSection.Files => "wired.account.file.search_files",
        _ => null,
    };

    public static string Title(this SearchSection section, ITexts texts) => texts[section switch
    {
        SearchSection.Servers => "Search_Servers",
        SearchSection.People => "Search_People",
        SearchSection.Chats => "Search_Chats",
        SearchSection.Messages => "Search_Messages",
        SearchSection.Boards => "Search_Boards",
        _ => "Search_Files",
    }];
}

/// <summary>What the user typed, ready to be compared.</summary>
public sealed record SearchQuery
{
    public const int MinimumLength = 2;

    public SearchQuery(string raw)
    {
        Text = raw.Trim();
        Tokens = Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    }

    public string Text { get; }
    /// <summary>The words, each to be found.</summary>
    public IReadOnlyList<string> Tokens { get; }
    public bool IsSearchable => new StringInfo(Text).LengthInTextElements >= MinimumLength;

    public bool Equals(SearchQuery? other) => other is not null && other.Text == Text;
    public override int GetHashCode() => Text.GetHashCode(StringComparison.Ordinal);
}

/// <summary>A piece of a text, set off when it is what was looked for.</summary>
public readonly record struct SearchPiece(string Text, bool IsFound);

/// <summary>How well a text answers a query, and where the words are. Neither the case nor the accents count.</summary>
public static class SearchMatcher
{
    /// <summary>A text in small letters without accents, and for each of its letters where it was in the text.</summary>
    private readonly record struct Folded(string Text, int[] Starts, int[] Ends);

    private static Folded Fold(string text)
    {
        var plain = new StringBuilder(text.Length);
        List<int> starts = new(text.Length), ends = new(text.Length);
        for (var at = 0; at < text.Length;)
        {
            var length = char.IsSurrogatePair(text, at) ? 2 : 1;
            var piece = text.Substring(at, length);
            string parts;
            // A lone half of a pair cannot be decomposed: it stays as it is.
            try { parts = piece.Normalize(NormalizationForm.FormD); } catch (ArgumentException) { parts = piece; }
            foreach (var letter in parts)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(letter) == UnicodeCategory.NonSpacingMark) continue;
                plain.Append(char.ToLowerInvariant(letter));
                starts.Add(at);
                ends.Add(at + length);
            }
            at += length;
        }
        return new(plain.ToString(), [.. starts], [.. ends]);
    }

    private static string Plain(string text) => Fold(text).Text;

    private static bool IsWordStart(string text, int at) => at <= 0 || !char.IsLetterOrDigit(text[at - 1]);

    /// <summary>Null when the text does not answer; every word must be found.</summary>
    public static int? Score(string text, SearchQuery query)
    {
        if (query.Tokens.Count == 0 || text.Length == 0) return null;
        var folded = Fold(text);
        var whole = Plain(query.Text);
        var found = whole.Length == 0 ? -1 : folded.Text.IndexOf(whole, StringComparison.Ordinal);
        if (found >= 0)
        {
            if (found == 0 && whole.Length == folded.Text.Length) return 1000;
            if (found == 0) return 800;
            return IsWordStart(text, folded.Starts[found]) ? 600 : 400;
        }
        var score = 200;
        foreach (var token in query.Tokens)
        {
            var plain = Plain(token);
            var at = plain.Length == 0 ? -1 : folded.Text.IndexOf(plain, StringComparison.Ordinal);
            if (at < 0) return null;
            if (IsWordStart(text, folded.Starts[at])) score += 50;
        }
        return score;
    }

    /// <summary>The best of a title and of other texts; found in the title, it counts more.</summary>
    public static int? Score(string title, IEnumerable<string> others, SearchQuery query)
    {
        var rest = others.ToList();
        var inTitle = Score(title, query);
        var inOthers = rest.Select(other => Score(other, query)).Where(score => score is not null).Max() is { } best ? best - 150 : (int?)null;
        return (inTitle, inOthers) switch
        {
            ({ } a, { } b) => Math.Max(a, b),
            ({ } a, null) => a,
            (null, { } b) => Math.Max(b, 1),
            // The words may be spread over the title and the rest.
            _ => Score(string.Join(' ', [title, .. rest]), query) is { } spread ? Math.Max(spread - 200, 1) : null,
        };
    }

    /// <summary>Where the words are in the text, merged, in order: the start and the length of each.</summary>
    public static IReadOnlyList<(int Start, int Length)> Ranges(string text, SearchQuery query)
    {
        if (text.Length == 0) return [];
        var folded = Fold(text);
        List<(int Start, int End)> found = [];
        foreach (var needle in new[] { query.Text }.Concat(query.Tokens).Select(Plain).Where(needle => needle.Length > 0).Distinct())
        {
            for (var from = 0; from < folded.Text.Length;)
            {
                var at = folded.Text.IndexOf(needle, from, StringComparison.Ordinal);
                if (at < 0) break;
                // An accent written apart goes with its letter.
                var end = folded.Ends[at + needle.Length - 1];
                while (end < text.Length && CharUnicodeInfo.GetUnicodeCategory(text[end]) == UnicodeCategory.NonSpacingMark) end++;
                found.Add((folded.Starts[at], end));
                from = at + needle.Length;
            }
        }
        List<(int Start, int End)> merged = [];
        foreach (var range in found.OrderBy(range => range.Start))
        {
            if (merged.Count > 0 && range.Start <= merged[^1].End) merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, range.End));
            else merged.Add(range);
        }
        return [.. merged.Select(range => (range.Start, range.End - range.Start))];
    }

    /// <summary>The text in pieces, those found set off.</summary>
    public static IReadOnlyList<SearchPiece> Pieces(string text, SearchQuery? query)
    {
        if (query is null || text.Length == 0) return [new(text, false)];
        List<SearchPiece> pieces = [];
        var at = 0;
        foreach (var (start, length) in Ranges(text, query))
        {
            if (start > at) pieces.Add(new(text[at..start], false));
            pieces.Add(new(text.Substring(start, length), true));
            at = start + length;
        }
        if (at < text.Length) pieces.Add(new(text[at..], false));
        return pieces;
    }

    /// <summary>The text on one line, cut around the first word found.</summary>
    public static string Excerpt(string text, SearchQuery query, int radius = 60)
    {
        var line = string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
        if (line.Length <= radius * 2) return line;
        if (Ranges(line, query) is not [var first, ..]) return Cut(line, 0, radius * 2) + "…";
        var lower = Math.Max(first.Start - radius / 2, 0);
        var upper = Math.Min(lower + radius * 2, line.Length);
        var excerpt = Cut(line, lower, upper).Trim();
        if (lower > 0) excerpt = "…" + excerpt;
        if (upper < line.Length) excerpt += "…";
        return excerpt;
    }

    /// <summary>Without half of a pair at either end.</summary>
    private static string Cut(string text, int from, int to)
    {
        if (from > 0 && from < text.Length && char.IsLowSurrogate(text[from])) from++;
        if (to < text.Length && to > from && char.IsLowSurrogate(text[to])) to--;
        return text[from..Math.Max(from, to)];
    }
}

/// <summary>What a result leads to. The application knows the kinds it makes; the tests make their own.</summary>
public abstract record SearchTarget;

/// <summary>Something found, in one section, on one server or in what this computer kept of it.</summary>
public sealed record SearchResult(SearchSection Section, Guid? Server, string ServerName, string Title, SearchTarget Target, string Key)
{
    public string Subtitle { get; init; } = "";
    /// <summary>The text the words were found in, cut around them.</summary>
    public string? Excerpt { get; init; }
    public DateTimeOffset? Date { get; init; }
    public int Score { get; init; }

    public string Id => $"{(int)Section}|{Server?.ToString("N") ?? ServerName}|{Key}";

    /// <summary>The best first; the most recent among equals.</summary>
    public static int Compare(SearchResult one, SearchResult other)
    {
        if (one.Score != other.Score) return other.Score.CompareTo(one.Score);
        if (one.Date is { } left && other.Date is { } right && left != right) return right.CompareTo(left);
        if (one.Date is not null && other.Date is null) return -1;
        if (one.Date is null && other.Date is not null) return 1;
        return StringComparer.CurrentCultureIgnoreCase.Compare(one.Title, other.Title);
    }

    internal static readonly Comparer<SearchResult> Ranking = Comparer<SearchResult>.Create(Compare);
}

/// <summary>A connected server, and what it may be asked.</summary>
public sealed record SearchServer(Guid Id, string Name, IReadOnlyList<SearchSection> RemoteSections)
{
    /// <summary>Only the sections the account may search: a server that does not give the right is not asked.</summary>
    public static IReadOnlyList<SearchSection> SectionsFor(Func<string, bool> granted) =>
        [.. SearchSections.All.Where(section => section.IsAskedOfServers() && section.Right() is { } right && granted(right))];
}

/// <summary>The results of one search: those of this computer at once, those of the servers and of the disk as they come.</summary>
public sealed class SearchResultSet
{
    public const int LimitPerServer = 50;
    public const int LimitPerSection = 150;

    private readonly Dictionary<SearchSection, List<SearchResult>> local = [];
    private readonly Dictionary<(SearchSection Section, Guid Source), List<SearchResult>> received = [];
    private readonly Dictionary<SearchSection, HashSet<Guid>> waiting = [];
    private readonly Dictionary<SearchSection, IReadOnlyList<SearchResult>> made = [];

    /// <summary>The sections this computer answers at once, replaced.</summary>
    public void SetLocal(IEnumerable<SearchResult> results)
    {
        var all = results.ToList();
        foreach (var section in SearchSections.All.Where(section => !section.IsAskedOfServers()))
        {
            local[section] = Ordered(all.Where(result => result.Section == section), LimitPerSection);
            made.Remove(section);
        }
    }

    public void Expect(SearchSection section, Guid source)
    {
        if (!waiting.TryGetValue(section, out var those)) waiting[section] = those = [];
        those.Add(source);
    }

    /// <summary>What one source found in a section: it replaces what it said before there.</summary>
    public void Receive(IEnumerable<SearchResult> results, SearchSection section, Guid source, int limit = LimitPerServer)
    {
        received[(section, source)] = Ordered(results.Where(result => result.Section == section), limit);
        made.Remove(section);
    }

    public void Finish(SearchSection section, Guid source)
    {
        if (waiting.TryGetValue(section, out var those) && those.Remove(source) && those.Count == 0) waiting.Remove(section);
    }

    public bool IsWaiting(SearchSection section) => waiting.ContainsKey(section);
    public bool IsWaitingForAny => waiting.Count > 0;

    public IReadOnlyList<SearchResult> Results(SearchSection section, Guid? server = null)
    {
        if (!made.TryGetValue(section, out var all))
        {
            var mine = local.GetValueOrDefault(section) ?? [];
            made[section] = all = Ordered(mine.Concat(received.Where(entry => entry.Key.Section == section).SelectMany(entry => entry.Value)), LimitPerSection);
        }
        return server is { } only ? [.. all.Where(result => result.Server == only)] : all;
    }

    public bool IsEmpty => SearchSections.All.All(section => Results(section).Count == 0);

    private static List<SearchResult> Ordered(IEnumerable<SearchResult> results, int limit)
    {
        HashSet<string> seen = [];
        return [.. results.Where(result => seen.Add(result.Id)).Order(SearchResult.Ranking).Take(limit)];
    }
}

/// <summary>A line of the list: a result, or the one that shows all of a section.</summary>
public sealed record SearchRow(SearchSection Section, SearchResult? Result, int Count = 0)
{
    public bool IsShowAll => Result is null;
    public string Id => Result?.Id ?? $"all-{(int)Section}";
}

/// <summary>The sections and lines shown for a set of results, and the moves of the keyboard among them.</summary>
public sealed class SearchLayout
{
    /// <summary>With every section shown, each shows its best few.</summary>
    public const int LinesPerSectionWhenAll = 5;

    public SearchLayout(SearchResultSet results, SearchSection? only, Guid? server)
    {
        List<(SearchSection, IReadOnlyList<SearchRow>)> groups = [];
        foreach (var section in SearchSections.All.Where(section => only is null || only == section))
        {
            var found = results.Results(section, server);
            if (found.Count == 0) continue;
            if (only is null && found.Count > LinesPerSectionWhenAll)
                groups.Add((section, [.. found.Take(LinesPerSectionWhenAll).Select(result => new SearchRow(section, result)), new SearchRow(section, null, found.Count)]));
            else groups.Add((section, [.. found.Select(result => new SearchRow(section, result))]));
        }
        Groups = groups;
    }

    public IReadOnlyList<(SearchSection Section, IReadOnlyList<SearchRow> Rows)> Groups { get; }
    public IReadOnlyList<SearchRow> Rows => [.. Groups.SelectMany(group => group.Rows)];

    /// <summary>The line <paramref name="step"/> lines away, staying within the list.</summary>
    public SearchRow? RowAfter(string? id, int step)
    {
        var rows = Rows;
        if (rows.Count == 0) return null;
        var index = id is null ? -1 : rows.ToList().FindIndex(row => row.Id == id);
        if (index < 0) return step >= 0 ? rows[0] : rows[^1];
        return rows[Math.Clamp(index + step, 0, rows.Count - 1)];
    }

    /// <summary>The first line of the next section, or of the one before, going round.</summary>
    public SearchRow? FirstRowOfSectionAfter(string? id, int step)
    {
        if (Groups.Count == 0) return null;
        var current = id is null ? -1 : Groups.ToList().FindIndex(group => group.Rows.Any(row => row.Id == id));
        var next = current < 0 ? step >= 0 ? 0 : Groups.Count - 1 : ((current + step) % Groups.Count + Groups.Count) % Groups.Count;
        return Groups[next].Rows[0];
    }
}

/// <summary>The last searches that led somewhere, kept with the settings.</summary>
public sealed class SearchRecents(Func<IReadOnlyList<string>> read, Action<IReadOnlyList<string>> write)
{
    public const int Limit = 8;

    public IReadOnlyList<string> All => read();

    public void Add(string text)
    {
        text = text.Trim();
        if (!new SearchQuery(text).IsSearchable) return;
        var kept = All.Where(known => !string.Equals(known, text, StringComparison.OrdinalIgnoreCase));
        write([.. new[] { text }.Concat(kept).Take(Limit)]);
    }

    public void Clear() => write([]);
}

/// <summary>Where the results come from: the application, or the tests.</summary>
public interface ISearchProvider
{
    /// <summary>The connected servers, with what each may be asked.</summary>
    IReadOnlyList<SearchServer> Servers();
    /// <summary>Servers, people, chats and messages: what is in memory, at once.</summary>
    IReadOnlyList<SearchResult> Local(SearchQuery query);
    /// <summary>What was kept on the disk, read away from the window: <paramref name="then"/> on its thread. False: nothing to read.</summary>
    bool Kept(SearchQuery query, Func<bool> isStale, Action<IReadOnlyList<SearchResult>> then);
    /// <summary>The boards or the files of one server: <paramref name="then"/> on the thread of the window, with null when it failed or took too long.</summary>
    void Ask(SearchSection section, SearchServer server, SearchQuery query, Action<IReadOnlyList<SearchResult>?> then);
}

/// <summary>
/// Runs a search as the user types: waits for a pause, answers from this computer at once, asks every connected server for
/// its boards and files, and drops the answers of a search that typing has replaced.
/// </summary>
public sealed class SearchEngine : Observable
{
    /// <summary>The source of what was read on the disk, among the servers.</summary>
    public static readonly Guid KeptSource = new("6b1f5c2e-8d0a-4f43-9a51-3c7e2d4b9f10");
    public static readonly TimeSpan UsualPause = TimeSpan.FromMilliseconds(250);

    private readonly ISearchProvider provider;
    private readonly IInterfaceThread thread;
    private readonly TimeSpan pause;
    private string text = "";
    private SearchSection? onlySection;
    private Guid? onlyServer;

    public SearchEngine(ISearchProvider provider, IInterfaceThread thread, TimeSpan? pause = null) => (this.provider, this.thread, this.pause) = (provider, thread, pause ?? UsualPause);

    public string Text { get => text; set { if (Set(ref text, value ?? "")) Schedule(now: false); } }
    /// <summary>Only this section; null for all.</summary>
    public SearchSection? OnlySection { get => onlySection; set { if (Set(ref onlySection, value)) Tell(); } }
    /// <summary>Only this server; null for all.</summary>
    public Guid? OnlyServer { get => onlyServer; set { if (Set(ref onlyServer, value)) Tell(); } }
    public SearchResultSet Results { get; private set; } = new();
    /// <summary>The query the results answer.</summary>
    public SearchQuery? AnsweredQuery { get; private set; }
    /// <summary>Those searched, for the filter.</summary>
    public IReadOnlyList<SearchServer> Servers { get; private set; } = [];
    private int generation;
    internal int Generation => Volatile.Read(ref generation);

    public SearchQuery Query => new(text);
    public SearchLayout Layout => new(Results, onlySection, onlyServer);

    /// <summary>Something changed in what is shown.</summary>
    public event Action? Updated;

    /// <summary>Again now, for the text already there: the panel is shown again.</summary>
    public void Refresh() => Schedule(now: true);
    public void Clear() => Text = "";

    private void Tell()
    {
        Changed(nameof(Layout));
        Updated?.Invoke();
    }

    private void Schedule(bool now)
    {
        var generation = Interlocked.Increment(ref this.generation);
        var query = Query;
        if (!query.IsSearchable)
        {
            (Results, AnsweredQuery) = (new(), null);
            Tell();
            return;
        }
        if (now || pause <= TimeSpan.Zero) { Search(query, generation); return; }
        thread.PostAfter(pause, () => { if (generation == Generation) Search(query, generation); });
    }

    private void Search(SearchQuery query, int generation)
    {
        var results = new SearchResultSet();
        results.SetLocal(provider.Local(query));
        var servers = provider.Servers();
        foreach (var server in servers) foreach (var section in server.RemoteSections) results.Expect(section, server.Id);
        (Results, AnsweredQuery, Servers) = (results, query, servers);
        if (onlyServer is { } only && servers.All(server => server.Id != only)) onlyServer = null;
        bool IsStale() => generation != Generation;
        results.Expect(SearchSection.Chats, KeptSource);
        if (!provider.Kept(query, IsStale, found => Take(found, SearchSection.Chats, KeptSource, SearchResultSet.LimitPerSection)))
            results.Finish(SearchSection.Chats, KeptSource);
        foreach (var server in servers)
            foreach (var section in server.RemoteSections)
                provider.Ask(section, server, query, found => Take(found, section, server.Id, SearchResultSet.LimitPerServer));
        Tell();

        void Take(IReadOnlyList<SearchResult>? found, SearchSection section, Guid source, int limit)
        {
            // Typing went on: this answer is of a search already replaced.
            if (IsStale()) return;
            if (found is not null) results.Receive(found, section, source, limit);
            results.Finish(section, source);
            Tell();
        }
    }
}

/// <summary>The panel of Search Everywhere: what is chosen, and what each key does.</summary>
public sealed class SearchPanelModel : Observable
{
    private readonly SearchRecents recents;
    private string? selectedId;
    private int? selectedRecent;

    public SearchPanelModel(SearchEngine engine, SearchRecents recents)
    {
        (Engine, this.recents) = (engine, recents);
        Recents = recents.All;
        engine.Updated += () => Changed(nameof(SelectedRow));
    }

    public SearchEngine Engine { get; }
    public IReadOnlyList<string> Recents { get; private set; }
    /// <summary>The line chosen with the keyboard or a click; the first one when none is.</summary>
    public string? SelectedId { get => selectedId; set { if (Set(ref selectedId, value)) Changed(nameof(SelectedRow)); } }
    /// <summary>In the recent searches, when nothing is typed.</summary>
    public int? SelectedRecent { get => selectedRecent; set => Set(ref selectedRecent, value); }

    /// <summary>Closes the panel.</summary>
    public Action Close { get; set; } = () => { };
    /// <summary>What Enter (false) or Ctrl+Enter (true) does with a result.</summary>
    public Action<SearchResult, bool> Act { get; set; } = (_, _) => { };

    public SearchLayout Layout => Engine.Layout;
    public SearchRow? SelectedRow => Layout.Rows is var rows && rows.Count > 0 ? rows.FirstOrDefault(row => row.Id == selectedId) ?? rows[0] : null;
    public SearchResult? SelectedResult => SelectedRow?.Result;
    public bool IsShowingRecents => Engine.Text.Trim().Length == 0;

    /// <summary>The panel comes on screen: all the sections, the first line, and the results again.</summary>
    public void WasShown()
    {
        Recents = recents.All;
        Changed(nameof(Recents));
        Engine.OnlySection = null;
        (SelectedId, SelectedRecent) = (null, null);
        Engine.Refresh();
    }

    /// <summary>↑ and ↓.</summary>
    public void Move(int step)
    {
        if (IsShowingRecents)
        {
            if (Recents.Count == 0) return;
            var current = selectedRecent ?? (step > 0 ? -1 : Recents.Count);
            SelectedRecent = Math.Clamp(current + step, 0, Recents.Count - 1);
            return;
        }
        SelectedId = Layout.RowAfter(SelectedRow?.Id, step)?.Id;
    }

    /// <summary>Tab, Shift+Tab, Ctrl+↓, Ctrl+↑.</summary>
    public void JumpSection(int step) => SelectedId = Layout.FirstRowOfSectionAfter(SelectedRow?.Id, step)?.Id;

    /// <summary>Ctrl+1…Ctrl+6: that section alone; again, or Ctrl+0, every section.</summary>
    public void ToggleSection(SearchSection? section)
    {
        Engine.OnlySection = Engine.OnlySection == section ? null : section;
        SelectedId = null;
    }

    public void ShowSection(SearchSection? section)
    {
        Engine.OnlySection = section;
        SelectedId = null;
    }

    /// <summary>Escape: one section back to all, then the field emptied, then the panel closed.</summary>
    public void Escape()
    {
        if (Engine.OnlySection is not null && !IsShowingRecents) Engine.OnlySection = null;
        else if (Engine.Text.Length > 0) { Engine.Clear(); SelectedId = null; }
        else Close();
    }

    /// <summary>Enter, or Ctrl+Enter for the second action.</summary>
    public void Activate(bool secondary = false)
    {
        if (IsShowingRecents)
        {
            if (selectedRecent is { } index && index < Recents.Count) UseRecent(Recents[index]);
            return;
        }
        switch (SelectedRow)
        {
            case { IsShowAll: true } all: ShowSection(all.Section); break;
            case { Result: { } result }: Open(result, secondary); break;
        }
    }

    public void Open(SearchResult result, bool secondary = false)
    {
        recents.Add(Engine.Text);
        Close();
        Act(result, secondary);
    }

    public void UseRecent(string text)
    {
        Engine.Text = text;
        (SelectedRecent, SelectedId) = (null, null);
    }

    public void ClearRecents()
    {
        recents.Clear();
        Recents = [];
        Changed(nameof(Recents));
        SelectedRecent = null;
    }
}
