using System.Globalization;
using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>Something that was done on the server.</summary>
public sealed class ActModel(ServerModel server, ServerAct act, string what)
{
    internal ServerAct Act => act;
    public string Time => server.ShortTime(DateTimeOffset.FromUnixTimeMilliseconds(act.Time));
    public string Who => act.Login.Length > 0 && act.Login != act.Nick ? $"{act.Nick} ({act.Login})" : act.Nick;
    public string Text => act.Parameters.Any(part => part.Length > 0) ? $"{what} — {string.Join(", ", act.Parameters.Where(part => part.Length > 0))}" : what;
    public string Address => act.Address;
    public string Login => act.Login;
    /// <summary>The first word of its name: "file", "account"…</summary>
    internal string Category => act.Kind.IndexOf('.', StringComparison.Ordinal) is > 0 and var dot ? act.Kind[..dot] : "";
    public override string ToString() => $"{Time}, {Who}, {Text}, {Address}";

    /// <summary>The same one, told as it happened and read again in the list: the servers say no number.</summary>
    internal bool IsSame(ActModel other) => other.Act is var its && Math.Abs(its.Time - act.Time) <= 2 && its.Kind == act.Kind && its.Nick == act.Nick && its.Login == act.Login && its.Address == act.Address && its.Parameters.SequenceEqual(act.Parameters);
}

/// <summary>The last things that happened, or one week. A week is counted in days of this computer.</summary>
public sealed record ActsPeriod(DateTime? From, string Text)
{
    public override string ToString() => Text;
}

/// <summary>One among the values that are there, to see only what goes with it. Null: all.</summary>
public sealed class ActsFilter : Observable
{
    private readonly Action changed;
    private readonly Func<ActModel, string> of;
    private readonly Func<string, string> named;
    private readonly HashSet<string> known = [];
    private string? chosen;

    internal ActsFilter(Func<ActModel, string> of, Action changed, Func<string, string>? named = null) => (this.of, this.changed, this.named) = (of, changed, named ?? (value => value));

    /// <summary>In their order, with the words to show.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Values => [.. known.Select(value => new KeyValuePair<string, string>(value, named(value))).OrderBy(value => value.Value, StringComparer.CurrentCultureIgnoreCase)];
    public string? Chosen { get => chosen; set { if (Set(ref chosen, value is { Length: > 0 } ? value : null)) { Changed(nameof(ChosenText)); changed(); } } }
    public string? ChosenText => chosen is null ? null : named(chosen);
    internal bool Fits(ActModel act) => chosen is null || of(act) == chosen;

    internal void Learn(ActModel act) { if (of(act) is { Length: > 0 } value && known.Add(value)) Changed(nameof(Values)); }
    /// <summary>One that is not in this period would hide everything.</summary>
    internal void Learn(IEnumerable<ActModel> acts)
    {
        known.Clear();
        foreach (var act in acts) if (of(act) is { Length: > 0 } value) known.Add(value);
        if (chosen is not null && !known.Contains(chosen)) { chosen = null; Changed(nameof(Chosen)); Changed(nameof(ChosenText)); }
        Changed(nameof(Values));
    }
    internal void Forget() { chosen = null; Changed(nameof(Chosen)); Changed(nameof(ChosenText)); }
}

/// <summary>What happened on the server: the last things, followed as they come, or week by week since the beginning.</summary>
public sealed class ActsList : Observable
{
    private const int Latest = 1_000, Longest = 5_000;
    /// <summary>Twenty years: a clock that was wrong one day must not make a list of a million weeks.</summary>
    private const int MostWeeks = 1_044;
    private readonly ServerModel server;
    private readonly Dictionary<string, string> names = [];
    /// <summary>Of the period, the last on top.</summary>
    private List<ActModel> all = [];
    private readonly List<ActModel> held = [];
    private readonly List<ServerAct> coming = [];
    private ActsPeriod period;
    private string search = "";
    private bool isWatching;

    internal ActsList(ServerModel server, Action showAll)
    {
        this.server = server;
        Periods = [period = new(null, server.Texts["Acts_Latest"])];
        Nick = new(act => act.Act.Nick, Filter);
        Login = new(act => act.Act.Login, Filter);
        Address = new(act => act.Act.Address, Filter);
        Category = new(act => act.Category, Filter, CategoryName);
        Shelf = new(server, "Act_None", Load)
        {
            Hides = () => Shown.Count > 0 || all.Count == 0 ? null : new(search.Length > 0 && !HasFilter ? server.Texts.Format("Filter_Hides", search, all.Count) : server.Texts.Format("Acts_Hidden", all.Count), server.Texts["Filter_ShowAll"], () =>
            {
                foreach (var filter in Filters) filter.Forget();
                ShowsConsultations = true;
                showAll();
                Show();
            }),
        };
    }

    public Shelf Shelf { get; }
    /// <summary>Changed in place: a line that comes does not take the list from under the eyes.</summary>
    public LongList<ActModel> Shown { get; } = [];
    public ActsFilter Nick { get; }
    public ActsFilter Login { get; }
    public ActsFilter Address { get; }
    public ActsFilter Category { get; }
    private IEnumerable<ActsFilter> Filters => [Nick, Login, Address, Category];

    /// <summary>Those that only say someone looked at something: hidden unless asked for, they drown what happened.</summary>
    internal static readonly HashSet<string> Consultations =
    [
        "user.got_info", "user.got_users", "file.listed_directory", "file.got_info", "file.searched", "file.previewed_file",
        "account.listed_users", "account.listed_groups", "account.read_user", "account.read_group", "board.got_boards",
        "board.got_threads", "board.got_thread", "board.got_board_info", "board.searched", "log.got_log", "events.got_events",
        "settings.got_settings", "banlist.got_bans", "tracker.got_categories", "tracker.got_servers",
    ];

    public bool ShowsConsultations { get; set { if (Set(ref field, value)) Show(); } }
    private bool HasFilter => Filters.Any(filter => filter.Chosen is not null);
    internal string Search { set { if (search != value) { search = value; Show(); } } }

    /// <summary>The last ones, then the weeks, the most recent first.</summary>
    public IReadOnlyList<ActsPeriod> Periods { get; private set; }
    public ActsPeriod Period
    {
        get => period;
        set
        {
            if (value is null || !Set(ref period, value)) return;
            // Another week: what is shown is not of it.
            (all, IsTruncated) = ([], false);
            Show();
            Shelf.Expire(forgetsContent: true);
            Shelf.Shown();
        }
    }

    /// <summary>More happened that week than what is kept here.</summary>
    public bool IsTruncated { get; private set { if (field != value) { field = value; Changed(); } } }

    private string CategoryName(string category) => server.Texts.Has("ActCategory_" + category) ? server.Texts["ActCategory_" + category] : category;

    internal ActModel Model(ServerAct act) => Of(act);

    private ActModel Of(ServerAct act)
    {
        if (!names.TryGetValue(act.Kind, out var what))
        {
            var key = "Act_" + act.Kind.Replace('.', '_');
            names[act.Kind] = what = server.Texts.Has(key) ? server.Texts[key] : act.Kind;
        }
        return new(server, act, what);
    }

    private long Moment(DateTime day) => new DateTimeOffset(day, server.Clock.LocalTimeZone.GetUtcOffset(day)).ToUnixTimeMilliseconds();
    private (long From, long To)? Bounds => period.From is { } from ? (Moment(from), Moment(from.AddDays(7))) : null;

    private void Load()
    {
        coming.Clear();
        held.Clear();
        // Before the list is asked for, so that nothing falls between the two.
        if (!isWatching) { isWatching = true; server.Ask(new ActsWatchCommand(true), problem => { if (problem is not null) isWatching = false; }); }
        server.Ask(new ActsFirstCommand());
        var asked = period;
        // One day more when the clocks change: the servers count days of twenty-four hours.
        server.Ask(Bounds is { } week ? new ActsListCommand(1, week.From, (uint)Math.Ceiling((week.To - week.From) / 86_400_000.0)) : new ActsListCommand(Latest), problem => { if (problem is not null && asked == period) Shelf.Failed(problem); });
    }

    internal void Apply(ActsFirstEvent e)
    {
        var today = server.Clock.GetLocalNow().Date;
        var weeks = new List<ActsPeriod> { new(null, server.Texts["Acts_Latest"]) };
        if (e.Time is { } first)
        {
            var from = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(first), server.Clock.LocalTimeZone).Date;
            for (var week = WeekOf(today); week >= WeekOf(from) && weeks.Count <= MostWeeks; week = week.AddDays(-7)) weeks.Add(new(week, server.Texts.Format("Acts_Week", week.ToString("D", CultureInfo.CurrentCulture))));
        }
        if (weeks.SequenceEqual(Periods)) return;
        Periods = weeks;
        Changed(nameof(Periods));
    }

    private static DateTime WeekOf(DateTime day) => day.AddDays(-(((int)day.DayOfWeek - (int)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek + 7) % 7));

    internal void Apply(ActsEvent e)
    {
        // The answer about a week that is not on screen any more.
        if (e.From != Bounds?.From) return;
        coming.AddRange(e.Acts);
        if (e.More == true) return;
        IEnumerable<ServerAct> told = coming;
        if (Bounds is { } week) told = Enumerable.Reverse(coming).Where(act => act.Time >= week.From && act.Time < week.To);
        all = [.. told.Select(Of).OrderByDescending(act => act.Act.Time)];
        coming.Clear();
        // What happened meanwhile, unless it is in the list already.
        foreach (var act in held) if (!all.Take(200).Any(act.IsSame)) all.Insert(0, act);
        held.Clear();
        IsTruncated = e.Truncated == true;
        foreach (var filter in Filters) filter.Learn(all);
        Show();
        Shelf.Loaded(all.Count > 0);
    }

    internal void Apply(ActEvent e)
    {
        if (!isWatching || Bounds is { } week && (e.Act.Time < week.From || e.Act.Time >= week.To)) return;
        var act = Of(e.Act);
        if (Shelf.IsLoading) { held.Add(act); return; }
        if (!Shelf.IsLoaded) return;
        all.Insert(0, act);
        foreach (var filter in Filters) filter.Learn(act);
        if (Fits(act)) Shown.Insert(0, act);
        while (all.Count > Longest && period.From is null)
        {
            if (Shown.Count > 0 && Shown[^1] == all[^1]) Shown.RemoveAt(Shown.Count - 1);
            all.RemoveAt(all.Count - 1);
        }
        if (all.Count == 1 || Shelf.HasWay) Shelf.Loaded(true);
    }

    private bool Fits(ActModel act) => Filters.All(filter => filter.Fits(act)) && (ShowsConsultations || !Consultations.Contains(act.Act.Kind)) && (search.Length == 0 || new[] { act.Text, act.Who, act.Address }.Any(text => text.Contains(search, StringComparison.CurrentCultureIgnoreCase)));
    private void Filter() => Show();
    private void Show()
    {
        Shown.Become([.. all.Where(Fits)]);
        Shelf.Refresh();
    }

    /// <summary>Nobody looks any more: the server need not tell.</summary>
    internal void Leave()
    {
        if (!isWatching) return;
        isWatching = false;
        server.Ask(new ActsWatchCommand(false));
        Shelf.Expire();
    }

    internal void ConnectionLost()
    {
        isWatching = false;
        coming.Clear();
        held.Clear();
        Shelf.Expire();
    }
}
