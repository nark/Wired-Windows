using Wired.Bridge;
using Wired.ViewModels;

namespace Wired.Tests;

/// <summary>Files written by an earlier version lack what came since. That is how 0.2.0 ended when the boards came.</summary>
internal sealed class UpgradeTests
{
    private static Preferences Read(string json)
    {
        var folder = Directory.CreateTempSubdirectory("wired-tests-");
        try
        {
            var path = Path.Combine(folder.FullName, "preferences.json");
            File.WriteAllText(path, json);
            return new PreferenceFile(path).LoadPreferences();
        }
        finally { folder.Delete(recursive: true); }
    }

    public void SettingsOfAnEarlierVersion()
    {
        var usual = new Preferences();
        foreach (var json in new[] { "{}", """{"Nick":"Rosa"}""", """{"SmartBoards":null,"Trackers":null,"Nick":null,"Status":null,"Highlights":null}""", """{"Later":{"a":[1]}}""" })
        {
            var read = Read(json);
            Check.That(read.SmartBoards is { Count: 0 } && read.Trackers is { Count: 0 } && read.Nick is not null && read.Status is not null && read.Highlights is not null, json);
            Check.That(read.Notifies == usual.Notifies && read.ShowsText == usual.ShowsText && read.NotifiesPrivate == usual.NotifiesPrivate && read.NotifiesMentions == usual.NotifiesMentions && read.ReplacesSmileys == usual.ReplacesSmileys, $"what is not written is as at first: {json}");
        }
        // Damaged, it is as new, but the text of the messages stays hidden.
        foreach (var json in new[] { "null", "[]", "", "{", """{"Notifies":"x"}""", """{"SmartBoards":[null,{"Id":"a"}]}""" }) Check.That(Read(json) is { SmartBoards.Count: 0, Trackers: not null, Nick: not null }, json);
        // The watched words and the trackers were lines of text.
        var former = Read("""{"Highlights":"jardin, samedi matin,, ","Trackers":["a.example","b.example:4999",null,"n’importe quoi !"],"Smileys":[null,{"Sign":":x"}],"WatchedWords":[null,{"Word":"été","Color":99},{"Word":"ail","Color":3}]}""");
        Check.Same("ail Orange|jardin Blue|samedi matin Blue", string.Join('|', former.WatchedWords.Select(word => $"{word.Word} {word.Color}")));
        Check.Same("a.example guest|b.example:4999 guest", string.Join('|', former.Directories.Select(tracker => $"{tracker.Address} {tracker.Login}")));
        Check.That(former is { Highlights: "", Trackers.Count: 0, Smileys.Count: 0 });
        Check.Same("Rosa", Read("""{"Nick":"Rosa"}""").Nick);
        Check.That(!Read("""{"Notifies":false}""").Notifies);
    }

    public void BoardsWithTheSettingsOfAnEarlierVersion()
    {
        var store = new Wired.ViewModels.Demo.DemoStore();
        store.SavePreferences(Read("""{"Nick":"Rosa"}"""));
        using var stage = new Stage(store: store);
        stage.Online();
        stage.Server.Section = Section.Boards;
        stage.Tell(new BoardsEvent([new("Wired", true, true), new("Wired/Help", true, true)]));
        Check.Same(2, stage.Server.Boards.Listed.Count);
        // Again while the page is open, and while another server is on screen.
        stage.Tell(new BoardsEvent([new("Wired", true, true)]));
        stage.Model.Selected = stage.Model.Servers[1];
        stage.Tell(new BoardsEvent([new("Wired", true, true), new("Welcome", true, true), new("x", false, false)]));
        Check.That(stage.Server.Boards.Listed.Count == 2);
        stage.Model.Selected = stage.Server;
        stage.Tell(new BoardsEvent([]));
        Check.That(stage.Server.Boards.Listed.Count == 0);
    }
}

internal sealed class ReleaseNameTests
{
    public void WhatIsShownAndTold()
    {
        Check.Same("3.0-beta.28|55|1a2b3c4|3.0 beta 28|3.0 beta 28 (55, 1a2b3c4)", All("3.0-beta.28+55.1a2b3c4"));
        Check.Same("3.0-beta.28|0||3.0 beta 28|3.0 beta 28", All("3.0-beta.28+0"));
        Check.Same("3.0-beta.28|0|1a2b3c4|3.0 beta 28|3.0 beta 28 (1a2b3c4)", All("3.0-beta.28+0.1a2b3c4"));
        Check.Same("3.0.1|62||3.0.1|3.0.1 (62)", All("3.0.1+62"));
        Check.Same("?|0||?|?", All(""));
        static string All(string written) => ReleaseName.Read(written) is var name ? $"{name.Version}|{name.Build}|{name.Commit}|{name.Shown}|{name.Whole}" : "";
    }

    /// <summary>The four numbers that Windows compares: computed by the build, said again here.</summary>
    public void TheNumbersOfTheFiles()
    {
        var program = typeof(ReleaseName).Assembly;
        var name = ReleaseName.Of(program);
        var numbers = System.Text.RegularExpressions.Regex.Match(name.Version, @"^(\d+)\.(\d+)(?:\.(\d+))?(?:-beta\.(\d+))?$");
        Check.That(numbers.Success, name.Version);
        int Part(int index, int otherwise) => numbers.Groups[index].Success ? int.Parse(numbers.Groups[index].Value, System.Globalization.CultureInfo.InvariantCulture) : otherwise;
        Check.Same($"{Part(1, 0)}.{Part(2, 0)}.{Part(3, 0) * 1000 + Part(4, 999)}.{name.Build}", program.GetName().Version!.ToString());
    }
}

internal sealed class FaultLogTests
{
    private static string Log(Action<string> use)
    {
        var folder = Directory.CreateTempSubdirectory("wired-tests-");
        try { use(folder.FullName); return File.ReadAllText(Path.Combine(folder.FullName, "Wired.log")); }
        finally { folder.Delete(recursive: true); }
    }

    private static Exception Thrown(Exception error) { try { throw error; } catch (Exception caught) when (caught == error) { return caught; } }

    public void WhatIsWritten()
    {
        var text = Log(folder =>
        {
            using var log = new FaultLog(folder, "Wired 1");
            Check.That(!log.WasCut);
            Check.That(log.Fault(Thrown(new InvalidOperationException("Rosa a dit 'mon secret' sur wired://jardin.example:4871/x depuis 192.0.2.7, rosa@example.org, C:\\Users\\Rosa\\a.txt", Thrown(new ArgumentNullException("x")))), "event BoardsEvent"));
            Check.That(!log.Fault(Thrown(new InvalidOperationException("autre")), "event BoardsEvent"), "the same place again is not told again");
        });
        Check.That(text.Contains("Wired 1", StringComparison.Ordinal) && text.Contains("FAULT, event BoardsEvent: System.InvalidOperationException (80131509)", StringComparison.Ordinal) && text.Contains("because of System.ArgumentNullException", StringComparison.Ordinal) && text.Contains("FaultLogTests.Thrown", StringComparison.Ordinal), text);
        foreach (var word in new[] { "secret", "Rosa", "jardin", "192.0", "rosa@", "Users" }) Check.That(!text.Contains(word, StringComparison.Ordinal), $"{word}: {text}");
        Check.Same("Format_InvalidStringWithValue", FaultLog.Clean("Format_InvalidStringWithValue, mon secret", isOfWindows: false));
        Check.Same("[…] at […]", FaultLog.Clean("https://jardin.example/x at 192.0.2.7:4871", isOfWindows: true));
        Check.Same("Cannot find a Resource with the Name/Key 'QuietText' [Line: 12 Position: 5]", FaultLog.Clean("Cannot find a Resource with the Name/Key 'QuietText' [Line: 12 Position: 5]", isOfWindows: true));
    }

    public void TheLastStepsOfAProgramThatWasCut()
    {
        var text = Log(folder =>
        {
            // Not closed: as when Windows ends the program.
            var cut = new FaultLog(folder, "first");
            for (var step = 0; step < 200; step++) cut.Step($"step {step}");
            foreach (var name in new[] { "last-steps.bin" }) File.Copy(Path.Combine(folder, name), Path.Combine(folder, name + ".kept"));
            cut.Dispose();
            File.Move(Path.Combine(folder, "last-steps.bin.kept"), Path.Combine(folder, "last-steps.bin"), overwrite: true);
            using (var next = new FaultLog(folder, "second")) Check.That(next.WasCut);
            using (var after = new FaultLog(folder, "third")) Check.That(!after.WasCut, "that one was closed");
        });
        Check.That(text.Contains("step 199", StringComparison.Ordinal) && text.Contains("step 120", StringComparison.Ordinal) && !text.Contains("step 119", StringComparison.Ordinal), text);
    }

    public void OneThatCannotWriteIsNoTrouble()
    {
        using var log = new FaultLog(Path.Combine(Path.GetTempPath(), "a\0b"), "x");
        log.Step("a");
        log.Fault(new InvalidOperationException(), "b");
    }

    /// <summary>One event that goes wrong: it is told, and the next ones come.</summary>
    public void TheNextEventsCome()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        var faults = new List<string>();
        stage.Model.Faulted += (error, where) => faults.Add($"{where} {error.GetType().Name}");
        stage.Tell(new BoardsEvent(null!));
        stage.Tell(Stage.Said("la suite"));
        Check.Same("BoardsEvent ArgumentNullException", string.Join('|', faults));
        Check.Same("la suite", chat.Transcript.Lines[^1].Text);
    }

    /// <summary>Errors on several threads at once: none waits for another one, none is lost.</summary>
    public void ErrorsOfSeveralThreadsAreAllWritten()
    {
        var text = Log(folder =>
        {
            using var log = new FaultLog(folder, "Wired 1");
            Parallel.For(0, 160, new ParallelOptions { MaxDegreeOfParallelism = 8 }, number => log.Fault(new InvalidOperationException("x"), $"place {number};"));
        });
        for (var number = 0; number < 160; number++) Check.Same(2, text.Split($"FAULT, place {number};").Length);
    }

    /// <summary>Someone reads the log, and lets nobody write meanwhile: what happened then is there afterwards.</summary>
    public void WhatHappensWhileTheLogIsReadIsNotLost()
    {
        var folder = Directory.CreateTempSubdirectory("wired-tests-").FullName;
        try
        {
            var file = Path.Combine(folder, "Wired.log");
            using (var log = new FaultLog(folder, "Wired 1"))
            {
                using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)) log.Fault(new InvalidOperationException("x"), "first");
                Check.That(!File.ReadAllText(file).Contains("first", StringComparison.Ordinal));
                log.Fault(new InvalidOperationException("x"), "second");
                var told = File.ReadAllText(file);
                Check.That(told.IndexOf("first", StringComparison.Ordinal) is > 0 and var at && told.IndexOf("second", StringComparison.Ordinal) > at && told.Split("FAULT").Length == 3);
                using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)) log.Fault(new InvalidOperationException("x"), "third");
            }
            Check.That(File.ReadAllText(file).Contains("third", StringComparison.Ordinal), "even when nothing else follows");
        }
        finally { Directory.Delete(folder, true); }
    }
}
