using System.Net;
using System.Text;
using Chaos.NaCl;
using Wired.ViewModels;

namespace Wired.Tests;

/// <summary>The list of versions, its signatures, and what is done with a new one. The keys are made for these tests and are worth nothing.</summary>
internal sealed class UpdateTests
{
    private const string Edition = "fr.read-write.Wired.Windows";

    private sealed class ThrowAwayKey(byte seed)
    {
        private readonly byte[] secret = Ed25519.ExpandedPrivateKeyFromSeed([.. Enumerable.Repeat(seed, 32)]);
        public string Public { get; } = Convert.ToBase64String(Ed25519.PublicKeyFromSeed([.. Enumerable.Repeat(seed, 32)]));
        public string Sign(byte[] data) => Convert.ToBase64String(Ed25519.Sign(data, secret));

        public byte[] Feed(string items, string edition = Edition)
        {
            var content = Encoding.UTF8.GetBytes($"""<?xml version='1.0' encoding='utf-8'?><rss xmlns:sparkle="http://www.andymatuschak.org/xml-namespaces/sparkle" version="2.0"><channel><title>Wired — é</title><sparkle:bundleIdentifier>{edition}</sparkle:bundleIdentifier>{items}</channel></rss>""" + "\n");
            return [.. content, .. Encoding.UTF8.GetBytes($"<!-- sparkle-signatures:\nedSignature: {Sign(content)}\nlength: {content.Length}\n-->\n")];
        }
    }

    private static readonly ThrowAwayKey Mine = new(7), Other = new(8);
    private static UpdateSource Source(string? key = null) => new(new("https://example.org/feed.xml"), key ?? Mine.Public);

    private static string Item(int build, string processor, string name = "", string channel = "beta", string url = "https://example.org/setup.exe", long size = 5, string signature = "AAAA", string notes = "", string least = "10.0.17763") =>
        $"""<item><title>Wired</title><sparkle:version>{build}</sparkle:version><sparkle:shortVersionString>{(name.Length > 0 ? name : $"3.0 beta {build}")}</sparkle:shortVersionString>{(channel.Length > 0 ? $"<sparkle:channel>{channel}</sparkle:channel>" : "")}<sparkle:minimumSystemVersion>{least}</sparkle:minimumSystemVersion><description>{WebUtility.HtmlEncode(notes)}</description><enclosure url="{url}" length="{size}" type="application/octet-stream" sparkle:os="windows-{processor}" sparkle:edSignature="{signature}" /></item>""";

    private static Update? Read(byte[] feed, int build = 55, string processor = "x64", bool betas = true, UpdateSource? source = null, string windows = "10.0.26100.0") => UpdateFeed.Newest(feed, source ?? Source(), build, processor, betas, Version.Parse(windows));

    private static UpdateProblem ProblemOf(Action action) { try { action(); return UpdateProblem.None; } catch (UpdateException error) { return error.Problem; } }

    public void WithoutAKeyThereIsNothing()
    {
        Check.That(UpdateSource.From("https://example.org/a.xml", "") is null && UpdateSource.From("https://example.org/a.xml", "AAAA") is null && UpdateSource.From("https://example.org/a.xml", "not a key") is null);
        Check.That(UpdateSource.From("https://example.org/a.xml", Mine.Public) is not null);
        // Over HTTPS alone; on this computer only for a trial.
        foreach (var address in new[] { "http://example.org/a.xml", "http://127.0.0.1:80/a.xml", "file:///c:/a.xml", "https://me:word@example.org/", "", "a" }) Check.That(UpdateSource.From(address, Mine.Public) is null, address);
        Check.That(UpdateSource.From("http://127.0.0.1:80/a.xml", Mine.Public, isTrial: true) is { } trial && !trial.Accepts(new("http://example.org/")) && !trial.Accepts(new("http://127.0.0.1.example.org/")));
        Check.That(UpdateSource.Of(typeof(UpdateTests).Assembly) is null);
    }

    public void OnlyWhatIsSignedIsRead()
    {
        var good = Mine.Feed(Item(56, "x64"));
        Check.Same(56, Read(good)!.Build);
        Check.Same(UpdateProblem.NotSigned, ProblemOf(() => Read(Other.Feed(Item(56, "x64")))));
        Check.Same(UpdateProblem.NotSigned, ProblemOf(() => Read(good, source: Source(Other.Public))));
        Check.Same(UpdateProblem.NotSigned, ProblemOf(() => Read(Encoding.UTF8.GetBytes("<rss><channel>" + Item(56, "x64") + "</channel></rss>"))));
        Check.Same(UpdateProblem.NotSigned, ProblemOf(() => Read([])));
        // The list of another application, signed with the same key.
        Check.Same(UpdateProblem.NotSigned, ProblemOf(() => Read(Mine.Feed(Item(56, "x64"), "fr.read-write.Wired3"))));
        // One letter changed, wherever it is before the signature; and the signature itself.
        for (var at = 0; at < good.Length; at += 7)
        {
            var bad = (byte[])good.Clone();
            bad[at] ^= 1;
            var problem = ProblemOf(() => Read(bad));
            Check.That(problem != UpdateProblem.None || at > good.Length - 8, $"{at} of {good.Length}: {problem}");
        }
        // Cut, or with something after another signature.
        for (var at = 0; at < good.Length - 8; at += 11) Check.That(ProblemOf(() => Read(good[..at])) != UpdateProblem.None, $"{at}");
        Check.That(ProblemOf(() => Read([.. good, .. Other.Feed(Item(99, "x64"))])) == UpdateProblem.NotSigned);
        Check.That(ProblemOf(() => Read(new byte[UpdateFeed.Largest + 1])) == UpdateProblem.Unreadable);
    }

    public void TheNewestForThisComputer()
    {
        var feed = Mine.Feed(Item(60, "arm64") + Item(58, "x64", channel: "") + Item(59, "x64") + Item(57, "x64") + Item(61, "x64", least: "10.0.99999"));
        Check.Same(59, Read(feed)!.Build);
        Check.Same(60, Read(feed, processor: "arm64")!.Build);
        Check.Same(58, Read(feed, betas: false)!.Build);
        Check.Same(61, Read(feed, windows: "10.0.99999.1")!.Build);
        // The same, or an older one: never.
        Check.That(Read(feed, build: 59) is null && Read(feed, build: 70) is null && Read(feed, processor: "x86") is null && Read(Mine.Feed("")) is null);
        // Another channel is not ours, and no processor is guessed.
        Check.That(Read(Mine.Feed(Item(99, "x64", channel: "nightly") + Item(98, "", channel: "") + Item(97, "x64 "))) is null);
        Check.That(Read(feed) is { IsBeta: true, Name: "3.0 beta 59" });
    }

    public void AnEntryThatIsNotSafeIsRefused()
    {
        foreach (var bad in new[] { Item(56, "x64", url: "http://example.org/a.exe"), Item(56, "x64", url: "file:///c:/a.exe"), Item(56, "x64", url: "a.exe"), Item(56, "x64", size: 0), Item(56, "x64", size: 600_000_000), Item(56, "x64", signature: "") })
            Check.Same(UpdateProblem.Unreadable, ProblemOf(() => Read(Mine.Feed(bad))), bad);
        Check.Same(UpdateProblem.Unreadable, ProblemOf(() => Read(Mine.Feed("<item>"))));
        Check.That(!UpdateFeed.IsSigned(Mine.Public, "", [1]) && !UpdateFeed.IsSigned(Mine.Public, "AAAA", [1]) && !UpdateFeed.IsSigned("", Mine.Sign([1]), [1]) && UpdateFeed.IsSigned(Mine.Public, Mine.Sign([1]), [1]));
    }

    public void TheNotesAreWords()
    {
        var notes = UpdateFeed.NotesOf("""<style>p{}</style><h2>Titre</h2><ul><li><strong>Gras</strong> et <code>c</code> <a href="https://example.org/x">lien</a></li><li><a href="javascript:alert(1)">non</a><a href="http://example.org">non plus</a><script>alert(1)</script></li></ul><p>Fin &amp; é</p>""");
        Check.Same("True,False,False,False", string.Join(',', notes.Select(note => note.IsTitle)));
        Check.Same("Titre|Gras et c lien|nonnon plus|Fin & é", string.Join('|', notes.Select(note => string.Concat(note.Pieces.Select(piece => piece.Text)))));
        Check.Same("https://example.org/x", notes.SelectMany(note => note.Pieces).Single(piece => piece.Link is not null).Link!.AbsoluteUri);
        Check.Same("<p>un & deux", UpdateFeed.NotesOf("<p>un & deux").Single().Pieces.Single().Text);
        Check.Same(0, UpdateFeed.NotesOf("").Count);
    }

    // What is done with it

    private sealed class Web : IUpdateWeb
    {
        public byte[] Feed = [], File = [];
        public UpdateProblem Problem;
        public bool Waits;
        public Task<byte[]> Get(UpdateSource source, Uri address, int most, CancellationToken end) => Problem is 0 ? Task.FromResult(Feed) : throw new UpdateException(Problem);
        public async Task Download(UpdateSource source, Uri address, string path, long size, Action<long> progress, CancellationToken end)
        {
            progress(size / 2);
            if (Waits) await Task.Delay(-1, end);
            if (Problem is not 0) throw new UpdateException(Problem);
            await System.IO.File.WriteAllBytesAsync(path, File, end);
            progress(size);
        }
    }

    private sealed class Host : IUpdateHost
    {
        public bool IsInstalled { get; set; } = true;
        public bool CanClose = true, CanRun = true;
        public string? Ran;
        public bool WasHeld, Closed;
        public Uri? Page;
        public Task<bool> MayClose() => Task.FromResult(CanClose);
        public bool Run(string installer)
        {
            Ran = installer;
            // Neither changed nor replaced between the check and the start.
            try { using var _ = new FileStream(installer, FileMode.Open, FileAccess.Write, FileShare.ReadWrite); } catch (IOException) { WasHeld = true; }
            return CanRun;
        }
        public void Close() => Closed = true;
        public void OpenPage(Uri page) => Page = page;
    }

    private static readonly byte[] Installer = Encoding.UTF8.GetBytes("this is not really an installer");

    private static void Trial(Action<Stage, Updates, Web, Host, string, Action<Func<bool>, string>> act)
    {
        var folder = Directory.CreateTempSubdirectory("wired-updates é ");
        try
        {
            using var stage = new Stage();
            var (web, host) = (new Web { File = Installer, Feed = Mine.Feed(Item(56, "x64", size: Installer.Length, signature: Mine.Sign(Installer), notes: "<p>Neuf</p>")) }, new Host());
            using var updates = new Updates(stage.Model, Source(), web, host, folder.FullName, 55, "x64", isBeta: true, stage.Clock);
            // The work is done aside, and comes back on the thread of the tests.
            void Until(Func<bool> isThere, string what) { for (var turn = 0; turn < 500 && !isThere(); turn++) { Thread.Sleep(10); stage.Thread.Run(); } Check.That(isThere(), $"{what}: {updates.State} {updates.Problem}"); }
            act(stage, updates, web, host, folder.FullName, Until);
        }
        finally { folder.Delete(recursive: true); }
    }

    public void FromTheClickToTheInstaller() => Trial((stage, updates, web, host, folder, until) =>
    {
        updates.Install.Execute(null);
        Check.Same(UpdateState.Idle, updates.State);
        updates.Check.Execute(null);
        until(() => updates.State == UpdateState.Available, "found");
        Check.That(updates.Text == "Update_Available(3.0 beta 56)" && host.Ran is null && updates.Found!.Notes.Count == 1, "nothing without a click");
        updates.Install.Execute(null);
        until(() => host.Closed, "installed");
        Check.That(host is { WasHeld: true, Ran: { } ran } && Path.GetFileName(ran) == "Wired-56-setup.exe" && ran.StartsWith(folder, StringComparison.Ordinal) && File.ReadAllBytes(ran).SequenceEqual(Installer));
        // The next start takes it away.
        updates.Start();
        Check.Same(0, Directory.GetFileSystemEntries(folder).Length);
    });

    public void WhatIsNotWhatWasSignedIsNotRun() => Trial((stage, updates, web, host, folder, until) =>
    {
        updates.Check.Execute(null);
        until(() => updates.State == UpdateState.Available, "found");
        void Fails(UpdateProblem problem)
        {
            updates.Install.Execute(null);
            until(() => updates.State == UpdateState.Failed, problem.ToString());
            Check.That(updates.Problem == problem && host.Ran is null && Directory.GetFileSystemEntries(folder).Length == 0 && updates.Text == $"Update_Problem_{problem}", $"{updates.Problem}");
        }
        web.File = [.. Installer[..^1], (byte)'!'];
        Fails(UpdateProblem.NotSigned);
        web.File = Installer[..^1];
        Fails(UpdateProblem.WrongSize);
        web.File = [.. Installer, 0];
        Fails(UpdateProblem.WrongSize);
        web.File = Installer;
        foreach (var problem in new[] { UpdateProblem.DiskFull, UpdateProblem.Unreachable, UpdateProblem.CannotWrite }) { web.Problem = problem; Fails(problem); }
        // It can be tried again.
        web.Problem = 0;
        updates.Install.Execute(null);
        until(() => host.Closed, "installed");
    });

    public void GivingUp() => Trial((stage, updates, web, host, folder, until) =>
    {
        updates.Check.Execute(null);
        until(() => updates.State == UpdateState.Available, "found");
        web.Waits = true;
        updates.Install.Execute(null);
        until(() => updates.Percent > 0, "under way");
        Check.That(updates.Cancel.CanExecute(null) && !updates.Check.CanExecute(null) && !updates.Install.CanExecute(null));
        updates.Cancel.Execute(null);
        until(() => updates.State == UpdateState.Available, "given up");
        Check.That(host.Ran is null && updates.Percent == 0);
        // The user keeps Wired open, for a transfer.
        (web.Waits, host.CanClose) = (false, false);
        updates.Install.Execute(null);
        until(() => updates.State == UpdateState.Available && !Directory.EnumerateFileSystemEntries(folder).Any(), "kept open");
        Check.That(host is { Ran: null, Closed: false });
        // Windows does not let it start.
        (host.CanClose, host.CanRun) = (true, false);
        updates.Install.Execute(null);
        until(() => updates.State == UpdateState.Failed, "refused");
        Check.That(updates.Problem == UpdateProblem.CannotStart && !host.Closed);
    });

    public void AFolderThatWasExtracted() => Trial((stage, updates, web, host, folder, until) =>
    {
        host.IsInstalled = false;
        updates.Check.Execute(null);
        until(() => updates.State == UpdateState.Available, "found");
        updates.Install.Execute(null);
        Check.That(updates.IsPortable && host.Page == Updates.Page && host.Ran is null && updates.State == UpdateState.Available);
    });

    public void OnceADay() => Trial((stage, updates, web, host, folder, until) =>
    {
        var offered = new List<int>();
        updates.Offered += update => offered.Add(update.Build);
        updates.Start();
        stage.Thread.Advance(30);
        Check.Same(null, stage.Model.Preferences.LastUpdateCheck);
        stage.Thread.Advance(31);
        until(() => updates.State == UpdateState.Available, "by itself");
        Check.That(offered.SequenceEqual([56]) && stage.Model.Preferences.LastUpdateCheck is { } first && first == stage.Clock.GetUtcNow());
        // What was offered is not offered again as long as Wired is open.
        var before = stage.Model.Preferences.LastUpdateCheck;
        stage.Thread.Advance(3_600 * 20);
        Thread.Sleep(50); stage.Thread.Run();
        Check.Same(before, stage.Model.Preferences.LastUpdateCheck);
        stage.Thread.Advance(3_600 * 5);
        until(() => stage.Model.Preferences.LastUpdateCheck != before, "the next day");
        Check.Same(1, offered.Count);
        // What fails by itself says nothing.
        web.Problem = UpdateProblem.Unreachable;
        stage.Thread.Advance(3_600 * 25);
        until(() => updates.State == UpdateState.Idle, "silent");
        // Turned off, only a click looks.
        web.Problem = 0;
        updates.IsAutomatic = false;
        var last = stage.Model.Preferences.LastUpdateCheck;
        stage.Thread.Advance(3_600 * 100);
        Thread.Sleep(50); stage.Thread.Run();
        Check.That(stage.Model.Preferences is { ChecksUpdates: false } && stage.Model.Preferences.LastUpdateCheck == last);
    });

    // The network

    /// <summary>A server of a few lines: that of Windows asks for the rights of an administrator.</summary>
    private static void Served(Action<string, string, Stream> answer, Action<UpdateWeb, UpdateSource, Uri> act)
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = Task.Run(async () =>
        {
            while (true)
                try
                {
                    using var client = await listener.AcceptTcpClientAsync();
                    using var stream = client.GetStream();
                    var (asked, one) = (new StringBuilder(), new byte[1]);
                    while (!asked.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal) && await stream.ReadAsync(one) > 0) asked.Append((char)one[0]);
                    if (asked.Length > 0) answer(asked.ToString().Split(' ')[1], asked.ToString(), stream);
                }
                catch (Exception error) when (error is IOException or ObjectDisposedException or System.Net.Sockets.SocketException) { if (error is not IOException) return; }
        });
        using var web = new UpdateWeb();
        act(web, new(new($"http://127.0.0.1:{port}/feed"), Mine.Public, IsTrial: true), new($"http://127.0.0.1:{port}/"));
        listener.Stop();
    }

    public void WhatComesFromTheNetwork()
    {
        string? told = null;
        Served((path, request, stream) =>
        {
            told ??= request;
            void Send(string head, byte[]? data = null) { stream.Write(Encoding.ASCII.GetBytes($"HTTP/1.1 {head}\r\nConnection: close\r\n\r\n")); stream.Write(data ?? []); }
            switch (path)
            {
                case "/ok": Send($"200 OK\r\nContent-Length: {Installer.Length}", Installer); break;
                case "/moved": Send("302 Found\r\nLocation: /ok\r\nContent-Length: 0"); break;
                case "/away": Send("302 Found\r\nLocation: http://example.org/ok\r\nContent-Length: 0"); break;
                case "/turn": Send("302 Found\r\nLocation: /turn\r\nContent-Length: 0"); break;
                case "/cut": Send($"200 OK\r\nContent-Length: {Installer.Length}", Installer[..5]); break;
                case "/endless": Send("200 OK"); for (var turn = 0; turn < 10_000; turn++) stream.Write(new byte[1_000]); break;
                default: Send("404 Not Found\r\nContent-Length: 0"); break;
            }
        }, (web, source, root) =>
        {
            byte[] Get(string path) => web.Get(source, new(root, path), 1_000, default).GetAwaiter().GetResult();
            Check.That(Get("ok").SequenceEqual(Installer) && Get("moved").SequenceEqual(Installer));
            Check.That(told!.Contains("User-Agent: Wired", StringComparison.Ordinal) && !told.Contains(Environment.MachineName, StringComparison.OrdinalIgnoreCase) && !told.Contains("Cookie", StringComparison.Ordinal) && told.Trim().Split('\n').Length <= 4, told);
            foreach (var (path, problem) in new[] { ("away", UpdateProblem.Unreachable), ("turn", UpdateProblem.Unreachable), ("none", UpdateProblem.Unreachable), ("endless", UpdateProblem.WrongSize) }) Check.Same(problem, ProblemOf(() => Get(path)), path);
            var folder = Directory.CreateTempSubdirectory("wired-web é ");
            try
            {
                UpdateProblem Fetch(string path, long size) => ProblemOf(() => web.Download(source, new(root, path), Path.Combine(folder.FullName, Guid.NewGuid().ToString()), size, _ => { }, default).GetAwaiter().GetResult());
                Check.Same(UpdateProblem.None, Fetch("ok", Installer.Length));
                Check.Same(UpdateProblem.WrongSize, Fetch("ok", Installer.Length + 1));
                Check.Same(UpdateProblem.WrongSize, Fetch("ok", Installer.Length - 1));
                Check.That(Fetch("cut", Installer.Length) is UpdateProblem.Unreachable or UpdateProblem.WrongSize);
                // More than any disk holds: said before anything is fetched.
                Check.Same(UpdateProblem.DiskFull, Fetch("ok", 1L << 43));
            }
            finally { folder.Delete(recursive: true); }
        });
    }
}
