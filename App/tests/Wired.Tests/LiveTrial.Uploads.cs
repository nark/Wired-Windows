using System.Diagnostics;
using Wired.ViewModels;

namespace Wired.Tests;

/// <summary>"live5 host port folder specification what": uploads through a real network, to a server that reads slowly, or that vanishes. "what": slow, cancel, cut, fast; paced and paced-cancel when it is the network that is slow.</summary>
internal sealed partial class LiveTrial
{
    public int RunUploads(string what)
    {
        Directory.CreateDirectory(folder);
        using var alice = new Person(this, "alice", "a é", "Alice", "alice");
        using var boss = new Person(this, "boss", "c", "Boss", "boss");
        foreach (var who in new[] { alice, boss }) { who.Start(); Say(who.Wait(IsReady), "connected"); }
        alice.Do(server => server.Section = Section.Files);
        alice.Wait(server => server.Files.Shelf.IsLoaded);

        void Limit(uint uploads, double speed)
        {
            AccountDraft? draft = null;
            string? problem = "?";
            boss.Do(server => { server.Section = Section.Administration; server.Administration.Part = AdministrationPart.Accounts; });
            boss.Wait(server => server.Administration.Accounts.Any(account => account.Name == "alice"));
            boss.Do(server => server.Administration.Edit(server.Administration.Accounts.First(account => account.Name == "alice"), (made, _) => draft = made));
            boss.Wait(_ => draft is not null);
            boss.Do(_ => { draft!.Limits[1].Typed = $"{uploads}"; draft.Limits[3].Typed = speed.ToString(null, System.Globalization.CultureInfo.CurrentCulture); draft.Save(told => problem = told); });
            Say(boss.Wait(_ => problem != "?") && problem is null, $"limit: {uploads} at a time, {speed} KB/s");
        }
        TransferModel Of(ServerModel server, string name) => server.Transfers.All.First(transfer => transfer.Name == name);
        string Send(string name, int size)
        {
            var path = Path.Combine(folder, name);
            using (var file = File.Create(path)) for (var left = size; left > 0; left -= 1_000_000) file.Write(System.Security.Cryptography.RandomNumberGenerator.GetBytes(Math.Min(left, 1_000_000)));
            alice.Do(server => server.Files.Upload([path]));
            alice.Wait(server => server.Transfers.All.Any(transfer => transfer.Name == name));
            return path;
        }
        void IsWhole(string path)
        {
            var (name, into) = (Path.GetFileName(path), Directory.CreateDirectory(Path.Combine(folder, "recu")).FullName);
            alice.Do(server => server.Files.Reload());
            alice.Wait(server => server.Files.Shelf.IsLoaded && server.Files.Entries.Any(entry => entry.Name == name));
            alice.Do(server => server.Files.Download([.. server.Files.Entries.Where(entry => entry.Name == name)], into));
            Say(alice.Wait(_ => File.Exists(Path.Combine(into, name)), 120) && Hash(path) == Hash(Path.Combine(into, name)), "the same SHA-256 once fetched again");
        }

        var watch = new Stopwatch();
        if (what is "slow" or "paced")
        {
            Limit(1, what == "slow" ? 1 : 0);
            watch.Start();
            var size = what == "slow" ? 300_000 : 1_200_000;
            var path = Send("lent.bin", size);
            for (var over = false; !over && watch.Elapsed.TotalSeconds < 500; Thread.Sleep(1_000))
            {
                var (percent, isOver, text) = alice.Thread.Ask(() => Of(alice.Server, "lent.bin") is var one ? (one.Percent, one.IsFinished || one.HasFailed, one.Detail) : default);
                Console.WriteLine($"@@done {(long)(percent * size / 100)} {text}");
                over = isOver;
            }
            Say(alice.Thread.Ask(() => Of(alice.Server, "lent.bin").IsFinished), $"{size / 1000} KB in {watch.Elapsed.TotalSeconds:0} s");
            IsWhole(path);
        }
        if (what is "cancel" or "paced-cancel")
        {
            Limit(1, what == "cancel" ? 1 : 0);
            Send("un.bin", 3_000_000);
            Say(alice.Wait(server => Of(server, "un.bin").IsRunning, 15), "the first one runs");
            Send("deux.bin", 3_000_000);
            Thread.Sleep(5_000);
            watch.Start();
            alice.Do(server => Of(server, "un.bin").Cancel.Execute(null));
            Say(alice.Wait(server => Of(server, "deux.bin").IsRunning, 60), $"given up, its place is free after {watch.ElapsedMilliseconds} ms");
        }
        if (what == "cut")
        {
            Limit(1, 20);
            Send("perdu.bin", 30_000_000);
            Say(alice.Wait(server => Of(server, "perdu.bin").Percent > 0.3, 60), "it is under way, slowly");
            Thread.Sleep(20_000);
            Say(alice.Thread.Ask(() => !Of(alice.Server, "perdu.bin").HasFailed), "still, after twenty seconds");
            Console.WriteLine("@@cut");
            watch.Start();
            Say(alice.Wait(server => Of(server, "perdu.bin").HasFailed, 400), $"the network cut, the upload is given up after {watch.Elapsed.TotalSeconds:0} s: {alice.Thread.Ask(() => Of(alice.Server, "perdu.bin").Detail)}");
            Say(alice.Wait(server => !server.IsOnline, 400), $"and the server is known to be gone after {watch.Elapsed.TotalSeconds:0} s");
        }
        if (what == "fast")
        {
            Limit(0, 0);
            string? last = null;
            for (var turn = 0; turn < 6; turn++)
            {
                watch.Restart();
                last = Send($"vite{turn}.bin", 200_000_000);
                watch.Restart();
                alice.Wait(server => Of(server, $"vite{turn}.bin") is { IsFinished: true } or { HasFailed: true }, 300);
                Console.WriteLine($"fast {200 / watch.Elapsed.TotalSeconds:0.0} MB/s {alice.Thread.Ask(() => Of(alice.Server, $"vite{turn}.bin").Detail)}");
            }
            IsWhole(last!);
        }
        foreach (var who in new[] { alice, boss }) lock (who.Failed) Say(who.Failed.Count == 0 && who.Thread.Error is null, $"no other fault {who.Thread.Error}");
        Console.WriteLine($"{faults} faults");
        return faults == 0 ? 0 : 1;
    }
}
