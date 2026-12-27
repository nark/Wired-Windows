using System.Globalization;
using Wired.Bridge;
using Wired.ViewModels;

namespace Wired.Tests;

/// <summary>What those in charge follow as it happens: the history, the log, the accounts.</summary>
internal sealed class ChargeTests
{
    private static readonly string[] Rights = ["wired.account.account.list_accounts", "wired.account.log.view_log", "wired.account.events.view_events", "wired.account.settings.get_settings", "wired.account.settings.set_settings", "wired.account.banlist.get_bans", "wired.account.banlist.add_bans"];
    private static Account Account(string name, bool isGroup = false, params string[] privileges) => new(name, isGroup, "", "", "", [], 0, 0, 0, 0, "", 0, 0, 0, 0, privileges, []);

    private static (Stage, AdministrationModel) At(AdministrationPart part)
    {
        var stage = new Stage();
        stage.Online();
        stage.Tell(new PrivilegesEvent(Rights));
        // Chosen before: the dashboard, first, is not shown on the way.
        stage.Server.Administration.Part = part;
        stage.Server.Section = Section.Administration;
        return (stage, stage.Server.Administration);
    }

    private static ServerAct Act(long time, string kind = "file.moved", string nick = "Zoé", string login = "zoe", string address = "192.0.2.1", params string[] parameters) => new(time, kind, nick, login, address, parameters);
    private static string Shown(AdministrationModel model) => string.Join(' ', model.Acts.Select(act => act.Act.Time));

    public void TheHistoryIsFollowedAsItHappens()
    {
        var (stage, model) = At(AdministrationPart.Acts);
        using var _ = stage;
        Check.That(stage.Sent<ActsWatchCommand>().On && stage.Count<ActsFirstCommand>() == 1 && stage.Sent<ActsListCommand>() is { Count: 1_000, From: null });
        // One comes while the list is on its way, and is in it too; another is not.
        stage.Tell(new ActEvent(Act(30, parameters: ["/a"])));
        stage.Tell(new ActEvent(Act(40)));
        stage.Tell(new ActsEvent([Act(30, parameters: ["/a"]), Act(20, "user.logged_in", "Bob", "bob", "192.0.2.2"), Act(10)]));
        Check.Same("40 30 20 10", Shown(model));
        var first = model.Acts[1];
        stage.Tell(new ActEvent(Act(50, "account.created_user", "Bob", "bob")));
        Check.That(Shown(model) == "50 40 30 20 10" && model.Acts[2] == first, "the lines that are there do not move");
        Check.Same("Act_file_moved — /a", first.Text);

        model.History.Nick.Chosen = "Bob";
        Check.Same("50 20", Shown(model));
        stage.Tell(new ActEvent(Act(60)));
        stage.Tell(new ActEvent(Act(70, "user.logged_out", "Bob", "bob")));
        Check.Same("70 50 20", Shown(model));
        model.History.Category.Chosen = "account";
        Check.That(Shown(model) == "50" && model.History.Category.ChosenText == "ActCategory_account");
        model.History.Address.Chosen = "192.0.2.2";
        Check.That(model.Acts.Count == 0 && model.Shelf is { HasText: true, WayText: "Filter_ShowAll" }, "a filter that hides everything says so");
        model.Shelf.TakeWay();
        Check.Same("70 60 50 40 30 20 10", Shown(model));
        Check.Same("bob zoe", string.Join(' ', model.History.Login.Values.Select(value => value.Key)));
        model.Search = "logged";
        Check.Same("70 20", Shown(model));
        model.Search = "";
        for (var time = 100; time < 6_100; time++) stage.Tell(new ActEvent(Act(time)));
        Check.That(model.Acts.Count == 5_000 && model.Acts[0].Act.Time == 6_099);

        model.Part = AdministrationPart.Log;
        Check.That(!stage.Sent<ActsWatchCommand>().On);
        stage.Tell(new ActEvent(Act(9_000)));
        Check.Same(6_099L, model.Acts[0].Act.Time);
        model.Part = AdministrationPart.Acts;
        Check.That(stage.Sent<ActsWatchCommand>().On && stage.Count<ActsListCommand>() == 2, "what happened meanwhile is asked for");
    }

    public void TheHistoryWeekByWeek()
    {
        var (stage, model) = At(AdministrationPart.Acts);
        using var _ = stage;
        long At_(DateTime day) => new DateTimeOffset(day, TimeZoneInfo.Local.GetUtcOffset(day)).ToUnixTimeMilliseconds();
        var today = stage.Clock.GetLocalNow().Date;
        stage.Tell(new ActsFirstEvent(At_(today.AddDays(-20))));
        stage.Tell(new ActsEvent([Act(1)]));
        var periods = model.History.Periods;
        Check.That(periods.Count is 4 or 5 && periods[0].From is null && periods[1].From!.Value.DayOfWeek == CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek && periods[1].From <= today && periods[^1].From <= today.AddDays(-20), $"{periods.Count}");
        model.History.Period = periods[2];
        var from = At_(periods[2].From!.Value);
        Check.That(stage.Sent<ActsListCommand>() is var asked && asked.From == from && asked.Days is 7 or 8);
        Check.That(model.Acts.Count == 0 && model.Shelf.Text == "Shelf_Loading");
        // The late answer of the last ones, then the week in two pieces, then a day too many.
        stage.Tell(new ActsEvent([Act(2)]));
        Check.Same(0, model.Acts.Count);
        stage.Tell(new ActsEvent([Act(from + 1), Act(from + 2, "user.logged_in"), Act(from + 2, "user.logged_out")], from, More: true));
        stage.Tell(new ActsEvent([Act(from + 5), Act(from + 9 * 86_400_000L)], from, Truncated: true));
        Check.Same("5 2 2 1", string.Join(' ', model.Acts.Select(act => act.Act.Time - from)));
        Check.That(model.Acts[1].Text == "Act_user_logged_out" && model.History.IsTruncated);
        // What happens now is not of that week.
        stage.Tell(new ActEvent(Act(stage.Clock.GetUtcNow().ToUnixTimeMilliseconds())));
        Check.Same(4, model.Acts.Count);
        model.History.Period = periods[3];
        stage.Answer("permission_denied");
        Check.Same("Reason_permission_denied", model.Shelf.Text);
        // A clock that was wrong, and a server that remembers nothing.
        stage.Tell(new ActsFirstEvent(1));
        Check.That(model.History.Periods.Count < 1_100);
        stage.Tell(new ActsFirstEvent());
        Check.Same(1, model.History.Periods.Count);
        stage.Tell(new ConnectionEvent("waiting", "x", 1, 2, "lost"));
        stage.Tell(new ConnectionEvent("online", "x", 0, 0));
        stage.Tell(new PrivilegesEvent(Rights));
        Check.That(stage.Count<ActsWatchCommand>() == 2 && stage.Sent<ActsListCommand>().From == At_(periods[3].From!.Value), "after a cut it is followed again, at the same week");
    }

    public void TheLogByLevel()
    {
        var (stage, model) = At(AdministrationPart.Log);
        using var _ = stage;
        stage.Tell(new LogEvent([new(1, 0, "détail"), new(2, 1, "ordinaire"), new(3, 2, "attention"), new(4, 3, "erreur"), new(5, 9, "pire")], true));
        string Told() => string.Join(' ', model.Log.Select(line => line.Text));
        Check.Same("pire erreur attention ordinaire détail", Told());
        model.OnlyLevel = 3;
        Check.Same("pire erreur", Told());
        stage.Tell(new LogEvent([new(6, 1, "ordinaire"), new(7, 3, "encore")], false));
        Check.Same("encore pire erreur", Told());
        model.Search = "zzz";
        Check.That(model.Log.Count == 0 && model.Shelf.HasWay);
        model.Shelf.TakeWay();
        Check.That(model.OnlyLevel is null && model.Log.Count == 7);
    }

    public void TheLogIsReadByPeriodFromALevelUpAndAroundALine()
    {
        var (stage, model) = At(AdministrationPart.Log);
        using var _ = stage;
        var now = stage.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        const long Minute = 60_000;
        stage.Tell(new LogEvent([new(now - 3 * 24 * 60 * Minute, 3, "ancienne"), new(now - 90 * Minute, 1, "avant"), new(now - 20 * Minute, 2, "attention"), new(now - 18 * Minute, 0, "détail"), new(now - Minute, 3, "erreur")], true));
        string Told() => string.Join(' ', model.Log.Select(line => line.Text));
        model.OnlyLevel = 2;
        Check.Same("erreur attention ancienne", Told(), "a level keeps the more serious ones too");
        model.LogPeriod = LogPeriod.LastHour;
        Check.Same("erreur attention", Told());
        model.LogPeriod = LogPeriod.Last7Days;
        Check.Same("erreur attention ancienne", Told());
        model.ShowAround(model.Log.Single(line => line.Text == "attention"));
        Check.That(model.LogPeriod == LogPeriod.Around && model.OnlyLevel is null, "around a line, every level");
        Check.Same("détail attention", Told());
        model.LogPeriod = LogPeriod.Day;
        model.LogDay = stage.Clock.GetLocalNow().Date.AddDays(-3);
        Check.That(model.Log.All(line => line.Text == "ancienne"), "one day alone");
    }

    public void LookingAtSomethingIsHiddenUntilAskedFor()
    {
        var (stage, model) = At(AdministrationPart.Acts);
        using var _ = stage;
        stage.Tell(new ActsEvent([Act(30, "file.listed_directory"), Act(20, "file.deleted"), Act(10, "board.got_thread")]));
        Check.Same("20", Shown(model));
        model.History.ShowsConsultations = true;
        Check.Same("30 20 10", Shown(model));
        model.History.ShowsConsultations = false;
        model.Search = "zzz";
        model.History.Shelf.TakeWay();
        Check.That(model.History.ShowsConsultations && model.Acts.Count == 3, "showing all shows them too");
    }

    public void TheAccountsFollowWhatOthersDo()
    {
        var (stage, model) = At(AdministrationPart.Accounts);
        using var _ = stage;
        stage.Tell(new AccountsEvent([Account("zoe"), Account("bob", false, "a")], [Account("amis", true)]));
        Check.That(stage.Sent<AccountsWatchCommand>().On);
        var bob = model.Accounts[0];
        model.OnlyGroups = true;
        Check.Same("amis", model.Accounts.Single().Name);
        model.OnlyGroups = false;
        Check.Same("bob zoe", string.Join(' ', model.Accounts.Select(account => account.Name)));
        for (var turn = 0; turn < 3; turn++) stage.Tell(new AccountsChangedEvent());
        stage.Thread.Advance(1);
        Check.Same(2, stage.Count<AccountsListCommand>());
        stage.Tell(new AccountsEvent([Account("lou"), Account("zoe", false, "b"), Account("bob", false, "a")], [Account("amis", true)]));
        Check.That(string.Join(' ', model.Accounts.Select(account => account.Name)) == "bob lou zoe" && model.Accounts[0] == bob, "the one that did not change is the same line");
        Check.Same(1, stage.Count<AccountsWatchCommand>());
        // Elsewhere, nothing is asked before one comes back.
        stage.Server.Section = Section.Files;
        stage.Tell(new AccountsChangedEvent());
        stage.Thread.Advance(1);
        Check.Same(2, stage.Count<AccountsListCommand>());
        stage.Server.Section = Section.Administration;
        Check.Same(3, stage.Count<AccountsListCommand>());
    }

    public void ABanUntilAChosenMoment()
    {
        var (stage, model) = At(AdministrationPart.Bans);
        using var _ = stage;
        string? told = "?";
        var now = stage.Clock.GetLocalNow().DateTime;
        model.AddBan("203.0.113.9", new(BanLength.Until), problem => told = problem);
        Check.Same("Moderation_NoMoment", told);
        model.AddBan("203.0.113.9", new(BanLength.Until, now.AddMinutes(-5)), problem => told = problem);
        Check.That(told == "Moderation_Past" && stage.Count<BanAddCommand>() == 0);
        model.AddBan("203.0.113.9", new(BanLength.Until, now.AddDays(3)), problem => told = problem);
        Check.That(Math.Abs(stage.Sent<BanAddCommand>().Until!.Value - stage.Clock.GetUtcNow().AddDays(3).ToUnixTimeMilliseconds()) <= 3_600_000, "to the hour that changes");
        model.AddBan("203.0.113.9", BanLength.Endless, problem => told = problem);
        Check.Same(null, stage.Sent<BanAddCommand>().Until);
        var act = new ModerationAct(stage.Server, new(stage.Server, Stage.Bob), null, ModerationKind.Ban);
        act.Do("", new(BanLength.Until, now.AddYears(-1)), problem => told = problem);
        Check.That(told == "Moderation_Past" && stage.Count<PersonBanCommand>() == 0);
    }

    public void TheDirectoriesOfAServerInFields()
    {
        var one = new RegistrationDraft("wired://zo%20%C3%A9:s%40cret@tracker.example:4999/Jardins/%C3%89t%C3%A9");
        Check.That(one is { Host: "tracker.example", Port: "4999", Login: "zo é", HasPassword: true, Category: "Jardins/Été", ProblemKey: null });
        Check.That(!one.Address.Contains("cret", StringComparison.Ordinal), one.Address);
        Check.Same("wired://zo%20%C3%A9:s%40cret@tracker.example:4999/Jardins/%C3%89t%C3%A9", one.Saved);
        one.Category = "Autres";
        Check.Same("wired://zo%20%C3%A9:s%40cret@tracker.example:4999/Autres", one.Saved);
        one.Port = "99999";
        Check.Same("Settings_TrackerPort", one.ProblemKey);
        one.Host = "pas une adresse";
        Check.Same("Draft_InvalidAddress", one.ProblemKey);
        // One written by hand in another way stays as it is as long as nobody touches it.
        Check.That(new RegistrationDraft("tracker.example") is { Host: "tracker.example", Port: "", Login: "", Saved: "tracker.example", ProblemKey: null });
        Check.Same(null, new RegistrationDraft("???").ProblemKey);

        var (stage, model) = At(AdministrationPart.Settings);
        using var _ = stage;
        stage.Tell(new SettingsEvent("X", "", 0, 0, 0, 0, true, ["wired://a.example/Un"], false, []));
        var settings = model.Settings!;
        settings.Trackers.AddOne();
        string? told = "?";
        settings.Save(problem => told = problem);
        Check.That(stage.Sent<SettingsSaveCommand>().Trackers is null, "an empty one changes nothing");
        settings.Trackers[1].Host = "b exemple";
        settings.Save(problem => told = problem);
        Check.That(told == "Draft_InvalidAddress" && stage.Count<SettingsSaveCommand>() == 1);
        (settings.Trackers[1].Host, settings.Trackers[1].Login) = ("b.example", "lou");
        settings.Save(problem => told = problem);
        Check.Same("wired://a.example/Un wired://lou@b.example/", string.Join(' ', stage.Sent<SettingsSaveCommand>().Trackers!));
        settings.Trackers.RemoveAt(0);
        settings.Save(problem => told = problem);
        Check.Same("wired://lou@b.example/", stage.Sent<SettingsSaveCommand>().Trackers!.Single());
    }
}
