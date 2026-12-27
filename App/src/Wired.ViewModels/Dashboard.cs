using System.Globalization;
using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>How much one thing to look at matters: the most serious first.</summary>
public enum Concern { Fine, Note, Warning, Security }

/// <summary>One thing the administrator may want to look at, and where to go to do something about it.</summary>
public sealed record ConcernModel(string Key, Concern Level, string Text, AdministrationPart? Part, string? Address)
{
    public bool IsSecurity => Level == Concern.Security;
    public bool IsWarning => Level == Concern.Warning;
    public bool IsNote => Level == Concern.Note;
    public bool IsFine => Level == Concern.Fine;
}

/// <summary>One day of the chart, with the height of its bars out of the tallest.</summary>
public sealed record DayModel(DateTime Day, int Logins, int Failures, string Label, double LoginsHeight, double FailuresHeight)
{
    public string AccessibleName => $"{Label}: {Logins}, {Failures}";
}

public sealed record FactModel(string Label, string Value);

/// <summary>A figure at the top, with what is under it, and the part that tells more.</summary>
public sealed record TileModel(string Title, string Value, string Detail, AdministrationPart? Part)
{
    public bool CanOpen => Part is not null;
    public string AccessibleName => $"{Title}: {Value}, {Detail}";
}

/// <summary>What the dashboard shows, computed from what the servers answered: apart from the model, to be tested.</summary>
public sealed class DashboardSummary
{
    /// <summary>From this many failed logins from one address in a day, it is offered to be banned.</summary>
    public const int Repeated = 5;
    public IReadOnlyList<(DateTime Day, int Logins, int Failures)> Days { get; private set; } = [];
    public int FailuresLastDay { get; private set; }
    public IReadOnlyList<(string Address, int Count)> FailingAddresses { get; private set; } = [];
    public int LogErrorsLastDay { get; private set; }
    /// <summary>Wrong passwords that servers before beta 30 turned away during the key exchange: written in the log, with the login and no address.</summary>
    public IReadOnlyList<(string Login, int Count)> WrongPasswordsLastDay { get; private set; } = [];
    public IReadOnlyList<ServerAct> Recent { get; private set; } = [];
    public int AccountsSeen { get; private set; }
    public (string Login, int Count)? MostOften { get; private set; }
    public (string Login, ulong Bytes)? MostUploaded { get; private set; }
    public (string Login, ulong Bytes)? MostDownloaded { get; private set; }
    public ulong Uploaded { get; private set; }
    public ulong Downloaded { get; private set; }
    public bool HasGuest { get; private set; }
    public int BansEndingSoon { get; private set; }

    /// <summary>The acts of the last seven days, in any order.</summary>
    public void Read(IEnumerable<ServerAct> acts, DateTimeOffset now, TimeZoneInfo zone)
    {
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        var dayAgo = now.AddDays(-1).ToUnixTimeMilliseconds();
        var (logins, failures, addresses, byAccount) = (new Dictionary<DateTime, int>(), new Dictionary<DateTime, int>(), new Dictionary<string, int>(), new Dictionary<string, int>());
        var (uploads, downloads) = (new Dictionary<string, ulong>(), new Dictionary<string, ulong>());
        FailuresLastDay = 0;
        var list = acts.ToList();
        foreach (var act in list)
        {
            var day = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(act.Time), zone).Date;
            switch (act.Kind)
            {
                case "user.logged_in":
                    logins[day] = logins.GetValueOrDefault(day) + 1;
                    if (act.Login.Length > 0) byAccount[act.Login] = byAccount.GetValueOrDefault(act.Login) + 1;
                    break;
                // The bytes sent, whole or until stopped, are the second parameter.
                case "transfer.completed_file_upload" or "transfer.stopped_file_upload":
                    uploads[act.Login] = uploads.GetValueOrDefault(act.Login) + Bytes(act);
                    break;
                case "transfer.completed_file_download" or "transfer.stopped_file_download":
                    downloads[act.Login] = downloads.GetValueOrDefault(act.Login) + Bytes(act);
                    break;
                case "user.login_failed":
                    failures[day] = failures.GetValueOrDefault(day) + 1;
                    if (act.Time < dayAgo) break;
                    FailuresLastDay++;
                    if (act.Address.Length > 0) addresses[act.Address] = addresses.GetValueOrDefault(act.Address) + 1;
                    break;
            }
        }
        Days = [.. Enumerable.Range(0, 7).Reverse().Select(back => today.AddDays(-back)).Select(day => (day, logins.GetValueOrDefault(day), failures.GetValueOrDefault(day)))];
        AccountsSeen = byAccount.Count;
        MostOften = byAccount.Count == 0 ? null : byAccount.OrderByDescending(one => one.Value).ThenBy(one => one.Key, StringComparer.Ordinal).Select(one => (one.Key, one.Value)).First();
        static (string, ulong)? Most(Dictionary<string, ulong> of) => of.Where(one => one.Value > 0).OrderByDescending(one => one.Value).ThenBy(one => one.Key, StringComparer.Ordinal).Select(one => ((string, ulong)?)(one.Key, one.Value)).FirstOrDefault();
        (MostUploaded, MostDownloaded) = (Most(uploads), Most(downloads));
        Uploaded = uploads.Values.Aggregate(0ul, (sum, one) => sum + one);
        Downloaded = downloads.Values.Aggregate(0ul, (sum, one) => sum + one);
        FailingAddresses = [.. addresses.Where(one => one.Value >= Repeated).OrderByDescending(one => one.Value).ThenBy(one => one.Key, StringComparer.Ordinal).Select(one => (one.Key, one.Value))];
        Recent = [.. list.Where(act => !ActsList.Consultations.Contains(act.Kind)).OrderByDescending(act => act.Time).Take(6)];
    }

    private static ulong Bytes(ServerAct act) => act.Parameters.Count >= 2 && ulong.TryParse(act.Parameters[1], NumberStyles.None, CultureInfo.InvariantCulture, out var bytes) ? bytes : 0;

    public void Read(IEnumerable<LogLine> log, DateTimeOffset now)
    {
        var dayAgo = now.AddDays(-1).ToUnixTimeMilliseconds();
        var wrong = new Dictionary<string, int>();
        LogErrorsLastDay = 0;
        foreach (var line in log.Where(line => line.Time >= dayAgo && line.Level >= 3))
        {
            if (WrongPasswordOf(line.Text) is { } login) wrong[login] = wrong.GetValueOrDefault(login) + 1; else LogErrorsLastDay++;
        }
        WrongPasswordsLastDay = [.. wrong.OrderByDescending(one => one.Value).ThenBy(one => one.Key, StringComparer.Ordinal).Select(one => (one.Key, one.Value))];
    }

    /// <summary>"Password mismatch for 'root' during key exchange…", as servers before beta 30 write it.</summary>
    internal static string? WrongPasswordOf(string text)
    {
        const string Before = "Password mismatch for '", After = "' during key exchange";
        var start = text.IndexOf(Before, StringComparison.Ordinal);
        if (start < 0) return null;
        start += Before.Length;
        var end = text.IndexOf(After, start, StringComparison.Ordinal);
        return end < 0 ? null : text[start..end];
    }

    public void Read(IEnumerable<Account> accounts) => HasGuest = accounts.Any(account => !account.IsGroup && account.Name == "guest");

    public void Read(IEnumerable<Ban> bans, DateTimeOffset now)
    {
        var (from, to) = (now.ToUnixTimeMilliseconds(), now.AddDays(1).ToUnixTimeMilliseconds());
        BansEndingSoon = bans.Count(ban => ban.Until is { } end && end > from && end < to);
    }

    /// <summary>The most serious first; a line saying all is well when nothing is worth a warning.</summary>
    public IReadOnlyList<ConcernModel> Concerns(ITexts texts, bool readActs, bool readLog)
    {
        var found = new List<ConcernModel>();
        foreach (var (address, count) in FailingAddresses.Take(3)) found.Add(new($"failures-{address}", Concern.Security, texts.Format("Dashboard_FailuresFrom", count, address), AdministrationPart.Acts, address));
        // Servers from beta 30 record these as failed logins, with the address: the log is read only for older ones.
        var wrong = WrongPasswordsLastDay.Sum(one => one.Count);
        if (FailuresLastDay == 0 && wrong >= Repeated) found.Add(new("wrong-passwords", Concern.Security, texts.Format("Dashboard_WrongPasswords", wrong, string.Join(", ", WrongPasswordsLastDay.Take(3).Select(one => one.Login))), AdministrationPart.Log, null));
        if (FailingAddresses.Count == 0 && FailuresLastDay >= Repeated) found.Add(new("failures", Concern.Warning, texts.Format("Dashboard_Failures", FailuresLastDay), AdministrationPart.Acts, null));
        if (LogErrorsLastDay > 0) found.Add(new("log-errors", Concern.Warning, texts.Format("Dashboard_LogErrors", LogErrorsLastDay), AdministrationPart.Log, null));
        if (HasGuest) found.Add(new("guest", Concern.Note, texts["Dashboard_Guest"], AdministrationPart.Accounts, null));
        if (BansEndingSoon > 0) found.Add(new("bans", Concern.Note, texts.Format("Dashboard_BansEnding", BansEndingSoon), AdministrationPart.Bans, null));
        if (!found.Any(one => one.Level >= Concern.Warning))
        {
            string[] checkedOnes = [.. new[] { readActs ? texts["Dashboard_NoFailures"] : "", readLog ? texts["Dashboard_NoErrors"] : "" }.Where(one => one.Length > 0)];
            if (checkedOnes.Length > 0) found.Add(new("fine", Concern.Fine, string.Join(" · ", checkedOnes), null, null));
        }
        return [.. found.OrderByDescending(one => one.Level)];
    }
}

/// <summary>
/// The first part of the administration: how the server is doing, and what to look at. Each figure is asked for
/// only with the permission that gives it; nothing is asked that the other parts do not ask already.
/// </summary>
public sealed class DashboardModel : Observable
{
    private readonly ServerModel server;
    private readonly AdministrationModel administration;
    private long? asked;
    private readonly List<ServerAct> coming = [];
    private bool readActs;

    internal DashboardModel(ServerModel server, AdministrationModel administration)
    {
        (this.server, this.administration) = (server, administration);
        Shelf = new(server, "Shelf_Loading", Load);
    }

    public Shelf Shelf { get; }
    public DashboardSummary Summary { get; private set; } = new();
    private bool May(string privilege) => server.IsOnline && server.May("wired.account." + privilege);
    public bool MayActivity => May("user.get_users");
    public bool MayActs => May("events.view_events");
    public bool MayLog => May("log.view_log");
    public bool MayAccounts => May("account.list_accounts");
    public bool MayBans => May("banlist.get_bans");
    /// <summary>A dashboard needs at least one of its sources.</summary>
    internal bool IsAllowed => MayActivity || MayActs || MayLog || MayAccounts || MayBans;

    public string ServerLine => string.Join(" · ", new[] { server.Version, server.SystemText, server.UpText }.Where(part => part.Length > 0));
    public string Updated { get; private set; } = "";

    private void Load()
    {
        if (MayActivity) administration.Activity.Shelf.Shown();
        if (MayAccounts) administration.AccountShelf.Load();
        if (MayBans) administration.BanShelf.Load();
        if (MayLog) administration.LogShelf.Load();
        if (MayActs)
        {
            // From the start of the day six days ago: seven days, today included.
            var zone = server.Clock.LocalTimeZone;
            var first = TimeZoneInfo.ConvertTime(server.Clock.GetUtcNow(), zone).Date.AddDays(-6);
            asked = new DateTimeOffset(first, zone.GetUtcOffset(first)).ToUnixTimeMilliseconds();
            coming.Clear();
            server.Ask(new ActsListCommand(1, asked, 8), problem => { if (problem is not null) { asked = null; readActs = false; Compute(); } });
        }
        Compute();
    }

    /// <summary>The answer to the week asked here, and not to the one shown in the history.</summary>
    internal bool Takes(ActsEvent e)
    {
        if (asked is null || e.From != asked) return false;
        coming.AddRange(e.Acts);
        if (e.More == true) return true;
        Summary.Read(coming, server.Clock.GetUtcNow(), server.Clock.LocalTimeZone);
        (asked, readActs) = (null, true);
        Compute();
        return true;
    }

    /// <summary>Something it is made from changed.</summary>
    internal void Compute()
    {
        var now = server.Clock.GetUtcNow();
        Summary.Read(administration.LogLines.Select(line => line.Line), now);
        Summary.Read(administration.AccountList.Select(account => account.Account));
        Summary.Read(administration.Bans.Select(ban => ban.Ban), now);
        Updated = server.Texts.Format("Dashboard_Updated", server.ShortTime(now));
        Shelf.Loaded(true, isOver: asked is null);
        foreach (var name in new[] { nameof(Tiles), nameof(Concerns), nameof(Days), nameof(Recent), nameof(Week), nameof(Connected), nameof(More), nameof(ServerLine), nameof(Updated), nameof(NotChecked), nameof(HasNotChecked) }) Changed(name);
    }

    // What is shown

    private IReadOnlyCollection<ActivityModel> People => administration.Activity.All;

    public IReadOnlyList<TileModel> Tiles
    {
        get
        {
            var texts = server.Texts;
            var people = People;
            var (downloads, uploads) = (people.Where(one => one is { HasTransfer: true, IsUpload: false }).ToList(), people.Where(one => one.IsUpload).ToList());
            string Speed(IEnumerable<ActivityModel> of) => ServerModel.SizeText(of.Aggregate(0ul, (sum, one) => sum + one.Speed));
            var idle = people.Count(one => one.Person.IsIdle);
            var accounts = administration.AccountList;
            return
            [
                new(texts["Dashboard_Connected"], MayActivity ? $"{people.Count}" : "—",
                    MayActivity ? idle > 0 ? texts.Format("Dashboard_Idle", idle) : texts["Dashboard_AllActive"] : texts["Dashboard_NotAllowed"], MayActivity ? AdministrationPart.Activity : null),
                new(texts["Dashboard_Transfers"], MayActivity ? $"{downloads.Count + uploads.Count}" : "—",
                    MayActivity ? downloads.Count + uploads.Count == 0 ? texts["Dashboard_NoTransfer"] : $"↓ {downloads.Count} · {Speed(downloads)}/s   ↑ {uploads.Count} · {Speed(uploads)}/s" : texts["Dashboard_NotAllowed"], MayActivity ? AdministrationPart.Activity : null),
                new(texts["Dashboard_Files"], server.FilesCount is { } count ? count.ToString("N0", CultureInfo.CurrentCulture) : "—", server.FilesSize is { } size ? ServerModel.SizeText(size) : "", null),
                new(texts["Dashboard_Accounts"], MayAccounts ? $"{accounts.Count(account => !account.IsGroup)}" : "—",
                    MayAccounts ? texts.Format("Dashboard_Groups", accounts.Count(account => account.IsGroup)) : texts["Dashboard_NotAllowed"], MayAccounts ? AdministrationPart.Accounts : null),
            ];
        }
    }

    public IReadOnlyList<ConcernModel> Concerns => Summary.Concerns(server.Texts, readActs, MayLog && administration.LogShelf.IsLoaded);
    public string NotChecked => string.Join(", ", new[] { MayActs ? "" : server.Texts["Dashboard_NeedsActs"], MayLog ? "" : server.Texts["Dashboard_NeedsLog"] }.Where(one => one.Length > 0)) is { Length: > 0 } missing ? server.Texts.Format("Dashboard_NotChecked", missing) : "";
    public bool HasNotChecked => NotChecked.Length > 0;

    public IReadOnlyList<DayModel> Days
    {
        get
        {
            var tallest = Math.Max(1, Summary.Days.Select(day => Math.Max(day.Logins, day.Failures)).DefaultIfEmpty(0).Max());
            return [.. Summary.Days.Select(day => new DayModel(day.Day, day.Logins, day.Failures, day.Day.ToString("ddd d", CultureInfo.CurrentCulture), 4 + 116.0 * day.Logins / tallest, 4 + 116.0 * day.Failures / tallest))];
        }
    }

    public IReadOnlyList<ActModel> Recent => [.. Summary.Recent.Select(act => administration.History.Model(act))];

    public IReadOnlyList<ActivityModel> Connected => [.. People.OrderBy(one => one.Id).Take(8)];
    public string More => People.Count > 8 ? server.Texts.Format("Dashboard_More", People.Count - 8) : "";

    public IReadOnlyList<FactModel> Week
    {
        get
        {
            var texts = server.Texts;
            var summary = Summary;
            var users = administration.AccountList.Count(account => !account.IsGroup);
            List<FactModel> facts =
            [
                new(texts["Dashboard_Seen"], MayAccounts && users > 0 ? texts.Format("Dashboard_SeenOf", summary.AccountsSeen, users) : $"{summary.AccountsSeen}"),
                new(texts["Dashboard_MostOften"], summary.MostOften is var (login, count) ? $"{login} · {count}×" : "—"),
                new(texts["Dashboard_MostUploaded"], summary.MostUploaded is var (up, upBytes) ? $"{up} · {ServerModel.SizeText(upBytes)}" : "—"),
                new(texts["Dashboard_MostDownloaded"], summary.MostDownloaded is var (down, downBytes) ? $"{down} · {ServerModel.SizeText(downBytes)}" : "—"),
                new(texts["Dashboard_SentReceived"], $"↑ {ServerModel.SizeText(summary.Uploaded)}   ↓ {ServerModel.SizeText(summary.Downloaded)}"),
            ];
            if (MayBans && administration.BanShelf.IsLoaded) facts.Add(new(texts["Dashboard_Bans"], $"{administration.Bans.Count}"));
            return facts;
        }
    }

    internal void ConnectionLost()
    {
        (asked, readActs) = (null, false);
        coming.Clear();
        Shelf.Expire();
    }
}
