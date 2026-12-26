using Wired.Bridge;
using Wired.ViewModels;

namespace Wired.Tests;

/// <summary>What is told, and how, as the user chose.</summary>
internal sealed class HappeningTests
{
    private static (Stage Stage, List<Notice> Raised) Away(params Happening[] notified)
    {
        var stage = new Stage();
        stage.Online();
        if (notified.Length > 0) stage.Model.Preferences = stage.Model.Preferences with { Tidings = new(notified, [], []) };
        var raised = new List<Notice>();
        stage.Model.Notices.Raised += raised.Add;
        stage.Model.IsActive = false;
        return (stage, raised);
    }

    private static string Titles(Stage stage, List<Notice> raised) { stage.Thread.Advance(2); var all = string.Join(" | ", raised.Select(notice => notice.Title)); raised.Clear(); return all; }

    public void AServerLostIsToldOnceAndForgottenWhenItIsBack()
    {
        var (stage, raised) = Away();
        using var _ = stage;
        var withdrawn = 0;
        stage.Model.Notices.Withdrawn += _ => withdrawn++;
        stage.Tell(new ConnectionEvent("waiting", "x", 0, 5, "closed"));
        stage.Tell(new ConnectionEvent("connecting", "x", 0, 0));
        stage.Tell(new ConnectionEvent("waiting", "x", 1, 10, "closed"));
        Check.That(Titles(stage, raised).StartsWith("Told_Lost(", StringComparison.Ordinal));
        stage.Tell(new ConnectionEvent("online", "x", 0, 0));
        Check.That(withdrawn == 1 && Titles(stage, raised).Length == 0, "that it is back is told to those who ask");
        // Left by the user: no news.
        stage.Server.Disconnect.Execute(null);
        Check.Same("", Titles(stage, raised));
    }

    public void TransfersOverAreToldNotThoseOneStopped()
    {
        var (stage, raised) = Away();
        using var _ = stage;
        static TransferEvent Told(ulong id, string state, string? reason = null) => new(id, false, $"f{id}", state, 0, 1, 1, 0, "C:\\f", "/f", reason);
        for (ulong id = 1; id <= 3; id++) { stage.Server.Transfers.Download($"/f{id}", "C:\\", 1, false); stage.Tell(Told(id, "running")); }
        Check.Same("", Titles(stage, raised));
        stage.Tell(Told(1, "finished"));
        Check.Same("Told_TransferDone(f1)", Titles(stage, raised));
        stage.Tell(Told(2, "failed", "closed"));
        Check.Same("Told_TransferFailed(f2)", Titles(stage, raised));
        stage.Server.Transfers.All.First(transfer => transfer.Name == "f3").Pause.Execute(null);
        stage.Tell(Told(3, "cancelled"));
        Check.Same("", Titles(stage, raised));
        var asked = 0;
        stage.Model.TransfersAsked += () => asked++;
        stage.Model.Open($"{stage.Server.Saved.Id:N}/transfer/");
        Check.Same(1, asked);
    }

    public void PeopleAndEveryMessageForThoseWhoWish()
    {
        var (stage, raised) = Away(Happening.ChatSaid, Happening.Arrived, Happening.Renamed);
        using var _ = stage;
        var chat = stage.Server.Chats[0];
        var lines = chat.Transcript.Lines.Count;
        stage.Tell(new ChatPersonEvent(1, "joined", new(7, "Zoé", "", false, 0), false));
        Check.Same(stage.Server.Name, Titles(stage, raised));
        // A line in the chat is another choice.
        Check.Same(lines, chat.Transcript.Lines.Count);
        stage.Tell(new ChatPersonEvent(1, "changed", new(7, "Zoé 2", "", false, 0), false));
        Check.Same(stage.Server.Name, Titles(stage, raised));
        stage.Tell(new ChatPersonEvent(1, "left", new(7, "Zoé 2", "", false, 0), false));
        Check.Same("", Titles(stage, raised));
        stage.Tell(Stage.Said("bonjour"));
        Check.That(Titles(stage, raised).StartsWith("Bob", StringComparison.Ordinal));
        stage.Model.Preferences = stage.Model.Preferences with { Tidings = new([], [Happening.ChatSaid], [Happening.StatusChanged]) };
        var called = 0;
        stage.Model.Notices.Called += _ => called++;
        stage.Tell(Stage.Said("encore"));
        Check.That(Titles(stage, raised).Length == 0 && called == 1);
        stage.Tell(new ChatPersonEvent(1, "changed", new(2, "Bob", "au jardin", false, 0), false));
        Check.Same("Told_Status(Bob,au jardin)", chat.Transcript.Lines[^1].Text);
    }

    public void ReactionsOfOthersAreNews()
    {
        var (stage, raised) = Away(Happening.ChatReacted, Happening.PostReacted);
        using var _ = stage;
        var chat = stage.Server.Chats[0];
        stage.Tell(Stage.Said("bonjour") with { Message = "m1", Own = true });
        stage.Tell(new ChatReactionChangedEvent(1, "m1", "👍", 1, true, "Bob"));
        Check.That(chat.Unread == 1 && stage.Model.Unread == stage.Model.Servers.Sum(server => server.Unread) && raised.Count == 0);
        Check.That(Titles(stage, raised).Length > 0);
        stage.Tell(new ChatReactionChangedEvent(1, "m1", "👍", 0, false, "Bob"));
        Check.Same(0, chat.Unread);
        stage.Tell(new ChatReactionChangedEvent(1, "m1", "👍", 1, true, "Bob"));
        stage.Model.IsActive = true;
        Check.Same(0, chat.Unread);
        // One's own is no news.
        stage.Model.IsActive = false;
        stage.Tell(new ChatReactionChangedEvent(1, "m1", "🎉", 1, true, stage.Server.CurrentNick));
        Check.Same(0, chat.Unread);
    }

    public void TheChoicesOfTheFormerVersionsStay()
    {
        Check.That(new Preferences().Told.Notified.Contains(Happening.Private) && !new Preferences().Told.Notified.Contains(Happening.Posted) && !new Preferences().Told.Notified.Contains(Happening.ChatSaid));
        Check.That((new Preferences { NotifiesPrivate = false, NotifiesBoards = true }).Told is { } told && !told.Notified.Contains(Happening.Private) && told.Notified.Contains(Happening.Posted));
        var folder = Directory.CreateTempSubdirectory("wired-tests-");
        try
        {
            var file = new PreferenceFile(Path.Combine(folder.FullName, "p.json"));
            file.SavePreferences(new() { Tidings = new([Happening.Left], [], [Happening.Fault]) });
            Check.That(file.LoadPreferences().Told is { Notified: [Happening.Left], Flashing.Count: 0, InChat: [Happening.Fault] });
            // Until beta 28, 14 was for a message that names the user as for a watched word: what was chosen goes on for each.
            Preferences Read(string json) { File.WriteAllText(Path.Combine(folder.FullName, "p.json"), json); return file.LoadPreferences(); }
            Check.That(Read("""{"HasSound":true,"Tidings":{"Notified":[8,14],"Flashing":[14],"InChat":[4]}}""").Told is { } carried && carried.Notified.SequenceEqual([Happening.Private, Happening.Watched, Happening.Mentioned, Happening.MentionedOnBoard]) && carried.Flashing.SequenceEqual([Happening.Watched, Happening.Mentioned, Happening.MentionedOnBoard]) && carried.InChat.SequenceEqual([Happening.Arrived]) && carried.Sounding!.Contains(Happening.Private));
            Check.That(Read("""{"Tidings":{"Notified":[8],"Flashing":[],"InChat":[]}}""").Told is { Notified: [Happening.Private] }, "whoever did not want it does not get it");
            Check.That(Read("""{"NotifiesMentions":false}""").Told is { } quiet && !quiet.Notified.Contains(Happening.Mentioned) && !quiet.Notified.Contains(Happening.Watched));
            Check.That(Read("{}").Told is { } usual && usual.Notified.Contains(Happening.Mentioned) && usual.Notified.Contains(Happening.MentionedOnBoard) && usual.Sounding!.SequenceEqual([Happening.Mentioned, Happening.MentionedOnBoard]) && !usual.InChat.Contains(Happening.Mentioned));
            // Once chosen here, each is for itself.
            file.SavePreferences(new() { Tidings = new([Happening.Watched], [], [], [Happening.Watched]) });
            Check.That(file.LoadPreferences().Told is { Notified: [Happening.Watched], Sounding: [Happening.Watched] });
            File.WriteAllText(Path.Combine(folder.FullName, "p.json"), """{"Nick":"Rosa","Tidings":{"Notified":null}}""");
            Check.That(file.LoadPreferences() is { Nick: "Rosa", Told.Notified.Count: > 0 });
        }
        finally { folder.Delete(true); }
        Check.That(Tidings.All.Order().SequenceEqual(Enum.GetValues<Happening>().Order()), "each has its row in the settings");
    }
}
