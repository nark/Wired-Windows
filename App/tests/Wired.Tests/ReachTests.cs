using Wired.Bridge;
using Wired.ViewModels;
using Wired.ViewModels.Demo;

namespace Wired.Tests;

/// <summary>Servers one passes by, addresses that come from elsewhere, trackers, and what is remembered of the errors.</summary>
internal sealed class ReachTests
{
    private static ServerModel Last(Stage stage) => stage.Model.Servers[^1];

    public void AServerThatIsNotKept()
    {
        var store = new DemoStore();
        using var stage = new Stage(store: store);
        Check.That(!stage.Model.ConnectOnly(new() { Address = "pas une adresse !" }));
        Check.That(stage.Model.ConnectOnly(new() { Address = "new.example:4999", Login = "zoe", Password = "secret", ConnectsAtStart = true }));
        var server = Last(stage);
        Check.That(server is { IsTemporary: true, State: ServerState.Connecting } && stage.Model.Selected == server && !server.Saved.ConnectsAtStart);
        Check.That(store.Servers.Count == 4 && store.Read(server.Saved.SecretName) is null, "nothing of it is written");
        // A private message, which the server keeps for the user as long as nobody says that it is saved.
        void Tell(BridgeEvent told) { stage.Bridge.Tell(server.Session, told); stage.Thread.Run(); }
        Tell(new ConnectionEvent("online", "x", 0, 0));
        Tell(new ConversationEvent("c", "Bob", "absent", "bob"));
        Tell(new ConversationMessageEvent("c", "m", "Bob", "laissé", false, 1, true, true, true, []));
        Check.That(server.Messages.All.Single().Preview == "laissé" && store.Conversations(server.Saved.Id).Count == 0 && stage.Count<MessageSavedCommand>() == 0);
        stage.Model.Preferences = stage.Model.Preferences with { FoldedBoards = [$"{server.Saved.Id:N}/Secret", "other/a"], KnownChats = [$"{server.Saved.Id:N}/1/Secret"] };
        Check.That(stage.Model.Preferences.FoldedBoards.Count == 2 && store.Preferences.FoldedBoards.Single() == "other/a" && store.Preferences.KnownChats.Count == 0);
        stage.Model.KeepOrder();
        Check.Same(4, store.Servers.Count);
        // The same again: the one that is there.
        stage.Model.ConnectOnly(new() { Address = "NEW.example:4999", Login = "zoe" });
        Check.Same(5, stage.Model.Servers.Count);

        stage.Model.Keep(server);
        Check.Same(2, store.Preferences.FoldedBoards.Count);
        Check.That(!server.IsTemporary && server.IsOnline && store.Servers.Count == 5 && store.Read(server.Saved.SecretName) is not null);
        Check.Same("laissé", store.Conversations(server.Saved.Id).Single().Messages.Single().Text);
        stage.Model.ConnectOnly(new() { Address = "other.example" });
        stage.Model.Leaving(null);
        Check.That(store.Servers.Count == 5 && store.Preferences.LastServer is null);
        // Added by hand while it is there: the same one, kept.
        stage.Model.Save(new() { Address = "other.example", Name = "Choisi", Password = "z" });
        Check.That(stage.Model.Servers.Count == 6 && Last(stage) is { IsTemporary: false, Name: "Choisi" } && store.Servers.Count == 6 && store.Read(Last(stage).Saved.SecretName) is not null);
        stage.Model.Remove(Last(stage));
        Check.Same(5, stage.Model.Servers.Count);
    }

    public void OnlyAServerAndAFileAreReadInAnAddress()
    {
        Check.Same(new WiredLink("a.example", 4871, null, false), WiredLink.Parse("wired://A.example/"));
        Check.Same(new WiredLink("a.example", 4999, "/Été/a b.txt", false), WiredLink.Parse("wired://a.example:4999/%C3%89t%C3%A9//a%20b.txt"));
        Check.Same(new WiredLink("a.example", 4871, "/x", true), WiredLink.Parse("wired://someone:secret@a.example/x"));
        Check.Same(new WiredLink("a.example", 4871, null, true), WiredLink.Parse("wired://a.example/?cipher=none&trust=any"));
        Check.Same(new WiredLink("", 4871, "/x", false), WiredLink.Parse("wired:///x"));
        // What climbs is brought back to the top, and what is shown is what is fetched.
        Check.Same("/x", WiredLink.Parse("wired://a.example/%2e%2e/%2E%2E/x")?.Path);
        // A name in Cyrillic letters is shown as the network writes it.
        Check.That(WiredLink.Parse("wired://\u0430pple.example/") is { } odd && odd.Host.StartsWith("xn--", StringComparison.Ordinal));
        foreach (var bad in new[] { "", "wired://", "wired:///", "http://a.example/", "wired:a", "wired://[::1]/", "wired://a.example:0/", "wired://a.example:99999/", "wired://a.example/a%2F..%2Fb", "wired://a.example/gpj%E2%80%AEtxt.exe", "wired://a.example/a%0Ab", "wired://a.example/a%00", "wired://a b/", "wired://a.example/" + new string('a', 5_000) })
            Check.Same(null, WiredLink.Parse(bad), bad.Length > 60 ? "long" : bad);
        Check.Same("wired://a.example/", LinkProgram.AddressIn(["--open", "wired://a.example/"]));
        foreach (var bad in new[] { new[] { "--open" }, ["--open", "wired://a.example/", "--pictures"], ["--open", "--demo"], ["wired://a.example/"], [] }) Check.Same(null, LinkProgram.AddressIn(bad));
    }

    public void NothingIsDoneBeforeTheUserAccepts()
    {
        using var stage = new Stage();
        LinkRequest? asked = null;
        stage.Model.LinkAsked += request => asked = request;
        var known = stage.Model.Servers[2];
        stage.Model.Follow($"wired://someone:secret@{known.Saved.Host}/x.txt");
        Check.That(asked is not null && known.State == ServerState.Offline && stage.Bridge.Opened.Count == 0, "neither connected nor fetched");
        Check.That(asked!.Lines.Any(line => line.Value == known.Name) && asked.Lines.Any(line => line.Value == "/x.txt") && asked.Notes.Contains("Link_More", StringComparison.Ordinal) && !asked.CanAdd);
        // A second one does not take its place, nor open another question.
        var first = asked;
        stage.Model.Follow("wired://other.example/");
        Check.That(asked == first);
        first.Refuse();
        Check.That(stage.Bridge.Opened.Count == 0 && stage.Model.Link is null);
        stage.Model.Follow("wired://new.example:4999/");
        Check.That(asked != first && asked is { CanAdd: true, HasFile: false } && asked.Notes.Contains("Link_Beware", StringComparison.Ordinal) && asked.Lines[0].Value == "new.example:4999");
        Check.That(asked!.Add() is { Address: "new.example:4999", Login: "", Password: "" } && stage.Model.Servers.Count == 4);
        stage.Model.Follow("wired://zoe:z@new.example/");
        asked.Accept("D");
        Check.That(Last(stage) is { IsTemporary: true, State: ServerState.Connecting } && stage.Bridge.Opened.Single() is { Host: "new.example", Login: "guest", Forgets: null, Tuning: null }, "as a visitor, with nothing of the address but its place");
        // On the server that is on screen; and without one, it says so.
        asked = null;
        string? said = null;
        stage.Model.Told += (text, _) => said = text;
        stage.Model.Follow("wired:///x");
        Check.That(asked is null && said == "Link_Nowhere");
        stage.Model.Follow("wired://a b");
        Check.Same("Link_Invalid", said);
    }

    public void AFileThatAnAddressPointsTo()
    {
        using var stage = new Stage();
        LinkRequest? asked = null;
        stage.Model.LinkAsked += request => asked = request;
        stage.Model.Follow($"wired://{stage.Server.Saved.Host}/D/a.txt");
        asked!.Accept("C:\\T");
        stage.Online();
        Check.That(stage.Server.Section == Section.Files && stage.Sent<FilesListCommand>().Path == "/D");
        stage.Tell(new FilesEvent("/D", [new("/D/a.txt", "a.txt", "file", 10, 0, true, true), new("/D/b", "b", "folder", 0, 2, true, true)], true, true, false));
        Check.That(stage.Sent<TransferDownloadCommand>() is { Path: "/D/a.txt", Folder: "C:\\T" });
        // Already there, with nothing to fetch: it only comes on screen.
        stage.Model.Selected = stage.Model.Servers[1];
        asked = null;
        stage.Model.Follow($"wired://{stage.Server.Saved.Host}/");
        Check.That(asked is null && stage.Model.Selected == stage.Server);
        // A folder is shown, and not taken whole.
        stage.Model.Follow("wired:///D/b");
        asked!.Accept("C:\\T");
        stage.Tell(new FilesEvent("/D", [new("/D/a.txt", "a.txt", "file", 10, 0, true, true), new("/D/b", "b", "folder", 0, 2, true, true)], true, true, false));
        Check.Same(1, stage.Count<TransferDownloadCommand>());
        // The server came back too late: nothing comes by surprise.
        stage.Server.Disconnect.Execute(null);
        stage.Model.Follow($"wired://{stage.Server.Saved.Host}/D/a.txt");
        asked.Accept("C:\\T");
        stage.Clock.Advance(TimeSpan.FromMinutes(5));
        stage.Online();
        stage.Tell(new FilesEvent("/D", [new("/D/a.txt", "a.txt", "file", 10, 0, true, true)], true, true, false));
        Check.Same(1, stage.Count<TransferDownloadCommand>());
    }

    /// <summary>It was not there when it was asked for. Put there and shown by the user the next day, it is only shown.</summary>
    public void AFileThatWasMissingDoesNotComeAnotherDay()
    {
        using var stage = new Stage();
        LinkRequest? asked = null;
        stage.Model.LinkAsked += request => asked = request;
        stage.Online();
        stage.Model.Follow("wired:///D/a.txt");
        asked!.Accept("C:\\T");
        stage.Tell(new FilesEvent("/D", [], true, true, false));
        stage.Clock.Advance(TimeSpan.FromHours(20));
        stage.Server.Files.Reveal("/D/a.txt");
        stage.Tell(new FilesEvent("/D", [new("/D/a.txt", "a.txt", "file", 10, 0, true, true)], true, true, false));
        Check.Same(0, stage.Count<TransferDownloadCommand>());
    }

    /// <summary>What did not work with a server one only passes by is shown, and its name is not written.</summary>
    public void NoNameOfAPassingServerIsWritten()
    {
        var folder = Directory.CreateTempSubdirectory("wired-tests-");
        try
        {
            var path = Path.Combine(folder.FullName, "errors");
            using (var stage = new Stage())
            {
                stage.Model.Errors.Keep(path, new Dpapi());
                stage.Model.ConnectOnly(new() { Address = "passing.example" });
                Last(stage).Say("one");
                stage.Server.Say("two");
                Check.Same("two one", string.Join(' ', stage.Model.Errors.Shown.Select(line => line.Text)));
            }
            using var again = new Stage();
            again.Model.Errors.Keep(path, new Dpapi());
            Check.Same("two", string.Join(' ', again.Model.Errors.Shown.Select(line => line.Text)));
        }
        finally { folder.Delete(true); }
    }

    private sealed class Table : ILinkRegistry
    {
        public string? Command { get; set; }
        /// <summary>For everyone on this computer.</summary>
        public string? Common { get; set; }
        public string? Effective => Command ?? Common;
        public bool Refuses { get; set; }
        public bool Set(string? command) { if (Refuses) return false; Command = command; return true; }
    }

    public void TheProgramOfTheAddressesIsGivenBack()
    {
        var table = new Table();
        var program = new LinkProgram(table, "C:\\é x\\Wired.exe");
        Check.Same("\"C:\\é x\\Wired.exe\" --open \"%1\"", program.Command);
        Check.That(!program.IsOn && program.TurnOn("") == "" && program.IsOn);
        Check.That(program.TurnOff("") && table.Command is null);
        table.Command = "\"C:\\Autre.exe\" %1";
        var former = program.TurnOn("");
        Check.That(former == "\"C:\\Autre.exe\" %1" && program.IsOn && program.TurnOn(former) == former);
        // The folder was moved.
        var moved = new LinkProgram(table, "D:\\Wired.exe");
        moved.Refresh();
        Check.That(moved.IsOn && moved.TurnOff(former!) && table.Command == former);
        // Another program was chosen since: it is not ours to change.
        moved.Refresh();
        Check.That(moved.TurnOff("") && table.Command == former);
        table.Refuses = true;
        Check.Same(null, moved.TurnOn(""));
    }

    public void AnAddressGoesFromOneWiredToTheOther()
    {
        var name = $"Wired.test.{Guid.NewGuid():N}";
        var heard = new System.Collections.Concurrent.BlockingCollection<string>();
        Check.That(!new LinkDoor(name).Give("wired://a.example/"), "nobody is there");
        using var door = new LinkDoor(name);
        Check.That(door.Listen(heard.Add) && !new LinkDoor(name).Listen(heard.Add), "only one listens");
        foreach (var address in new[] { "wired://a.example/%C3%A9", "--demo", new string('x', 40_000), "wired://b.example/" }) new LinkDoor(name).Give(address);
        Check.That(heard.TryTake(out var first, 5_000) && first == "wired://a.example/%C3%A9");
        Check.That(heard.TryTake(out var second, 5_000) && second == "wired://b.example/" && !heard.TryTake(out _, 200), "only addresses go through");
    }

    /// <summary>Started twice: the second one rings, and the first one comes in front.</summary>
    public void OneWiredAtATime()
    {
        var name = $"Wired.test.{Guid.NewGuid():N}";
        using (var first = new SinglePresence(name))
        {
            using var second = new SinglePresence(name);
            Check.That(first.IsFirst && !second.IsFirst);
            using var rung = new SemaphoreSlim(0);
            using var bell = new LinkDoor(name);
            Check.That(bell.Listen(said => { Check.Same("", said); rung.Release(); }, isAddress: false));
            Check.That(new LinkDoor(name).Give("front") && rung.Wait(5_000) && new LinkDoor(name).Give("front") && rung.Wait(5_000), "each time");
        }
        using var later = new SinglePresence(name);
        Check.That(later.IsFirst, "the other one ended");
    }

    public void AnotherVersionOfTheProtocolIsSaid()
    {
        using var stage = new Stage();
        stage.Online();
        Check.That(!stage.Server.ShowsProtocol && stage.Server.Protocol == "" && !stage.Server.HasFingerprint && stage.Server.IdentityText == "Identity_None");
        ServerEvent Told(string theirs, bool isOld = false) => new("X", "", "1", "macOS 26 (arm64)", 3, 5_000, 0, "c", true, 1, false, null, theirs, "3.4", isOld, "abcdef01", "");
        stage.Tell(Told("3.4"));
        Check.That(!stage.Server.ShowsProtocol && stage.Server is { Protocol: "3.4", SystemText: "macOS 26 (arm64)", Fingerprint: "abcd ef01", HasPostQuantumFingerprint: false, IdentityText: "Identity_Verified", HasOlderKeys: false });
        stage.Tell(Told("3.1", true));
        Check.That(stage.Server is { ShowsProtocol: true, HasNews: true, HasOlderKeys: true, Protocol: "Protocol_Both(3.1,3.4)", ProtocolText: "Protocol_Other(3.1,3.4)" });
        stage.Server.ShowsProtocol = false;
        stage.Tell(Told("3.1", true));
        Check.That(!stage.Server.ShowsProtocol, "closed, it stays so");
    }

    public void WhatDidNotWorkIsRemembered()
    {
        var folder = Directory.CreateTempSubdirectory("wired-tests-");
        try
        {
            var path = Path.Combine(folder.FullName, "errors");
            using (var stage = new Stage())
            {
                stage.Model.Errors.Keep(path, new Turned());
                Check.Same("Errors_None", stage.Model.Errors.Text);
                stage.Online();
                stage.Server.Say("un premier");
                stage.Server.Say("un premier");
                stage.Clock.Advance(TimeSpan.FromSeconds(2));
                for (var attempt = 1u; attempt < 5; attempt++) stage.Tell(new ConnectionEvent("waiting", "x", attempt, 2, "lost"));
                stage.Tell(new ConnectionEvent("stopped", "x", 0, 0, "user"));
                stage.Tell(new TransferEvent(9, false, "a", "failed", 0, 0, 0, 0, "", "", "disk_full"));
                var errors = stage.Model.Errors;
                Check.Same("Reason_lost|un premier", string.Join('|', errors.Shown.Select(line => line.Text)));
                Check.Same(stage.Server.Name, errors.Shown[0].Server);
                errors.Search = "PREMIER";
                Check.Same(1, errors.Shown.Count);
                errors.Search = "zzz";
                Check.That(errors.Text!.StartsWith("Filter_Hides", StringComparison.Ordinal));
                for (var index = 0; index < 600; index++) stage.Server.Say($"{index}");
                errors.Search = "";
                Check.Same(500, errors.Shown.Count);
            }
            Check.That(!File.ReadAllText(path).Contains("Reason", StringComparison.Ordinal), "closed for this account");
            using var again = new Stage();
            again.Model.Errors.Keep(path, new Turned());
            Check.That(again.Model.Errors.Shown.Count == 500 && again.Model.Errors.Shown[0].Text == "599");
            again.Clock.Advance(TimeSpan.FromDays(40));
            using var later = new Stage();
            later.Clock.Advance(TimeSpan.FromDays(40));
            later.Model.Errors.Keep(path, new Turned());
            Check.Same(0, later.Model.Errors.Shown.Count);
            again.Model.Errors.Clear();
            again.Thread.Advance(6);
            Check.That(!File.Exists(path));
            File.WriteAllText(path, "abîmé");
            later.Model.Errors.Keep(path, new Turned());
        }
        finally { folder.Delete(recursive: true); }
    }

    private sealed class Turned : ISealer
    {
        public byte[]? Seal(string purpose, ReadOnlySpan<byte> content) { var turned = content.ToArray(); Array.Reverse(turned); return turned; }
        public byte[]? Open(string purpose, byte[] closed) => Seal(purpose, closed);
    }

    // The words and the signs of the user

    public void WatchedWordsEachWithAColour()
    {
        using var stage = new Stage();
        var table = new WatchedTable(stage.Model).Read();
        var (first, second) = (table.Add(), table.Add());
        Check.That(first.Color != second.Color && stage.Store.Preferences.WatchedWords.Count == 0, "one without a word is not kept");
        (first.Word, second.Word, second.Color) = (" ail ", "AIL", WatchColor.Red);
        Check.Same("ail", stage.Store.Preferences.WatchedWords.Single().Word);
        second.Word = "oignon";
        Check.Same("ail Blue|oignon Red", string.Join('|', stage.Store.Preferences.WatchedWords.Select(word => $"{word.Word} {word.Color}")));
        table.Remove(first);
        Check.That(new WatchedTable(stage.Model).Read().Rows.Single() is { Word: "oignon", Color: WatchColor.Red });
        // The text stays easy to read on each of them, and the edge is seen beside the ground.
        foreach (var ground in WatchTint.Grounds) Check.That(ground.Light.Contrast(new(0.1, 0.1, 0.1)) >= 7 && ground.Dark.Contrast(Rgb.White) >= 7);
        foreach (var edge in WatchTint.Edges) Check.That(edge.Light.Contrast(Rgb.White) >= 3 && edge.Dark.Contrast(new(0.196, 0.196, 0.196)) >= 3);
    }

    public void SignsOfOnesOwn()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        string Sent(string typed) { chat.Draft = typed; chat.Send.Execute(null); stage.Answer(); return stage.Sent<ChatSayCommand>().Text; }
        var table = new SmileyTable(stage.Model).Read();
        Check.That(table.Rows.Count == 8 && !table.IsChanged);
        var row = table.Add();
        (row.Sign, row.Emoji) = ("(ail)", "🧄");
        Check.That(table.IsChanged && Sent("oui (ail) :)") == "oui 🧄 😊");
        row.Sign = "a b";
        Check.That(table.Problem(row) == "Smiley_NoSpace" && Sent("(ail)") == "(ail)");
        row.Sign = "/ail";
        Check.Same("Smiley_NotThis", table.Problem(row));
        row.Sign = ":)";
        Check.Same("Smiley_Twice", table.Problem(row));
        foreach (var one in table.Rows.ToList()) table.Remove(one);
        Check.That(Sent(":)") == ":)" && new SmileyTable(stage.Model).Read().Rows.Count == 0, "none at all is a choice too");
        table.BackToUsual();
        Check.That(table.Rows.Count == 8 && !table.IsChanged && Sent(":)") == "😊");
    }

    // Trackers

    private static string Tree(TrackerBrowser browser) => string.Join('|', browser.Rows.Select(row => $"{new string('.', row.Level)}{row.Title}"));

    public void SeveralTrackersTogetherAsATree()
    {
        using var stage = new Stage(answers: true);
        using var browser = new TrackerBrowser(stage.Model);
        Check.Same("Tracker_NoneKept", browser.Text);
        Check.That(!browser.Keep(new ServerDraft { Address = "not an address!" }));
        browser.Keep(new ServerDraft { Address = "tracker.example:4999", Name = "Le premier", Login = "zoe", Password = "z" });
        Check.That(browser.Rows.Single() is { IsLoading: true, Title: "Le premier", Detail: "tracker.example:4999" });
        stage.Thread.Run();
        Check.Same("Le premier|.Jardins|..Jardin partagé|.Musique|..Harbour Tapes|..Night Radio", Tree(browser));
        Check.That(stage.Bridge.Opened.Single() is { Login: "zoe" } && stage.Model.Servers.Count == 4 && stage.Store.Servers.Count == 4, "it is not one of the servers");
        Check.That(!browser.Rows[0].IsLoading && browser.Rows[2] is { IsServer: true, Place: "garden.example" });
        browser.Keep(new ServerDraft { Address = "changed.example" });
        browser.Keep(new ServerDraft { Address = "away.example" });
        stage.Thread.Run();
        Check.That(browser.Rows.Count(row => row.Kind == FoundKind.Note) == 1 && Tree(browser).Contains(".Tracker_Identity", StringComparison.Ordinal), Tree(browser));
        // Folded, then read again: it stays folded, and the lines that are the same place too.
        var music = browser.Rows.Single(row => row.Title == "Musique");
        browser.Fold(music, false);
        Check.That(!Tree(browser).Contains("Night Radio", StringComparison.Ordinal));
        browser.LookAgain(browser.Rows[0]);
        stage.Thread.Run();
        Check.That(!Tree(browser).Contains("Night Radio", StringComparison.Ordinal) && Tree(browser).Contains("Jardin partagé", StringComparison.Ordinal));
        browser.Search = "field";
        Check.Same("Le premier|.Musique|..Harbour Tapes", Tree(browser));
        browser.Search = "musique";
        Check.Same("Le premier|.Musique|..Harbour Tapes|..Night Radio", Tree(browser));
        browser.Search = "zzz";
        Check.That(browser.Rows.Count == 0 && browser.Text!.StartsWith("Tracker_NothingFits(zzz,3", StringComparison.Ordinal));
        browser.Search = "";
        browser.Remove(browser.Rows[0]);
        Check.Same("changed.example away.example", string.Join(' ', stage.Store.Preferences.Directories.Select(tracker => tracker.Name)));
        // Changed, it keeps its place and its password.
        var draft = TrackerBrowser.DraftOf(browser.Rows[0]);
        (draft.Name, draft.Address) = ("Renommé", "garden.example");
        browser.Keep(draft);
        stage.Thread.Run();
        Check.That(browser.Rows[0].Title == "Renommé" && stage.Store.Preferences.Directories.Count == 2 && Tree(browser).StartsWith("Renommé|.Jardins", StringComparison.Ordinal));
        browser.ForgetIdentity(browser.Rows[0]);
        Check.Same(true, stage.Bridge.Opened[^1].Forgets);
    }

    public void AServerFoundIsReachedAtOnce()
    {
        using var stage = new Stage(answers: true);
        using var browser = new TrackerBrowser(stage.Model);
        browser.Keep(new ServerDraft { Address = "tracker.example" });
        stage.Thread.Run();
        FoundServer Of(string name) => browser.Rows.Single(row => row.Title == name).Server!;
        Check.That(browser.Connect(Of("Harbour Tapes")));
        stage.Thread.Run();
        Check.That(Last(stage) is { IsTemporary: true, IsOnline: true, Name: "Harbour Tapes", Address: "harbour.example:4900" } && stage.Model.Selected == Last(stage));
        var count = stage.Model.Servers.Count;
        browser.Connect(Of("Harbour Tapes"));
        Check.Same(count, stage.Model.Servers.Count);
        // One of the favourites is used as it is.
        var known = stage.Model.Servers.First(server => server.Saved.Host == "garden.example");
        browser.Connect(Of("Jardin partagé"));
        Check.That(stage.Model.Selected == known && stage.Model.Servers.Count == count);
        Check.That(browser.DraftOf(Of("Night Radio")) is { Address: "radio.example", Name: "Night Radio" });
        browser.KeepTracker(Of("Night Radio"));
        Check.Same("tracker.example radio.example", string.Join(' ', stage.Store.Preferences.Directories.Select(tracker => tracker.Host)));
        Check.That(Of("Jardin partagé").Lines is var lines && lines.Any(line => line.Key == "Tracked_Address" && line.Value == "garden.example"));
        var texts = new KeyTexts();
        foreach (var bad in new[] { "file:///c:/x", "http://a.example/", "wired:///x" }) Check.Same(null, new FoundServer(texts, new("", bad, "", "", 0, 0, 0, false)).Address);
        Check.That(!browser.Connect(new(texts, new("", "file:///c:/x", "", "", 0, 0, 0, false))));
        // A category as deep as a hostile tracker wants, and one it does not have.
        stage.Bridge.Tracked = new([string.Join('/', Enumerable.Repeat("a", 200)), "B"], [new("C", "wired://c.example/", "C", "", 0, 0, 0, false)]);
        browser.LookAgain();
        stage.Thread.Run();
        Check.That(browser.Rows.Max(row => row.Level) <= 7 && browser.Rows.Any(row => row is { Title: "C", Level: 1 }), Tree(browser));
    }
}
