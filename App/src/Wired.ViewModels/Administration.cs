using System.Globalization;
using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>In the order of the Mac client.</summary>
public enum AdministrationPart { Dashboard, Settings, Activity, Acts, Log, Accounts, Bans, Links }

/// <summary>An account or a group, in the list.</summary>
public sealed class AccountModel(ServerModel server, Account account)
{
    internal Account Account => account;
    /// <summary>Its lists are read again each time: they are compared one by one.</summary>
    internal bool IsSame(Account other) => account with { Groups = other.Groups, Privileges = other.Privileges, Known = other.Known, Limits = other.Limits } == other && (account.Limits ?? []).SequenceEqual(other.Limits ?? []) && account.Groups.SequenceEqual(other.Groups) && account.Privileges.SequenceEqual(other.Privileges);
    public string Name => account.Name;
    public bool IsGroup => account.IsGroup;
    public string Glyph => account.IsGroup ? "" : "";
    public string FullName => account.FullName;
    public string Detail => string.Join(" — ", new[]
    {
        server.Texts[account.IsGroup ? "Account_Group" : "Account_User"], account.FullName, account.MainGroup,
        account is { IsGroup: false, LastLogin: > 0 } ? server.Texts.Format("Account_LastLogin", server.ShortTime(DateTimeOffset.FromUnixTimeMilliseconds(account.LastLogin))) : "",
    }.Where(part => part.Length > 0));
    public override string ToString() => $"{Name}, {Detail}";
}

public sealed class BanModel(ServerModel server, Ban ban)
{
    internal Ban Ban => ban;
    public string Address => ban.Address;
    public string Detail => ban.Until is { } until ? server.Texts.Format("Ban_Until", DateTimeOffset.FromUnixTimeMilliseconds(until).ToLocalTime().ToString("g", CultureInfo.CurrentCulture)) : server.Texts["Ban_Endless"];
    public override string ToString() => $"{Address}, {Detail}";
}

/// <summary>Which lines of the log, by when they were written. Around: five minutes either side of a line.</summary>
public enum LogPeriod { All, LastHour, Today, Last24Hours, Last7Days, Day, Around }

public sealed class LogLineModel(ServerModel server, LogLine line)
{
    internal LogLine Line => line;
    /// <summary>In milliseconds since 1970, as the servers tell.</summary>
    internal long Moment => line.Time;
    public string Time => server.ShortTime(DateTimeOffset.FromUnixTimeMilliseconds(line.Time));
    public string Text => line.Text;
    public uint Level => line.Level;
    /// <summary>Said, not only coloured. Nothing for the ordinary ones.</summary>
    public string LevelText => HasLevel ? NameOf(server.Texts, line.Level) : "";
    internal static string NameOf(ITexts texts, uint level) => texts[level switch { 0 => "Log_Debug", 1 => "Log_Info", 2 => "Log_Warning", _ => "Log_Error" }];
    public bool HasLevel => line.Level >= 2;
    public override string ToString() => $"{Time}, {(HasLevel ? LevelText + ", " : "")}{Text}";
}

/// <summary>The settings of the server, as they are being changed. Only what changed is sent.</summary>
public sealed class SettingsDraft
{
    private readonly ServerModel server;
    private readonly SettingsEvent told;

    /// <summary>What the limits mean, and whether this server keeps to them.</summary>
    public string LimitsAbout => server.Texts[server.AppliesLimits ? "Settings_LimitsApplied" : "Limits_NotApplied"];

    internal SettingsDraft(ServerModel server, SettingsEvent told)
    {
        (this.server, this.told) = (server, told);
        (Name, Description, Banner, Registers, IsTracker) = (told.Name, told.Description, told.Banner, told.Registers, told.IsTracker);
        (Downloads, Uploads) = (told.Downloads, told.Uploads);
        // In kilobytes a second: nobody counts in bytes.
        (DownloadSpeed, UploadSpeed) = (SpeedLimit.Shown(told.DownloadSpeed), SpeedLimit.Shown(told.UploadSpeed));
        (Trackers, Categories) = (new(told.Trackers), string.Join('\n', told.Categories));
    }

    public string Name { get; set; }
    public string Description { get; set; }
    public byte[]? Banner { get; set; }
    /// <summary>At once. Zero: without limit.</summary>
    public double Downloads { get; set; }
    public double Uploads { get; set; }
    public double DownloadSpeed { get; set; }
    public double UploadSpeed { get; set; }
    public bool Registers { get; set; }
    /// <summary>Where the server makes itself known.</summary>
    public RegistrationList Trackers { get; }
    public bool IsTracker { get; set; }
    public string Categories { get; set; }

    private static string[] Lines(string text) => text.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    private static uint? Changed(double now, uint before)
    {
        // A field that was emptied holds no number.
        var number = (uint)(double.IsFinite(now) ? Math.Clamp(Math.Round(now), 0, uint.MaxValue) : 0);
        return number == before ? null : number;
    }
    private static uint? ChangedSpeed(double now, uint before) => SpeedLimit.Of(now) is var speed && speed == before ? null : speed;

    public void Save(Action<string?> then)
    {
        if (Trackers.ProblemKey is { } wrong) { then(server.Texts[wrong]); return; }
        var (trackers, categories) = (Trackers.Saved, Lines(Categories));
        server.Ask(new SettingsSaveCommand(
            Name.Trim() == told.Name ? null : Name.Trim(), Description.Trim() == told.Description ? null : Description.Trim(), ReferenceEquals(Banner, told.Banner) ? null : Banner,
            Changed(Downloads, told.Downloads), Changed(Uploads, told.Uploads), ChangedSpeed(DownloadSpeed, told.DownloadSpeed), ChangedSpeed(UploadSpeed, told.UploadSpeed),
            Registers == told.Registers ? null : Registers, trackers.SequenceEqual(told.Trackers) ? null : trackers,
            IsTracker == told.IsTracker ? null : IsTracker, categories.SequenceEqual(told.Categories) ? null : categories), problem =>
        {
            if (problem is null) server.Administration.SettingsShelf.Load();
            then(problem);
        });
    }
}

/// <summary>What those in charge see of a server. Each part is asked for when it is shown.</summary>
public sealed class AdministrationModel : Observable
{
    private const int LongestLog = 5_000;
    private readonly ServerModel server;
    private AdministrationPart part;
    private string search = "";
    private IReadOnlyList<AccountModel> accounts = [];
    private List<LogLineModel> lines = [];

    internal AdministrationModel(ServerModel server)
    {
        this.server = server;
        Shelf Asked(string emptyKey, Func<BridgeCommand> command)
        {
            Shelf shelf = null!;
            return shelf = new(server, emptyKey, () => server.Ask(command(), problem => { if (problem is not null) shelf.Failed(problem); })) { Hides = () => WhatIsHidden(shelf) };
        }
        Activity = new(server, () => { Search = ""; Tell(); });
        AccountShelf = Asked("Account_None", () => new AccountsListCommand());
        BanShelf = Asked("Ban_None", () => new BansListCommand());
        LogShelf = Asked("Log_None", () => new LogOpenCommand());
        History = new(server, () => { Search = ""; Tell(); });
        SettingsShelf = Asked("Shelf_Loading", () => new SettingsReadCommand());
        Dashboard = new(server, this);
        Links = new(server);
        Activity.Moved += () => { if (part == AdministrationPart.Dashboard) Dashboard.Compute(); };
    }

    /// <summary>The first part: how the server is doing, from what the others read.</summary>
    public DashboardModel Dashboard { get; }
    internal IReadOnlyList<LogLineModel> LogLines => lines;
    internal IReadOnlyList<AccountModel> AccountList => accounts;
    private void Follow() { if (part == AdministrationPart.Dashboard && (Dashboard.Shelf.IsLoaded || Dashboard.Shelf.IsLoading)) Dashboard.Compute(); }

    public ActivityList Activity { get; }
    /// <summary>The other servers this one shares boards with.</summary>
    public LinkedServersModel Links { get; }
    public Shelf AccountShelf { get; }
    public Shelf BanShelf { get; }
    public Shelf LogShelf { get; }
    /// <summary>What happened: the last things, or a week.</summary>
    public ActsList History { get; }
    public Shelf SettingsShelf { get; }

    private bool May(string privilege) => server.IsOnline && server.May("wired.account." + privilege);
    private bool May(AdministrationPart asked) => asked switch
    {
        AdministrationPart.Accounts => May("account.list_accounts"), AdministrationPart.Activity => May("user.get_users"), AdministrationPart.Bans => May("banlist.get_bans"), AdministrationPart.Log => May("log.view_log"),
        AdministrationPart.Acts => May("events.view_events"), AdministrationPart.Dashboard => Dashboard.IsAllowed, AdministrationPart.Links => Links.IsAllowed, _ => May("settings.get_settings"),
    };
    public IReadOnlyList<AdministrationPart> Parts => [.. Enum.GetValues<AdministrationPart>().Where(May)];
    /// <summary>For the others, this section does not exist.</summary>
    public bool IsAllowed => Parts.Count > 0;

    public AdministrationPart Part
    {
        get => part;
        set
        {
            if (part == value) return;
            // The lines of the log come as long as someone looks at them.
            // Both read the log: from one to the other, it stays open.
            static bool ReadsLog(AdministrationPart one) => one is AdministrationPart.Log or AdministrationPart.Dashboard;
            if (ReadsLog(part) && !ReadsLog(value) && (LogShelf.IsLoaded || LogShelf.IsLoading)) { server.Ask(new LogCloseCommand()); LogShelf.Expire(); }
            if (part == AdministrationPart.Dashboard) Dashboard.Shelf.Expire();
            if (part == AdministrationPart.Acts) History.Leave();
            part = value;
            Tell();
            Look();
        }
    }

    public Shelf Shelf => part switch { AdministrationPart.Dashboard => Dashboard.Shelf, AdministrationPart.Accounts => AccountShelf, AdministrationPart.Activity => Activity.Shelf, AdministrationPart.Bans => BanShelf, AdministrationPart.Log => LogShelf, AdministrationPart.Acts => History.Shelf, AdministrationPart.Links => Links.Shelf, _ => SettingsShelf };

    internal void Look()
    {
        if (!May(part) && Parts is [var first, ..]) part = first;
        if (May(part)) Shelf.Shown();
        Tell();
    }

    // Changed in place, as the lines come or as someone else changes an account: neither what one reads nor what is chosen moves.
    public LongList<AccountModel> Accounts { get; } = [];
    public IReadOnlyList<BanModel> Bans { get; private set; } = [];
    public LongList<LogLineModel> Log { get; } = [];
    public LongList<ActModel> Acts => History.Shown;

    /// <summary>Null: accounts and groups.</summary>
    public bool? OnlyGroups { get; set { if (Set(ref field, value)) Sift(); } }
    /// <summary>Null: all. The least serious level shown, in the numbers of the servers, from 0, for who looks for a fault, to 3, an error.</summary>
    public uint? OnlyLevel { get; set { if (Set(ref field, value)) Sift(); } }
    public string LevelName(uint level) => LogLineModel.NameOf(server.Texts, level);
    /// <summary>What a level chosen in the filter keeps: that one and the more serious.</summary>
    public string FromLevelName(uint level) => server.Texts[$"Log_From_{Math.Min(level, 3)}"];

    public LogPeriod LogPeriod { get; set { if (Set(ref field, value)) Sift(); } }
    /// <summary>The day shown when the period is a day, in days of this computer.</summary>
    public DateTime LogDay { get; set { if (Set(ref field, value.Date) && LogPeriod == LogPeriod.Day) Sift(); } } = DateTime.Today;
    private long around;
    public string PeriodName(LogPeriod period) => server.Texts[$"LogPeriod_{period}"];

    /// <summary>What led to a line, and what followed: every level, five minutes either side.</summary>
    public void ShowAround(LogLineModel line)
    {
        around = line.Moment;
        OnlyLevel = null;
        Search = "";
        LogPeriod = LogPeriod.Around;
        Sift();
        Tell();
    }

    private void Sift()
    {
        Accounts.Become([.. accounts.Where(account => (OnlyGroups is not { } groups || account.IsGroup == groups) && (search.Length == 0 || Fits(account.Name) || Fits(account.FullName)))]);
        Log.Become([.. lines.Where(Fits)]);
        foreach (var one in new[] { AccountShelf, LogShelf }) one.Refresh();
    }
    private bool Fits(LogLineModel line) => (OnlyLevel is not { } level || Math.Min(line.Level, 3) >= level) && IsInPeriod(line.Moment) && (search.Length == 0 || Fits(line.Text));

    private bool IsInPeriod(long moment)
    {
        if (LogPeriod == LogPeriod.All) return true;
        if (LogPeriod == LogPeriod.Around) return Math.Abs(moment - around) <= 300_000;
        var now = server.Clock.GetUtcNow();
        var zone = server.Clock.LocalTimeZone;
        long Start(DateTime day) => new DateTimeOffset(day, zone.GetUtcOffset(day)).ToUnixTimeMilliseconds();
        var (from, to) = LogPeriod switch
        {
            LogPeriod.LastHour => (now.AddHours(-1).ToUnixTimeMilliseconds(), long.MaxValue),
            LogPeriod.Last24Hours => (now.AddDays(-1).ToUnixTimeMilliseconds(), long.MaxValue),
            LogPeriod.Last7Days => (now.AddDays(-7).ToUnixTimeMilliseconds(), long.MaxValue),
            LogPeriod.Today => (Start(TimeZoneInfo.ConvertTime(now, zone).Date), long.MaxValue),
            _ => (Start(LogDay), Start(LogDay.AddDays(1))),
        };
        return moment >= from && moment < to;
    }

    public SettingsDraft? Settings { get; private set; }
    public bool HasSettings => Settings is not null;

    /// <summary>Some are there, and none fits what is looked for.</summary>
    private Hiding? WhatIsHidden(Shelf asked)
    {
        var (shown, all) = asked == AccountShelf ? (Accounts.Count, accounts.Count) : asked == LogShelf ? (Log.Count, lines.Count) : (0, 0);
        if (shown > 0 || all == 0) return null;
        var isWord = search.Length > 0 && (asked == AccountShelf ? OnlyGroups is null : OnlyLevel is null && LogPeriod == LogPeriod.All);
        return new(isWord ? server.Texts.Format("Filter_Hides", search, all) : server.Texts.Format("Acts_Hidden", all), server.Texts["Filter_ShowAll"], () => { (OnlyGroups, OnlyLevel, LogPeriod, Search) = (null, null, LogPeriod.All, ""); Tell(); });
    }

    private bool Fits(string text) => text.Contains(search, StringComparison.CurrentCultureIgnoreCase);
    public string Search { get => search; set { if (Set(ref search, value.Trim())) { Activity.Search = History.Search = search; Sift(); Tell(); } } }

    // Accounts

    public bool CanCreateUser => May("account.create_users");
    public bool CanCreateGroup => May("account.create_groups");
    public bool CanEdit(AccountModel account) => May("account.read_accounts") && May(account.IsGroup ? "account.edit_groups" : "account.edit_users");
    /// <summary>Not the one that is used now, nor the visitors', which the servers need.</summary>
    public bool CanDelete(AccountModel account) => May(account.IsGroup ? "account.delete_groups" : "account.delete_users") && account.IsGroup | account.Name != server.UsedLogin && account.Name is not "guest" and not "admin";

    private IReadOnlyList<string> GroupNames => ["", .. accounts.Where(account => account.IsGroup).Select(account => account.Name)];

    public void Edit(AccountModel account, Action<AccountDraft?, string?> then) =>
        Read(account.Name, account.IsGroup, (found, problem) => then(found is null ? null : new(server, found, isNew: false, GroupNames), problem));

    /// <summary>What a group gives to those who are in it.</summary>
    internal void ReadGroup(string name, Action<Account?> then) => Read(name, true, (found, _) => then(found));

    /// <summary>One that may do what a visitor may: it is easier to add rights than to notice one too many.</summary>
    public void Create(bool isGroup, Action<AccountDraft?, string?> then) => Read("guest", false, (guest, problem) =>
        then(guest is null ? null : new(server, new("", isGroup, "", "", "", [], 0, 0, 0, 0, "", 0, 0, 0, 0, isGroup ? [] : guest.Privileges, guest.Known), isNew: true, GroupNames), problem));

    /// <summary>A new one made like another: its groups and its permissions, not its name nor its password.</summary>
    public void CreateLike(AccountModel model, Action<AccountDraft?, string?> then) => Read(model.Name, model.IsGroup, (found, problem) =>
        then(found is null ? null : new(server, found with { Name = "", FullName = "", Comment = "", LastLogin = 0, Downloads = 0, Uploads = 0, Downloaded = 0, Uploaded = 0 }, isNew: true, GroupNames), problem));

    private readonly Queue<(string Name, bool IsGroup, Action<Account?, string?> Then)> toRead = [];
    private bool isReading;
    private Account? answer;

    /// <summary>One after the other: an answer does not say to which question.</summary>
    private void Read(string name, bool isGroup, Action<Account?, string?> then)
    {
        toRead.Enqueue((name, isGroup, then));
        ReadNext();
    }

    private void ReadNext()
    {
        if (isReading || !toRead.TryDequeue(out var next)) return;
        (isReading, answer) = (true, null);
        server.Ask(new AccountReadCommand(next.Name, next.IsGroup), problem =>
        {
            isReading = false;
            next.Then(problem is null ? answer : null, problem ?? (answer is null ? server.Reason("invalid_answer") : null));
            ReadNext();
        });
    }

    public void Delete(AccountModel account, Action<string?> then) => server.Ask(new AccountDeleteCommand(account.Name, account.IsGroup), problem =>
    {
        if (problem is null) AccountShelf.Load();
        then(problem);
    });

    // Bans

    public bool CanAddBan => May("banlist.add_bans");
    public bool CanRemoveBan => May("banlist.delete_bans");
    public void AddBan(string address, BanEnd end, Action<string?> then)
    {
        if (end.Problem(server.Clock) is { } problem) then(server.Texts[problem]); else ChangeBan(new BanAddCommand(address.Trim(), end.Time(server.Clock)), then);
    }
    public void RemoveBan(BanModel ban, Action<string?> then) => ChangeBan(new BanRemoveCommand(ban.Ban.Address, ban.Ban.Until), then);
    private void ChangeBan(BridgeCommand command, Action<string?> then) => server.Ask(command, problem =>
    {
        if (problem is null) BanShelf.Load();
        then(problem);
    });

    public bool CanSaveSettings => May("settings.set_settings");

    // What the bridge tells

    private bool isWatchingAccounts, isReadingAgain;

    internal void Apply(AccountsEvent e)
    {
        var former = accounts.ToDictionary(account => (account.IsGroup, account.Name));
        // One that did not change stays the same line.
        accounts = [.. e.Users.Concat(e.Groups).DistinctBy(account => (account.IsGroup, account.Name)).Select(account => former.GetValueOrDefault((account.IsGroup, account.Name)) is { } known && known.IsSame(account) ? known : new AccountModel(server, account))
            .OrderBy(account => account.IsGroup).ThenBy(account => account.Name, StringComparer.CurrentCultureIgnoreCase)];
        if (!isWatchingAccounts) { isWatchingAccounts = true; server.Ask(new AccountsWatchCommand(true)); }
        AccountShelf.Loaded(accounts.Count > 0);
        Sift();
        Follow();
        Tell();
    }

    /// <summary>Someone in charge, here or elsewhere, changed an account: read again if one looks, and once for several.</summary>
    internal void AccountsChanged()
    {
        if (part != AdministrationPart.Accounts || !server.IsWatchingAdministration) { AccountShelf.Expire(); return; }
        if (isReadingAgain) return;
        isReadingAgain = true;
        server.Thread.PostAfter(TimeSpan.FromMilliseconds(500), () =>
        {
            isReadingAgain = false;
            if (server.IsOnline) AccountShelf.Load();
        });
    }

    internal void Apply(AccountEvent e)
    {
        if (isReading) answer = e.Account;
    }

    internal void Apply(BansEvent e)
    {
        Bans = [.. e.Bans.Select(ban => new BanModel(server, ban)).OrderBy(ban => ban.Address, StringComparer.Ordinal)];
        BanShelf.Loaded(Bans.Count > 0);
        Follow();
        Tell();
    }

    internal void Apply(LogEvent e)
    {
        if (part is not AdministrationPart.Log and not AdministrationPart.Dashboard && !e.First) return;
        // The last on top: what just happened is what one looks for.
        if (e.First)
        {
            lines = [.. e.Lines.Select(line => new LogLineModel(server, line)).Reverse()];
            Log.Become([.. lines.Where(Fits)]);
        }
        else foreach (var line in e.Lines.Select(line => new LogLineModel(server, line)))
        {
            lines.Insert(0, line);
            if (Fits(line)) Log.Insert(0, line);
            if (lines.Count <= LongestLog) continue;
            if (Log.Count > 0 && Log[^1] == lines[^1]) Log.RemoveAt(Log.Count - 1);
            lines.RemoveAt(lines.Count - 1);
        }
        LogShelf.Loaded(lines.Count > 0);
        if (e.First) { Follow(); Tell(); }
    }

    internal void Apply(SettingsEvent e)
    {
        Settings = new(server, e);
        SettingsShelf.Loaded(true);
        Tell();
    }

    internal void ConnectionLost()
    {
        // What was asked is answered by the bridge; what waited is not even asked.
        var waiting = toRead.ToList();
        toRead.Clear();
        isReading = false;
        foreach (var (_, _, then) in waiting) then(null, server.Reason("not_connected"));
        isWatchingAccounts = false;
        Activity.ConnectionLost();
        History.ConnectionLost();
        Dashboard.ConnectionLost();
        Links.ConnectionLost();
        foreach (var shelf in new[] { AccountShelf, BanShelf, LogShelf, SettingsShelf }) shelf.Expire();
        Refresh();
    }

    internal void Refresh() { Tell(); Links.Refresh(); }

    private void Tell()
    {
        foreach (var name in new[] { nameof(Parts), nameof(IsAllowed), nameof(Part), nameof(Shelf), nameof(Bans), nameof(OnlyGroups), nameof(OnlyLevel), nameof(LogPeriod), nameof(Settings), nameof(HasSettings),
                                     nameof(CanCreateUser), nameof(CanCreateGroup), nameof(CanAddBan), nameof(CanRemoveBan), nameof(CanSaveSettings) }) Changed(name);
    }
}
