using Wired.Bridge;
using Wired.ViewModels;

namespace Wired.Tests;

/// <summary>The first part of the administration: what it reads, and what it makes of it.</summary>
internal sealed class DashboardTests
{
    private static readonly string[] Rights = ["wired.account.account.list_accounts", "wired.account.log.view_log", "wired.account.events.view_events", "wired.account.banlist.get_bans", "wired.account.user.get_users"];
    private static Account Account(string name, bool isGroup = false) => new(name, isGroup, "", "", "", [], 0, 0, 0, 0, "", 0, 0, 0, 0, [], []);
    private static ServerAct Act(long time, string kind, string login = "zoe", string address = "192.0.2.1", params string[] parameters) => new(time, kind, login, login, address, parameters);

    public void TheSummaryCountsTheWeek()
    {
        var zone = TimeZoneInfo.Utc;
        var now = new DateTimeOffset(2026, 12, 27, 15, 0, 0, TimeSpan.Zero);
        long At(double hoursAgo) => now.AddHours(-hoursAgo).ToUnixTimeMilliseconds();
        var summary = new DashboardSummary();
        List<ServerAct> acts =
        [
            Act(At(1), "user.logged_in"), Act(At(2), "user.logged_in"), Act(At(30), "user.logged_in", "bob"),
            Act(At(3), "transfer.completed_file_upload", "bob", parameters: ["/a", "3000"]), Act(At(4), "transfer.stopped_file_download", "zoe", parameters: ["/b", "500"]),
            Act(At(5), "file.listed_directory"),
            .. Enumerable.Range(0, 6).Select(at => Act(At(6 + at), "user.login_failed", "root", "203.0.113.9")),
            Act(At(50), "user.login_failed", "root", "203.0.113.9"),
        ];
        summary.Read(acts, now, zone);
        Check.Same(7, summary.Days.Count);
        Check.That(summary.Days[^1] is { Logins: 2, Failures: 6 } && summary.Days[^2] is { Logins: 1, Failures: 0 } && summary.Days[^3].Failures == 1, "by day, today last");
        Check.That(summary.FailuresLastDay == 6 && summary.FailingAddresses.Single() == ("203.0.113.9", 6), "the older failure is not of the last day");
        Check.That(summary.AccountsSeen == 2 && summary.MostOften == ("zoe", 2));
        Check.That(summary.MostUploaded == ("bob", 3000ul) && summary.MostDownloaded == ("zoe", 500ul) && summary.Uploaded == 3000 && summary.Downloaded == 500);
        Check.That(summary.Recent.All(act => act.Kind != "file.listed_directory") && summary.Recent.Count == 6, "the consultations are left out");

        summary.Read([new LogLine(At(1), 3, "Cannot save the index"), new LogLine(At(2), 2, "slow"), new LogLine(At(40), 3, "old")], now);
        summary.Read([Account("guest"), Account("admin")]);
        summary.Read([new Ban("198.51.100.1", At(-2)), new Ban("198.51.100.2", At(-30)), new Ban("198.51.100.3")], now);
        var texts = new KeyTexts();
        Check.Same("failures-203.0.113.9 log-errors guest bans", string.Join(' ', summary.Concerns(texts, true, true).Select(one => one.Key)));
        Check.Same(AdministrationPart.Acts, summary.Concerns(texts, true, true)[0].Part);
        Check.Same("203.0.113.9", summary.Concerns(texts, true, true)[0].Address);
    }

    public void WrongPasswordsInTheLogOfAnOlderServer()
    {
        var now = new DateTimeOffset(2026, 12, 27, 15, 0, 0, TimeSpan.Zero);
        var summary = new DashboardSummary();
        Check.Same("root", DashboardSummary.WrongPasswordOf("Password mismatch for 'root' during key exchange, ECDSA validation failed"));
        summary.Read([.. Enumerable.Range(0, 5).Select(at => new LogLine(now.AddMinutes(-at).ToUnixTimeMilliseconds(), 3, "Password mismatch for 'root' during key exchange"))], now);
        summary.Read([], now, TimeZoneInfo.Utc);
        var texts = new KeyTexts();
        Check.That(summary.LogErrorsLastDay == 0, "not counted as errors");
        Check.Same("wrong-passwords", summary.Concerns(texts, true, true)[0].Key);
        // All is well, and said so.
        var calm = new DashboardSummary();
        calm.Read([], now, TimeZoneInfo.Utc);
        Check.That(calm.Concerns(texts, true, false) is [{ Level: Concern.Fine }]);
        Check.That(calm.Concerns(texts, false, false).Count == 0, "nothing was checked");
    }

    public void ItIsFirstAndReadsWhatTheOthersRead()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Tell(new PrivilegesEvent(Rights));
        var model = stage.Server.Administration;
        Check.Same(AdministrationPart.Dashboard, model.Parts[0]);
        stage.Server.Section = Section.Administration;
        Check.Same(AdministrationPart.Dashboard, model.Part);
        var week = stage.Sent<ActsListCommand>();
        Check.That(week is { Count: 1, Days: 8, From: not null } && stage.Count<LogOpenCommand>() == 1 && stage.Count<AccountsListCommand>() == 1 && stage.Count<BansListCommand>() == 1 && stage.Count<ActivityReadCommand>() == 1);
        var now = stage.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        stage.Tell(new ActsEvent([Act(now - 60_000, "user.logged_in")], week.From));
        Check.That(model.Acts.Count == 0, "the answer goes to the dashboard, not to the history");
        stage.Tell(new AccountsEvent([Account("guest"), Account("zoe")], [Account("amis", true)]));
        stage.Tell(new ActivityEvent([new(new(3, "Zoé", "", true, 0), 5)]));
        var dashboard = model.Dashboard;
        Check.Same("1 0 3 2", string.Join(' ', dashboard.Tiles.Select(tile => tile.Value)));
        Check.Same("Dashboard_Idle(1)", dashboard.Tiles[0].Detail);
        Check.That(dashboard.Concerns.Any(one => one.Key == "guest") && dashboard.Week[0].Value == "Dashboard_SeenOf(1,2)");
        Check.Same(1, dashboard.Days[^1].Logins);
        // The log stays open on the way to it, and is closed when neither looks.
        model.Part = AdministrationPart.Log;
        Check.That(stage.Count<LogCloseCommand>() == 0 && stage.Count<LogOpenCommand>() == 1);
        model.Part = AdministrationPart.Bans;
        Check.Same(1, stage.Count<LogCloseCommand>());
    }

    public void WithoutItsSourcesItIsNotThere()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Tell(new PrivilegesEvent(["wired.account.settings.get_settings"]));
        Check.Same("Settings", string.Join(' ', stage.Server.Administration.Parts));
    }
}
