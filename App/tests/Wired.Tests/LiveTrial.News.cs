using System.Diagnostics;
using System.Text.Json;
using Wired.Bridge;
using Wired.ViewModels;

namespace Wired.Tests;

/// <summary>"live4 host port folder specification": the mentions, the search in a folder and the limits of the transfers, with a server that applies them.</summary>
internal sealed partial class LiveTrial
{
    /// <summary>"mentions table folder specification": the table every client reads, asked through the real library.</summary>
    public static int RunTable(string table, string folder, string specification)
    {
        using var bridge = new NativeBridge(new(folder, specification, "Wired trial", "1.0", "1"), new byte[32]);
        using var read = JsonDocument.Parse(File.ReadAllBytes(table));
        var (count, faults) = (0, 0);
        static List<string> All(JsonElement line, string name) => line.TryGetProperty(name, out var all) && all.ValueKind == JsonValueKind.Array ? [.. all.EnumerateArray().Select(one => one.GetString()!)] : [];
        void Same(string what, string expected, string found) { count++; if (expected != found) { faults++; Console.WriteLine($"FAULT  {what}: {found} instead of {expected}"); } }
        foreach (var line in read.RootElement.GetProperty("mentions").EnumerateArray())
        {
            var text = line.GetProperty("text").GetString()!;
            Same(text, string.Join('|', All(line, "found")), string.Join('|', bridge.Find(new(text, line.GetProperty("nick").GetString()!, All(line, "others"))).Select(place => text.Substring((int)place.Start, (int)place.Length))));
        }
        foreach (var line in read.RootElement.GetProperty("completions").EnumerateArray())
        {
            var typed = line.GetProperty("typed").GetString()!;
            var (text, cursor, isAsked) = (typed.Replace("|", "", StringComparison.Ordinal), typed.IndexOf('|', StringComparison.Ordinal), line.TryGetProperty("asked", out var asked) && asked.GetBoolean());
            var completion = new NickCompletion(bridge, new KeyTexts(), () => All(line, "nicks"));
            completion.Update(text, cursor, isAsked);
            Same(typed, string.Join('|', All(line, "found")), string.Join('|', completion.Nicks));
            if (line.TryGetProperty("result", out var result) && result.GetString() is { } wanted)
                Same(typed, wanted, completion.Choose(text) is { } change ? text.Remove(change.Start, change.Length).Insert(change.Start, change.Text).Insert(change.Cursor, "|") : "nothing");
        }
        Console.WriteLine($"{count} answers, {faults} faults");
        return faults == 0 && count > 60 ? 0 : 1;
    }

    public int RunNews()
    {
        Directory.CreateDirectory(folder);
        var downloads = Directory.CreateDirectory(Path.Combine(folder, "recu")).FullName;
        using var alice = new Person(this, "alice", "a é", "Alice", "alice");
        using var bob = new Person(this, "bob", "b", "Bob", "bob");
        using var boss = new Person(this, "boss", "c", "Boss", "boss");
        foreach (var who in new[] { alice, bob, boss }) { who.Start(); Say(who.Wait(IsReady), "connected"); }
        var raised = new List<Notice>();
        alice.Do(server => { server.App.Notices.Raised += notice => { lock (raised) raised.Add(notice); }; server.App.IsActive = false; });
        void Talk(Person from, string text) => from.Do(server => { server.Chats[0].Draft = text; server.Chats[0].Send.Execute(null); });

        Part("being named in a chat", () =>
        {
            Talk(bob, "les alices fleurissent");
            Talk(bob, "Salut @alice, tu viens ?");
            Say(alice.Wait(server => server.Chats[0].Transcript.Lines.Any(line => line.Text == "Salut @alice, tu viens ?" && line.IsMention)) && alice.Thread.Ask(() => alice.Server.Chats[0].Transcript.Lines.Count(line => line.IsMention)) == 1, "the message stands out, and it alone");
            Say(alice.Wait(_ => { lock (raised) return raised.Any(notice => notice.Title.StartsWith("Notice_Mentioned", StringComparison.Ordinal) && notice.HasSound); }, 5), "a notice comes, with a sound");
            Say(alice.Thread.Ask(() => alice.Server.ChatMentions) == 1, "and the mark stays until it is read");
            alice.Do(server => { server.App.IsActive = true; server.App.Open(raised.Last(notice => notice.Title.StartsWith("Notice_Mentioned", StringComparison.Ordinal)).Target); });
            Say(alice.Thread.Ask(() => !alice.Server.HasMentions && alice.Server.Chats[0].Transcript.Wanted?.Text == "Salut @alice, tu viens ?"), "the notice leads to it");
            // As the list does once the line is in view.
            alice.Do(server => server.Chats[0].Transcript.Seen(server.Chats[0].Transcript.Wanted!));
            Say(!bob.Thread.Ask(() => bob.Server.Chats[0].Transcript.Lines.Any(line => line.IsMention)), "nothing for who wrote it");
            Say(alice.Thread.Ask(() => alice.Server.Chats[0].Completion!.Update("@", 1) && alice.Server.Chats[0].Completion!.Nicks.Order().SequenceEqual(["Bob", "Boss"])), "the people are proposed");
        });

        Part("being named on a board", () =>
        {
            foreach (var who in new[] { alice, bob }) { who.Do(server => server.Section = Section.Boards); who.Wait(server => server.Boards.Boards.Any(board => board.Path == "Essai")); }
            string? problem = "?";
            bob.Do(server => { server.Boards.SelectedBoard = server.Boards.Boards.First(board => board.Path == "Essai"); server.Boards.Start("Semis", "Pour Alice et les autres", server.Boards.NewFiles(), told => problem = told); });
            Say(alice.Wait(server => server.Boards.Mentions == 1, 10) && problem is null, "the first text of a thread counts");
            alice.Do(server => server.GoToMention());
            Say(alice.Wait(server => server.Boards.Posts is [{ IsMention: true }] && server.Boards.Mentions == 0), "the next mention opens it, and it is read");
            alice.Do(server => server.Section = Section.Chat);
            bob.Do(server => server.Boards.SelectedThread = server.Boards.Threads.First(thread => thread.Subject == "Semis"));
            bob.Wait(server => server.Boards.Posts.Count == 1);
            bob.Do(server => { server.Boards.Draft = "> Alice\n\nmerci"; server.Boards.SendReply.Execute(null); });
            bob.Wait(server => server.Boards.Posts.Count == 2);
            Thread.Sleep(500);
            Say(alice.Thread.Ask(() => alice.Server.Boards.Mentions) == 0, "a quote names nobody");
            bob.Do(server => { server.Boards.Draft = "et toi, Alice ?"; server.Boards.SendReply.Execute(null); });
            Say(alice.Wait(server => server.Boards.Mentions == 1, 10), "a reply does");
        });

        Part("searching in a folder", () =>
        {
            boss.Do(server => server.Section = Section.Files);
            boss.Wait(server => server.Files.Shelf.IsLoaded);
            string? problem = "?";
            boss.Do(server => server.Files.Go("/Pièges"));
            boss.Wait(server => server.Files.Shelf.IsLoaded && server.Files.Entries.Count > 0);
            boss.Do(server => { server.Files.SearchesFolderOnly = true; server.Files.Find("fond"); });
            Say(boss.Wait(server => server.Files.Shelf.IsLoaded, 10) && boss.Thread.Ask(() => boss.Server.Files.Entries.Count == 0), "nothing of the other folders");
            boss.Do(server => server.Files.SearchesFolderOnly = false);
            Say(boss.Wait(server => server.Files.Entries.Any(entry => entry.Name == "fond.txt"), 10), "found in the whole server");
            boss.Do(server => server.Files.Find("normal"));
            boss.Do(server => server.Files.SearchesFolderOnly = true);
            Say(boss.Wait(server => server.Files.Shelf.IsLoaded && server.Files.Entries is [{ Name: "normal é.txt" }], 10), "and in this one");
            _ = problem;
        });

        // The limits are those of the account of Alice: one upload at a time, at 1 KB/s and a half.
        void Limit(string about, uint uploads, double speed)
        {
            AccountDraft? draft = null;
            string? problem = "?";
            boss.Do(server => { server.Section = Section.Administration; server.Administration.Part = AdministrationPart.Accounts; });
            boss.Wait(server => server.Administration.Accounts.Any(account => account.Name == "alice"));
            boss.Do(server => server.Administration.Edit(server.Administration.Accounts.First(account => account.Name == "alice"), (made, _) => draft = made));
            boss.Wait(_ => draft is not null);
            boss.Do(_ => { draft!.Limits[1].Typed = $"{uploads}"; draft.Limits[3].Typed = speed.ToString(null, System.Globalization.CultureInfo.CurrentCulture); if (draft.CanSave) draft.Save(told => problem = told); else problem = "not to be saved"; });
            boss.Wait(_ => problem != "?");
            draft = null;
            boss.Do(server => server.Administration.Edit(server.Administration.Accounts.First(account => account.Name == "alice"), (made, _) => draft = made));
            boss.Wait(_ => draft is not null);
            Say(problem is null && boss.Thread.Ask(() => draft!.Limits[1].Typed == $"{uploads}" && draft.Limits[3].Typed == speed.ToString(null, System.Globalization.CultureInfo.CurrentCulture)), $"{about}: {uploads} at a time, {speed} KB/s, read again the same");
        }

        string Send(string name, int size)
        {
            var path = Path.Combine(folder, name);
            File.WriteAllBytes(path, System.Security.Cryptography.RandomNumberGenerator.GetBytes(size));
            alice.Do(server => server.Files.Upload([path]));
            alice.Wait(server => server.Transfers.All.Any(transfer => transfer.Name == name));
            return path;
        }
        TransferModel Of(ServerModel server, string name) => server.Transfers.All.First(transfer => transfer.Name == name);

        Part("a queue, and leaving it", () =>
        {
            Limit("a limit under 1 KB/s", 1, 0.5);
            alice.Do(server => server.Section = Section.Files);
            alice.Wait(server => server.Files.Shelf.IsLoaded);
            foreach (var name in new[] { "un.bin", "deux.bin", "trois.bin" }) { Send(name, 400_000); Thread.Sleep(300); }
            Say(alice.Wait(server => Of(server, "trois.bin").Detail == "Transfer_Queued(2)" && Of(server, "deux.bin").Detail == "Transfer_Queued(1)", 15), $"two wait, with their places: {alice.Thread.Ask(() => string.Join(", ", alice.Server.Transfers.All.Select(transfer => transfer.Detail)))}");
            alice.Do(server => Of(server, "deux.bin").Cancel.Execute(null));
            Say(alice.Wait(server => Of(server, "trois.bin").Detail == "Transfer_Queued(1)", 15), "one is given up, the other moves up");
            var watch = Stopwatch.StartNew();
            alice.Do(server => Of(server, "un.bin").Cancel.Execute(null));
            Say(alice.Wait(server => Of(server, "trois.bin").IsRunning, 30), $"the one that was being read slowly is given up, and its place is free after {watch.Elapsed.TotalSeconds:0.0} s");
            alice.Do(server => Of(server, "trois.bin").Cancel.Execute(null));
            alice.Wait(server => server.Transfers.All.All(transfer => !transfer.IsRunning));
        });

        Part("an upload for longer than two minutes", () =>
        {
            Limit("slowly", 5, 1);
            alice.Do(server => server.Transfers.ClearFinished.Execute(null));
            var watch = Stopwatch.StartNew();
            var path = Send("lent.bin", 200_000);
            Say(alice.Wait(server => Of(server, "lent.bin") is { IsFinished: true } or { HasFailed: true }, 400) && alice.Thread.Ask(() => Of(alice.Server, "lent.bin").IsFinished), $"200 KB at 1 KB/s arrive in {watch.Elapsed.TotalSeconds:0} s: {alice.Thread.Ask(() => Of(alice.Server, "lent.bin").Detail)}");
            alice.Do(server => server.Files.Reload());
            Say(alice.Wait(server => server.Files.Shelf.IsLoaded && server.Files.Entries.Any(entry => entry.Name == "lent.bin")), "it is in the folder");
            alice.Do(server => server.Files.Download([.. server.Files.Entries.Where(entry => entry.Name == "lent.bin")], downloads));
            Say(alice.Wait(_ => File.Exists(Path.Combine(downloads, "lent.bin"))) && Hash(path) == Hash(Path.Combine(downloads, "lent.bin")), "and whole");
        });

        foreach (var who in new[] { alice, bob, boss })
        {
            lock (who.Failed) Say(who.Failed.Count == 0, $"every event is of the contract{(who.Failed.Count > 0 ? ": " + string.Join("; ", who.Failed.Take(3)) : "")}");
            Say(who.Thread.Error is null, $"no error on the interface{(who.Thread.Error is { } error ? $": {error}" : "")}");
        }
        Console.WriteLine($"{faults} faults, {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}");
        return faults == 0 ? 0 : 1;
    }
}
