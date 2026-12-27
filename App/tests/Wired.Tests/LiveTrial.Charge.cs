using System.Diagnostics;
using Wired.Bridge;
using Wired.ViewModels;

namespace Wired.Tests;

/// <summary>"live3 host port folder specification": what those in charge follow as it happens, the addresses, and the servers one passes by.</summary>
internal sealed partial class LiveTrial
{
    public int RunCharge()
    {
        Directory.CreateDirectory(folder);
        using var alice = new Person(this, "alice", "a é", "Alice", "alice");
        using var boss = new Person(this, "boss", "c", "Boss", "boss");
        foreach (var who in new[] { alice, boss }) { who.Start(); Say(who.Wait(IsReady), "connected"); }

        Part("the history", () =>
        {
            boss.Do(server => { server.Section = Section.Administration; server.Administration.Part = AdministrationPart.Acts; });
            Say(boss.Wait(server => server.Administration.Acts.Count > 0), "the last events are read");
            Say(boss.Wait(server => server.Administration.History.Periods.Count == 2), $"with the weeks since the beginning: {boss.Thread.Ask(() => boss.Server.Administration.History.Periods.Count - 1)}");
            string? problem = "?";
            alice.Do(server => server.Section = Section.Files);
            alice.Wait(server => server.Files.Shelf.IsLoaded);
            alice.Do(server => server.Files.Create("Suivi é", told => problem = told, "folder", "/"));
            Say(boss.Wait(server => server.Administration.Acts.Any(act => act.Text.Contains("Suivi é", StringComparison.Ordinal)), 5), $"what someone does comes by itself: {boss.Thread.Ask(() => boss.Server.Administration.Acts[0].ToString())}");
            Say(boss.Thread.Ask(() => boss.Server.Administration.Acts.GroupBy(act => (act.Act.Time, act.Act.Kind, act.Act.Login)).All(same => same.Count() == 1)), "each once, though it is told and listed");
            boss.Do(server => server.Administration.History.Login.Chosen = "alice");
            Say(boss.Thread.Ask(() => boss.Server.Administration.Acts.Count > 0 && boss.Server.Administration.Acts.All(act => act.Act.Login == "alice")), "those of one account alone");
            boss.Do(server => server.Administration.History.Category.Chosen = "file");
            Say(boss.Thread.Ask(() => boss.Server.Administration.Acts.Count > 0 && boss.Server.Administration.Acts.All(act => act.Act.Kind.StartsWith("file.", StringComparison.Ordinal))), "and of one category");
            boss.Do(server => server.Administration.History.Period = server.Administration.History.Periods[1]);
            Say(boss.Wait(server => server.Administration.History.Shelf.IsLoaded && server.Administration.Acts.Any(act => act.Text.Contains("Suivi é", StringComparison.Ordinal))), "this week holds it too");
            boss.Do(server => { server.Administration.History.Login.Chosen = null; server.Administration.History.Category.Chosen = null; });
            var times = boss.Thread.Ask(() => boss.Server.Administration.Acts.Select(act => act.Act.Time).ToList());
            Say(times.SequenceEqual(times.OrderDescending()), $"the last on top: {times.Count}");
        });

        Part("the log", () =>
        {
            boss.Do(server => server.Administration.Part = AdministrationPart.Log);
            Say(boss.Wait(server => server.Administration.Log.Count > 0), "the log is read");
            boss.Do(server => server.Administration.OnlyLevel = 1);
            Say(boss.Thread.Ask(() => boss.Server.Administration.Log.Count > 0 && boss.Server.Administration.Log.All(line => line.Level >= 1)), "from one level up");
            boss.Do(server => server.Administration.OnlyLevel = null);
        });

        Part("the accounts", () =>
        {
            boss.Do(server => server.Administration.Part = AdministrationPart.Accounts);
            Say(boss.Wait(server => server.Administration.Accounts.Any(account => account.Name == "alice")), "the accounts are read");
            var line = boss.Thread.Ask(() => boss.Server.Administration.Accounts.First(account => account.Name == "alice"));
            // By someone else in charge: the same account from another program.
            using var other = new Person(this, "boss", "c", "Autre", "other");
            other.Start();
            other.Wait(IsReady);
            other.Do(server => { server.Section = Section.Administration; server.Administration.Part = AdministrationPart.Accounts; });
            other.Wait(server => server.Administration.Accounts.Count > 0);
            AccountDraft? draft = null;
            string? problem = "?";
            other.Do(server => server.Administration.Create(isGroup: true, (made, _) => draft = made));
            other.Wait(_ => draft is not null);
            other.Do(_ => { draft!.Name = "Groupe é"; draft.Save(told => problem = told); });
            other.Wait(_ => problem != "?");
            Say(problem is null && boss.Wait(server => server.Administration.Accounts.Any(account => account.Name == "Groupe é"), 6), "what another one changes comes by itself");
            Say(boss.Thread.Ask(() => boss.Server.Administration.Accounts.Contains(line)), "the lines that did not change are the same");
            boss.Do(server => server.Administration.OnlyGroups = true);
            Say(boss.Thread.Ask(() => boss.Server.Administration.Accounts.All(account => account.IsGroup)), "the groups alone");
        });

        Part("a ban until a chosen moment", () =>
        {
            string? problem = "?";
            var end = DateTime.Now.Date.AddDays(3).AddHours(17).AddMinutes(30);
            boss.Do(server => { server.Administration.Part = AdministrationPart.Bans; server.Administration.AddBan("203.0.113.77", new(BanLength.Until, end), told => problem = told); });
            Say(boss.Wait(server => server.Administration.Bans.Any(ban => ban.Address == "203.0.113.77")) && problem is null, $"it is there: {boss.Thread.Ask(() => boss.Server.Administration.Bans.FirstOrDefault(ban => ban.Address == "203.0.113.77")?.Ban.Until is { } until ? DateTimeOffset.FromUnixTimeMilliseconds(until).ToLocalTime().DateTime == end : false)}");
            Say(boss.Thread.Ask(() => boss.Server.Administration.Bans.First(ban => ban.Address == "203.0.113.77").Ban.Until) == new DateTimeOffset(end).ToUnixTimeMilliseconds(), "to the minute");
            boss.Do(server => server.Administration.RemoveBan(server.Administration.Bans.First(ban => ban.Address == "203.0.113.77"), told => problem = told));
            Say(boss.Wait(server => server.Administration.Bans.All(ban => ban.Address != "203.0.113.77")), "and lifted");
        });

        Part("the directories of the server", () =>
        {
            boss.Do(server => server.Administration.Part = AdministrationPart.Settings);
            boss.Wait(server => server.Administration.HasSettings);
            string? problem = "?";
            boss.Do(server =>
            {
                var settings = server.Administration.Settings!;
                settings.Trackers.AddOne();
                (settings.Trackers[^1].Host, settings.Trackers[^1].Port, settings.Trackers[^1].Login, settings.Trackers[^1].Password, settings.Trackers[^1].Category) = ("tracker.invalid", "4999", "zo é", "p@ss/é", "Jardins é");
                settings.Save(told => problem = told);
            });
            Say(boss.Wait(server => problem is null && server.Administration.Settings!.Trackers.Any(one => one is { Host: "tracker.invalid", Port: "4999", Login: "zo é", HasPassword: true, Category: "Jardins é" })), "one is written in fields, and read again the same");
            boss.Do(server => { var settings = server.Administration.Settings!; settings.Trackers.Remove(settings.Trackers.First(one => one.Host == "tracker.invalid")); problem = "?"; settings.Save(told => problem = told); });
            Say(boss.Wait(server => problem is null && server.Administration.Settings!.Trackers.Count == 0), "and taken away");
        });

        Part("the server on its page", () =>
        {
            Say(alice.Thread.Ask(() => alice.Server is { HasFingerprint: true, HasPostQuantumFingerprint: true, ShowsProtocol: false, HasOlderKeys: false, SystemText.Length: > 0, Protocol.Length: > 0 }), $"system, protocol and identity: {alice.Thread.Ask(() => $"{alice.Server.SystemText}, {alice.Server.Protocol}")}");
        });

        Part("an address that points to a file", () =>
        {
            var into = Directory.CreateDirectory(Path.Combine(folder, "adresse")).FullName;
            alice.Do(server => server.Disconnect.Execute(null));
            alice.Wait(server => server.State == ServerState.Offline);
            LinkRequest? asked = null;
            alice.Do(server => { server.App.LinkAsked += request => asked = request; server.App.Follow($"wired://{Host}:{Port}/Pi%C3%A8ges/normal%20%C3%A9.txt"); });
            Thread.Sleep(500);
            Say(asked is not null && alice.Thread.Ask(() => alice.Server.State) == ServerState.Offline, "it only asks");
            alice.Do(_ => asked!.Accept(into));
            Say(alice.Wait(_ => File.Exists(Path.Combine(into, "normal é.txt")), 20) && File.ReadAllText(Path.Combine(into, "normal é.txt")) == "contenu", "accepted, it connects and fetches the file");
        });

        Part("an identity that is forgotten", () =>
        {
            alice.Do(server => { server.IsIdentityNew = false; server.Disconnect.Execute(null); server.Connect.Execute(null); });
            Say(alice.Wait(IsReady) && !alice.Thread.Ask(() => alice.Server.IsIdentityNew), "it is known");
            alice.Do(server => { server.Disconnect.Execute(null); server.ForgetIdentity(); });
            Say(alice.Wait(IsReady) && alice.Thread.Ask(() => alice.Server.IsIdentityNew), "forgotten, it is recorded as at the first visit");
        });

        Part("a server that is not kept", () =>
        {
            alice.Do(server => server.App.ConnectOnly(new() { Address = $"{Host}:{Port}", Login = "bob", Password = "b", Nick = "De passage" }));
            Say(alice.Wait(server => server.App.Servers.Count == 2 && IsReady(server.App.Servers[1])), "with an account and a password that are not written");
            Say(alice.Thread.Ask(() => alice.Model.Servers[1].IsTemporary), "it is not one of the favourites");
            alice.Do(server => server.App.Keep(server.App.Servers[1]));
            Say(alice.Thread.Ask(() => alice.Model.Servers[1] is { IsTemporary: false, IsOnline: true }), "added, it stays connected");
        });

        foreach (var who in new[] { alice, boss })
        {
            lock (who.Failed) Say(who.Failed.Count == 0, $"every event is of the contract{(who.Failed.Count > 0 ? ": " + string.Join("; ", who.Failed.Take(3)) : "")}");
            Say(who.Thread.Error is null, $"no error on the interface{(who.Thread.Error is { } error ? $": {error}" : "")}");
        }
        Console.WriteLine($"{faults} faults, {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}");
        return faults == 0 ? 0 : 1;
    }
}
