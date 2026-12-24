using System.Diagnostics;
using System.Security.Cryptography;
using Wired.Bridge;
using Wired.ViewModels;
using Wired.ViewModels.Demo;

namespace Wired.Tests;

/// <summary>The thread of a window that does not exist: one action after the other.</summary>
internal sealed class TrialThread : IInterfaceThread, IDisposable
{
    private readonly System.Collections.Concurrent.BlockingCollection<Action> waiting = [];
    private readonly Thread thread;
    public Exception? Error { get; private set; }

    public TrialThread()
    {
        thread = new(() => { foreach (var action in waiting.GetConsumingEnumerable()) try { action(); } catch (Exception error) { Error ??= error; } }) { IsBackground = true, Name = "interface" };
        thread.Start();
    }

    public void Post(Action action) { try { waiting.Add(action); } catch (InvalidOperationException) { } }
    public void PostAfter(TimeSpan delay, Action action) => _ = Task.Delay(delay).ContinueWith(_ => Post(action), TaskScheduler.Default);
    public void Aside(Action work, Action then) => _ = Task.Run(() => { work(); Post(then); });

    /// <summary>On that thread, and waited for.</summary>
    public T Ask<T>(Func<T> question)
    {
        using var done = new ManualResetEventSlim();
        T answer = default!;
        Exception? wrong = null;
        Post(() => { try { answer = question(); } catch (Exception error) { wrong = error; } done.Set(); });
        if (!done.Wait(30_000)) throw new TimeoutException("the interface does not answer");
        return wrong is null ? answer : throw new InvalidOperationException("on the interface", wrong);
    }

    public void Do(Action action) => Ask(() => { action(); return true; });
    public void Dispose() => waiting.CompleteAdding();
}

/// <summary>
/// "live host port folder specification": the application without its window, with the real WiredBridge.dll and a
/// real server that is thrown away afterwards. Lines that begin with "@@" ask something of who started it.
/// </summary>
internal sealed partial class LiveTrial(string host, uint port, string folder, string specification)
{
    private string Host => host;
    private uint Port => port;
    private string Folder => folder;
    private string Specification => specification;
    private int faults;

    private sealed class Person(LiveTrial trial, string login, string password, string nick, string data) : IDisposable
    {
        public TrialThread Thread { get; } = new();
        public AppModel Model { get; private set; } = null!;
        public ServerModel Server => Model.Servers[0];
        public List<string> Failed { get; } = [];
        private readonly DemoStore kept = new();
        private readonly byte[] key = RandomNumberGenerator.GetBytes(32);
        private readonly Guid id = Guid.NewGuid();

        /// <param name="isAgain">As it was closed, with what was changed since the first time.</param>
        public void Start(bool isAgain = false)
        {
            var watch = Stopwatch.StartNew();
            var bridge = new NativeBridge(new(Path.Combine(trial.Folder, data), trial.Specification, "Wired trial", "1.0", "1"), key);
            Console.WriteLine($"measure the library opens in {watch.ElapsedMilliseconds} ms");
            bridge.Received += told => { if (told is ConnectionEvent or TrustRecordedEvent) Console.WriteLine($"measure {nick}: {(told as ConnectionEvent)?.State ?? "identity"} at {watch.ElapsedMilliseconds} ms{((told as ConnectionEvent)?.Reason is { } reason ? $", {reason}" : "")}"); };
            bridge.Failed += (name, error) => { lock (Failed) Failed.Add($"{name}: {error.Message}"); };
            if (!isAgain) kept.Save([new(id, "Essai", trial.Host, trial.Port, login, nick, "", true, true)]);
            if (!isAgain) kept.Write($"server:{id:N}", System.Text.Encoding.UTF8.GetBytes(password));
            Model = Thread.Ask(() => new AppModel(bridge, kept, kept, new HistoryFiles(Path.Combine(trial.Folder, data, "Messages"), new Dpapi()), Former(Path.Combine(trial.Folder, data)), new KeyTexts(), Thread));
            Thread.Do(Model.Start);
        }

        /// <summary>The settings, as the version before the smart boards wrote them.</summary>
        private static PreferenceFile Former(string folder)
        {
            var path = Path.Combine(folder, "preferences.json");
            Directory.CreateDirectory(folder);
            if (!File.Exists(path)) File.WriteAllText(path, """{"Notifies":true,"ShowsText":true,"NotifiesPrivate":true,"NotifiesMentions":true,"ReplacesSmileys":true,"Nick":"","Status":"","Highlights":"","Trackers":[]}""");
            return new(path);
        }

        public void Stop() => Thread.Do(Model.Dispose);
        public void Do(Action<ServerModel> action) => Thread.Do(() => action(Server));

        public bool Wait(Func<ServerModel, bool> isThere, double seconds = 20)
        {
            for (var watch = Stopwatch.StartNew(); watch.Elapsed.TotalSeconds < seconds; System.Threading.Thread.Sleep(50)) if (Thread.Ask(() => isThere(Server))) return true;
            return false;
        }

        public void Dispose() { Stop(); Thread.Dispose(); }
    }

    private void Say(bool isGood, string what)
    {
        if (!isGood) faults++;
        Console.WriteLine($"{(isGood ? "ok    " : "FAULT ")} {what}");
    }

    private static string Hash(string path) { using var file = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(file)); }

    public int Run()
    {
        Directory.CreateDirectory(folder);
        var downloads = Directory.CreateDirectory(Path.Combine(folder, "downloads")).FullName;
        using var alice = new Person(this, "alice", "a é", "Alice", "alice");
        using var bob = new Person(this, "bob", "b", "Bob", "bob");
        var watch = Stopwatch.StartNew();
        alice.Start();
        Say(alice.Wait(server => server.IsOnline && server.Chats.Count > 0 && server.Chats[0].IsJoined), $"connected with the real library in {watch.ElapsedMilliseconds} ms: {alice.Thread.Ask(() => alice.Server.Encryption)}");
        Say(alice.Thread.Ask(() => alice.Server.IsIdentityNew), "the identity of the server is shown as new, and recorded");
        bob.Start();
        Say(bob.Wait(server => server.IsOnline && server.Chats is [{ IsJoined: true }, ..]), "a second person connects");
        Say(alice.Wait(server => server.Chats[0].People.Any(person => person.Nick == "Bob")), "they see each other");

        // The chat, with accents and an emoji, both ways, and a reaction
        void Talk(Person from, string text) => from.Do(server => { server.Chats[0].Draft = text; server.Chats[0].Send.Execute(null); });
        Talk(alice, "Bonjour é 日本 🍵 :)");
        Say(bob.Wait(server => server.Chats[0].Transcript.Lines.Any(line => line.Text == "Bonjour é 日本 🍵 😊" && line.Nick == "Alice")), "a message arrives whole, with its accents and emojis");
        bob.Do(server => server.Chats[0].Transcript.Lines.Last(line => line.Nick == "Alice" && line.Said is not null).Reactions!.Toggle("👍"));
        Say(alice.Wait(server => server.Chats[0].Transcript.Lines.Any(line => line.Reactions is { All: [{ Emoji: "👍", Count: 1 }] })), "a reaction comes back");

        // A private message, then a file in one
        bob.Do(server => server.WriteTo(server.Chats[0].People.Single(person => person.Nick == "Alice")));
        Say(bob.Wait(server => server.Messages.Selected is not null), "a private conversation opens");
        var note = Path.Combine(folder, "note é.txt");
        File.WriteAllText(note, "contenu é");
        bob.Do(server => { server.Messages.Selected!.Draft = "Pour toi"; server.Messages.Selected.Attach([note]); });
        Say(bob.Wait(server => server.Messages.Selected!.Files is { HasAny: true, IsSettled: true }), "a file waits beside the message");
        bob.Do(server => server.Messages.Selected!.Send.Execute(null));
        Say(alice.Wait(server => server.Messages.All.Any(talk => talk.Transcript.Lines.Any(line => line.Text == "Pour toi" && line.HasAttachments))), "the private message arrives with its file");
        alice.Do(server => server.Messages.All[0].Transcript.Lines.Last(line => line.HasAttachments).Attachments[0].Save(downloads));
        var saved = Path.Combine(downloads, "note é.txt");
        Say(alice.Wait(_ => File.Exists(saved)) && File.ReadAllText(saved) == "contenu é", "the file is saved, whole");
        Say(File.Exists(saved) && MarkOf(saved).Contains("ZoneId=3", StringComparison.Ordinal), $"it carries the mark of the web: {MarkOf(saved).ReplaceLineEndings(" ")}");

        // The boards
        alice.Do(server => server.Section = Section.Boards);
        Say(alice.Wait(server => server.Boards.Boards.Any(board => board.Path == "Essai")), "the boards are read");
        string? problem = "?";
        alice.Do(server => { server.Boards.SelectedBoard = server.Boards.Boards.First(board => board.Path == "Essai"); server.Boards.Start("Sujet é", "Premier message", server.Boards.NewFiles(), told => problem = told); });
        Say(alice.Wait(server => problem is null && server.Boards.Threads.Any(thread => thread.Subject == "Sujet é")), "a thread is written and read again");
        alice.Do(server => server.Boards.SelectedThread = server.Boards.Threads[0]);
        Say(alice.Wait(server => server.Boards.Posts.Count == 1), "it opens");
        alice.Do(server => { server.Boards.Draft = "Une réponse"; server.Boards.SendReply.Execute(null); });
        Say(alice.Wait(server => server.Boards.Posts.Count == 2 && server.Boards.Posts[1].Text == "Une réponse"), "an answer is written and shown");

        // The files, up then down
        var (large, name) = (Path.Combine(folder, "grand é.bin"), "grand é.bin");
        using (var file = File.Create(large)) for (var part = 0; part < 60; part++) file.Write(RandomNumberGenerator.GetBytes(5_000_000));
        var hash = Hash(large);
        alice.Do(server => server.Section = Section.Files);
        Say(alice.Wait(server => server.Files.Shelf.IsLoaded), "the files are read");
        watch.Restart();
        alice.Do(server => server.Files.Upload([large]));
        Say(alice.Wait(server => server.Transfers.All.Any(transfer => transfer.IsUpload && transfer.IsFinished), 180), $"300 MB are sent in {watch.Elapsed.TotalSeconds:0.0} s: {alice.Thread.Ask(() => alice.Server.Transfers.All[0].Detail)}");
        Say(alice.Wait(server => server.Files.Entries.Any(entry => entry.Name.Normalize() == name)), "the folder shows the new file by itself");

        bool IsPart(ServerModel server) => server.Transfers.All.Any(transfer => transfer is { IsUpload: false, IsRunning: true, Percent: > 2 and < 95 });
        void Fetch(Person who) => who.Do(server => server.Files.Download([.. server.Files.Entries.Where(entry => entry.Name.Normalize() == name)], downloads));
        // Paused, then resumed
        Fetch(alice);
        var isPart = alice.Wait(IsPart, 60);
        alice.Do(server => server.Transfers.All.First(transfer => !transfer.IsUpload).Pause.Execute(null));
        var isPaused = alice.Wait(server => server.Transfers.All.Any(transfer => transfer.IsPaused));
        long Partial() => Directory.GetFiles(downloads, "*.wiredpart").Select(path => new FileInfo(path).Length).DefaultIfEmpty(0).Max();
        var had = Partial();
        Say(isPart && isPaused && had is > 0 and < 300_000_000, $"a download is paused with {had / 1_000_000} MB kept");
        alice.Do(server => server.Transfers.All.First(transfer => transfer.IsPaused).Retry.Execute(null));
        var from = 0.0;
        alice.Wait(server => { from = server.Transfers.All.Where(transfer => transfer.IsRunning).Select(transfer => transfer.Percent).DefaultIfEmpty(0).First(); return from > 0 || server.Transfers.All.Any(transfer => transfer is { IsUpload: false, IsFinished: true }); }, 60);
        Say(from >= had / 3_000_000.0 - 1, $"it goes on from there: {from:0} %");
        var first = Path.Combine(downloads, name);
        Say(alice.Wait(server => server.Transfers.All.Any(transfer => transfer is { IsUpload: false, IsFinished: true }), 180) && Hash(first) == hash, "it arrives identical");

        // The server stops in the middle, then comes back
        File.Delete(first);
        alice.Do(server => server.Transfers.ClearFinished.Execute(null));
        Fetch(alice);
        isPart = alice.Wait(IsPart, 60);
        Console.WriteLine("@@stop");
        Say(isPart && alice.Wait(server => server.Transfers.All.Any(transfer => transfer.HasFailed) && !server.IsOnline, 60), $"the server stops during a download: {alice.Thread.Ask(() => $"{alice.Server.StateText} / {alice.Server.Transfers.All[0].Detail}")}");
        had = Partial();
        Console.WriteLine("@@start");
        Say(alice.Wait(server => server.IsOnline && server.Chats[0].IsJoined, 90), "it comes back by itself, and is back in the chat");
        Say(!alice.Thread.Ask(() => alice.Server.HasQuestion), "the same identity: nothing is asked");
        alice.Do(server => server.Transfers.All.First(transfer => transfer.HasFailed).Retry.Execute(null));
        Say(alice.Wait(server => server.Transfers.All.Any(transfer => transfer.IsFinished), 180) && Hash(first) == hash, $"the download goes on after {had / 1_000_000} MB, and arrives identical");

        // The application is closed in the middle, and opened again
        File.Delete(first);
        alice.Do(server => server.Transfers.ClearFinished.Execute(null));
        Say(alice.Wait(server => server.Files.Entries.Any(entry => entry.Name.Normalize() == name)), "the files are there again");
        Fetch(alice);
        isPart = alice.Wait(IsPart, 60);
        watch.Restart();
        alice.Stop();
        Say(isPart && watch.ElapsedMilliseconds < 3_000 && !File.Exists(first), $"the application closes during a download in {watch.ElapsedMilliseconds} ms");
        had = Partial();
        alice.Start();
        Say(alice.Wait(server => server.IsOnline), "it opens again");
        Say(!alice.Thread.Ask(() => alice.Server.IsIdentityNew), "the server is recognised: its identity was kept");
        Say(alice.Thread.Ask(() => alice.Server.Messages.All.Count) == 1, "the private conversation is still there");
        alice.Do(server => server.Section = Section.Files);
        alice.Wait(server => server.Files.Entries.Any(entry => entry.Name.Normalize() == name));
        Fetch(alice);
        Say(alice.Wait(server => server.Transfers.All.Any(transfer => transfer.IsFinished), 180) && Hash(first) == hash && Partial() == 0, $"the download goes on after {had / 1_000_000} MB, and arrives identical");

        foreach (var who in new[] { alice, bob })
        {
            lock (who.Failed) Say(who.Failed.Count == 0, $"every event is of the contract{(who.Failed.Count > 0 ? ": " + string.Join("; ", who.Failed.Take(3)) : "")}");
            Say(who.Thread.Error is null, $"no error on the interface{(who.Thread.Error is { } error ? $": {error}" : "")}");
        }
        using var process = Process.GetCurrentProcess();
        Console.WriteLine($"measure two applications in one program: private {process.PrivateMemorySize64 >> 20} MB, {process.Threads.Count} threads");
        Console.WriteLine($"{faults} faults, {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}");
        return faults == 0 ? 0 : 1;
    }

    private static string MarkOf(string path) { try { return File.ReadAllText(path + ":Zone.Identifier"); } catch (IOException) { return "none"; } }
}
