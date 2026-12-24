using System.Security.Cryptography;
using System.Text;
using Wired.Bridge;
using Wired.ViewModels;
using Wired.ViewModels.Demo;

namespace Wired.Tests;

/// <summary>What is found again: transfers, messages, files of the messages.</summary>
internal sealed class KeepingTests
{
    private static TransferEvent Told(ulong id, string state, bool isUpload = false, string? reason = null) => new(id, isUpload, isUpload ? "photo.jpg" : "film.mkv", state, 0, 40, 100, 5, isUpload ? "C:\\photo.jpg" : "C:\\Downloads\\film.mkv", isUpload ? "/Uploads/photo.jpg" : "/film.mkv", reason);

    public void TransfersAreFoundAgainThePausedAndTheOthers()
    {
        var store = new DemoStore();
        using (var stage = new Stage(store: store))
        {
            stage.Online();
            var transfers = stage.Server.Transfers;
            transfers.Download("/film.mkv", "C:\\Downloads", 100, false);
            stage.Tell(Told(1, "running"));
            transfers.Upload("C:\\photo.jpg", "/Uploads", false);
            stage.Tell(Told(2, "failed", true, "file_exists"));
            transfers.Download("/fini.txt", "C:\\Downloads", 5, false);
            stage.Tell(Told(3, "finished"));
            Check.Same(3, transfers.All.Count);
        }
        using (var again = new Stage(store: store))
        {
            var transfers = again.Server.Transfers;
            Check.Same("finished failed cancelled", string.Join(' ', transfers.All.Select(transfer => transfer.State)));
            Check.Same(3, again.Model.Transfers.All.Count);
            var film = transfers.All[2];
            Check.That(film is { IsPaused: true, IsRunning: false, CanRetry: false, Percent: 40, Detail: "Transfer_Paused" } && !transfers.HasRunning, film.Detail);
            // What is over goes; what is paused waits.
            again.Online();
            transfers.ClearFinished.Execute(null);
            Check.That(transfers.All.Count == 1 && film.CanResume);
            film.Retry.Execute(null);
            Check.That(again.Sent<TransferDownloadCommand>() is { Path: "/film.mkv", Folder: "C:\\Downloads", Size: 100, Whole: null });
            again.Tell(Told(9, "running"));
            again.Model.Leaving(null);
        }
        using (var last = new Stage(store: store))
        {
            Check.That(last.Server.Transfers.All is [{ IsPaused: true }]);
            last.Server.Transfers.All[0].Cancel.Execute(null);
        }
        using var empty = new Stage(store: store);
        Check.Same(0, empty.Server.Transfers.All.Count);
    }

    public void TheListOfTransfersIsSealed()
    {
        var folder = Directory.CreateTempSubdirectory("wired-tests-").FullName;
        try
        {
            var files = new HistoryFiles(folder, new Dpapi());
            var server = Guid.NewGuid();
            files.SaveTransfers(server, [new("/secret/film.mkv", "C:\\x", false, true, Told(1, "running"))]);
            Check.That(files.Transfers(server) is [{ From: "/secret/film.mkv", IsPaused: true, Told.Done: 40 }]);
            Check.That(Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).All(path => !Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains("film", StringComparison.Ordinal)));
            files.SaveTransfers(server, []);
            Check.Same(0, files.Transfers(server).Count);
        }
        finally { Directory.Delete(folder, true); }
    }

    private static ChatMessageEvent Said(Stage stage, string text, TimeSpan ago) => Stage.Said(text, time: (stage.Clock.GetUtcNow() - ago).ToUnixTimeMilliseconds());

    public void MessagesAreFoundWhereTheyWereSaid()
    {
        var store = new DemoStore();
        using var stage = new Stage(store: store);
        stage.Model.Preferences = stage.Model.Preferences with { KeepsChats = true };
        var (server, day) = (stage.Server.Saved.Id, DateOnly.FromDateTime(stage.Clock.GetLocalNow().DateTime));
        // Ten former days, one of them with what is looked for.
        for (var back = 1; back <= 10; back++)
        {
            var noon = stage.Clock.GetUtcNow().AddDays(-back).ToUnixTimeMilliseconds();
            store.SaveChatDay(server, "chat-1", day.AddDays(-back), [.. Enumerable.Range(0, 100).Select(at => new KeptLine("Zoé", back == 8 && at == 50 ? "le Citronnier de Zoé" : $"ligne {back}.{at}", false, false, noon + at))]);
        }
        var chat = stage.Online();
        stage.Tell(Said(stage, "un citronnier aussi", TimeSpan.Zero));
        var search = stage.Server.ChatSearch;
        search.Find(" citronnier ");
        stage.Thread.Run();
        Check.That(search is { IsLooking: false, Words: "citronnier", Hits: [{ Text: "un citronnier aussi" }, { Text: "le Citronnier de Zoé" }] }, $"{search.Hits.Count} {search.Text}");
        Check.That(search.Hits[1].Pieces.Any(piece => piece is { Text: "Citronnier", Style: TextStyle.Found }));

        var before = chat.Transcript.Lines.Count;
        search.Open(search.Hits[1]);
        var wanted = chat.Transcript.Wanted;
        Check.That(wanted is { Text: "le Citronnier de Zoé", Words: "citronnier" } && chat.Transcript.Lines.Contains(wanted) && chat.Transcript.Lines.IndexOf(wanted) is >= 20 and < 40, $"{before} {chat.Transcript.Lines.Count}");
        Check.That(wanted!.Pieces.Any(piece => piece.Style.HasFlag(TextStyle.Found)));
        // In order, each day once, down to the last word.
        var lines = chat.Transcript.Lines;
        Check.That(lines[^1].Text == "un citronnier aussi" && lines.Where(line => line.Said is not null).Select(line => line.Time).SequenceEqual(lines.Where(line => line.Said is not null).Select(line => line.Time).Order()));
        var days = lines.Where(line => line.Kind == LineKind.Day).Select(line => line.Text).ToList();
        Check.Same(days.Distinct().Count(), days.Count);
        // It can still be read further up, without a hole or a line twice.
        chat.Transcript.LoadOlder();
        Check.Same(lines.Count(line => line.Said is not null), lines.Where(line => line.Said is not null).Select(line => line.Text).Distinct().Count());
        chat.Transcript.Rest();
        Check.That(lines.Count <= Transcript.Page + 2 && chat.Transcript.Wanted is null);

        search.Find("introuvable");
        Check.That(search is { Hits.Count: 0, Text: "Find_NoChat(introuvable)" }, search.Text);
        search.Find("");
        Check.That(!search.IsSearching && search.Text.Length == 0);
    }

    public void PrivateMessagesAreFoundAcrossThePeople()
    {
        using var stage = new Stage();
        stage.Online();
        foreach (var (id, nick) in new[] { ("a", "Alice"), ("b", "Bob") })
            stage.Tell(new ConversationMessageEvent(id, "m" + id, nick, $"rendez-vous avec {nick}", false, 1_000, false, false, true, []));
        stage.Server.Section = Section.Messages;
        var search = stage.Server.MessageSearch;
        search.Find("rendez alice");
        Check.That(search.Hits is [{ Talk.Title: "Alice" }] && !search.IsLooking);
        search.Open(search.Hits[0]);
        Check.That(stage.Server.Messages.Selected is { Nick: "Alice" } talk && talk.Transcript.Wanted is not null);
        search.Find("rien");
        Check.Same("Find_NoMessage(rien)", search.Text);
    }

    public void AttachmentsSeenAreNotAskedForAgain()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"wired-tests-{Guid.NewGuid():N}");
        var downloads = Directory.CreateTempSubdirectory("wired-tests-").FullName;
        try
        {
            byte[] content = [.. Encoding.UTF8.GetBytes("une image")];
            var sha = Convert.ToHexStringLower(SHA256.HashData(content));
            using var stage = new Stage();
            stage.Model.Attachments = new(folder);
            stage.Online();
            AttachmentModel Of(string id, string sha256) => stage.Server.Joined([new(id, "photo.png", "image/png", (ulong)content.Length, sha256, false)])[0];
            var first = Of("id1", sha);
            first.Show();
            stage.Tell(new AttachmentShownEvent("id1", content));
            stage.Answer();
            Check.That(first.ShowsPicture && stage.Model.Attachments.Has(sha));
            // The same content in another message, and the memory emptied meanwhile.
            var second = Of("id2", sha);
            second.Show();
            Check.That(stage.Count<AttachmentShowCommand>() == 1 && second.Preview is not null);
            // Saved from here, twice: neither replaces the other. And marked as coming from the network.
            second.Save(downloads);
            var third = Of("id3", sha);
            third.Save(downloads);
            Check.That(File.Exists(Path.Combine(downloads, "photo.png")) && File.Exists(Path.Combine(downloads, "photo (2).png")) && third.IsSaved && stage.Count<AttachmentSaveCommand>() == 0);
            Check.That(File.ReadAllText(Path.Combine(downloads, "photo.png:Zone.Identifier")).Contains("ZoneId=3", StringComparison.Ordinal));

            // What is not what it says is not kept.
            var wrong = Of("id4", new string('0', 64));
            wrong.Show();
            stage.Tell(new AttachmentShownEvent("id4", content));
            stage.Answer();
            Check.That(!stage.Model.Attachments.Has(new string('0', 64)));

            // Gone from the server: in plain words, and nothing to try again. Another failure can be.
            var gone = Of("id5", new string('1', 64));
            gone.Show();
            stage.Answer("file_not_found");
            Check.That(gone is { ShowsFile: true, IsGone: true, CanTryAgain: false, Detail: "Attachment_Gone" }, gone.Detail);
            var failed = Of("id6", new string('2', 64));
            failed.Show();
            stage.Answer("busy");
            Check.That(failed is { CanTryAgain: true, IsGone: false }, failed.Detail);
            var count = stage.Count<AttachmentShowCommand>();
            failed.TryAgain();
            Check.That(stage.Count<AttachmentShowCommand>() == count + 1 && failed.ShowsPicture);
        }
        finally { Directory.Delete(downloads, true); if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        Check.That(!Directory.Exists(folder));
    }

    public void TheOldestFilesGoFirst()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"wired-tests-{Guid.NewGuid():N}");
        using var store = new AttachmentStore(folder, 1_000);
        byte[] Data(byte value) => [.. Enumerable.Repeat(value, 240)];
        for (byte value = 1; value <= 4; value++) store.KeepPreview(Data(value), $"{value}");
        Check.That(store.Preview("1") is not null);
        store.KeepPreview(Data(5), "5");
        Check.That(store.HasPreview("1") && !store.HasPreview("2") && store.HasPreview("5") && Directory.GetFiles(folder).Length == 4);
        store.KeepPreview(new byte[251], "large");
        Check.That(!store.HasPreview("large"));
    }

    public void NamesOfOthersStayInTheFolder()
    {
        foreach (var (name, expected) in new[] { ("a.txt", "a.txt"), ("..\\..\\x.exe", ".._.._x.exe"), ("/etc/passwd", "_etc_passwd"), ("CON", "_CON"), ("nul.txt", "_nul.txt"), ("a:b", "a_b"), ("  ..  ", "file"), ("", "file"), ("x\u202Egpj.exe", "xgpj.exe"), ("fin. ", "fin") })
            Check.Same(expected, AttachmentStore.SafeName(name));
        Check.That(AttachmentStore.SafeName(new string('é', 400) + ".jpg") is { Length: 120 } cut && cut.EndsWith(".jpg", StringComparison.Ordinal));
    }
}
