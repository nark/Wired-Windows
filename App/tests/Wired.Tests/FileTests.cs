using System.Buffers.Binary;
using Wired.Bridge;
using Wired.ViewModels;
using Wired.ViewModels.Demo;

namespace Wired.Tests;

internal sealed class AttachmentTests
{
    private static Attachment Picture(ulong size = 900, bool preview = true) => new("a1", "photo.png", "image/png", size, "abc", preview, 200, 100);

    private static ChatMessageEvent With(params Attachment[] attachments) => Stage.Said("voilà") with { Attachments = attachments };

    public void APictureShowsByItselfWhenItCostsLittle()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        stage.Tell(With(Picture()));
        var picture = chat.Transcript.Lines[^1].Attachments.Single();
        Check.That(picture is { ShowsPicture: true, Ratio: 2, Preview: null });
        picture.Show();
        picture.Show();
        Check.That(stage.Count<AttachmentShowCommand>() == 1 && !stage.Sent<AttachmentShowCommand>().Whole);
        stage.Tell(new AttachmentShownEvent("a1", [1, 2, 3]));
        stage.Answer();
        Check.That(picture.Preview!.Length == 3 && picture.ShowsPicture);
        // Large, without a preview: fetched whole, but not over a network that is paid for, nor when it is huge.
        stage.Tell(With(Picture(5_000_000, preview: false) with { Id = "a2" }));
        stage.Model.IsMetered = true;
        var large = chat.Transcript.Lines[^1].Attachments.Single();
        Check.That(!large.ShowsPicture && large.ShowsFile);
        large.Show();
        Check.Same(1, stage.Count<AttachmentShowCommand>());
        stage.Model.IsMetered = false;
        large.Show();
        Check.That(stage.Sent<AttachmentShowCommand>() is { Attachment: "a2", Whole: true });
        // Gone from the server: it stands as a file, with its name.
        stage.Answer("file_not_found");
        Check.That(large.ShowsFile);
        stage.Tell(With(Picture(12_000_000, preview: false) with { Id = "a3" }));
        Check.That(chat.Transcript.Lines[^1].Attachments.Single().ShowsFile);
    }

    public void AFileIsSavedWhenAskedFor()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        stage.Tell(With(new Attachment("f", "bilan.pdf", "application/pdf", 2_000, "sum", false)));
        var file = chat.Transcript.Lines[^1].Attachments.Single();
        file.Show();
        Check.That(file.ShowsFile && stage.Count<AttachmentShowCommand>() == 0);
        file.Save("C:\\Downloads");
        file.Save("C:\\Downloads");
        Check.That(stage.Count<AttachmentSaveCommand>() == 1 && stage.Sent<AttachmentSaveCommand>() is { Name: "bilan.pdf", Sha256: "sum" } && file.IsBusy);
        stage.Answer("invalid_answer");
        Check.That(!file.IsBusy && file.Detail == "Reason_invalid_answer Attachment_Again");
        file.Save("C:\\Downloads");
        stage.Tell(new AttachmentSavedEvent("f", "/tmp/bilan (2).pdf"));
        stage.Answer();
        Check.That(file.IsSaved && file.Detail == "Attachment_Saved(bilan (2).pdf)");
    }

    public void ManyPicturesDoNotFillTheMemory()
    {
        var cache = new PreviewCache(limit: 1_000);
        for (var index = 0; index < 50; index++) { cache.Keep($"{index}", new byte[100]); cache.Find("0"); }
        Check.That(cache.Find("0") is not null && cache.Find("49") is not null && cache.Find("30") is null, "those seen lately stay");
        cache.Keep("huge", new byte[5_000]);
        Check.That(cache.Find("huge") is not null && cache.Find("49") is null);
    }

    public void FilesGoWithAMessageOrComeBack()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        var folder = Directory.CreateTempSubdirectory("wired-tests-");
        try
        {
            string Make(string name, int size) { var path = Path.Combine(folder.FullName, name); File.WriteAllBytes(path, new byte[size]); return path; }
            chat.Attach([Make("vide", 0), Make("a.txt", 3), Path.Combine(folder.FullName, "absent")]);
            Check.That(chat.Files.All.Single().Name == "a.txt" && chat.SendProblem == "Files_NotReadable(absent)");
            Check.That(chat.Send.CanExecute(null), "a file alone is a message");
            chat.Draft = "/me regarde";
            chat.Send.Execute(null);
            Check.That(chat.SendProblem == "Command_NoFiles" && chat.Files.All.Count == 1 && chat.Draft == "/me regarde");
            chat.Draft = "regarde";
            chat.Send.Execute(null);
            Check.That(stage.Sent<ChatSayCommand>() is { Text: "regarde", Files.Count: 1 } && chat.IsSending && !chat.Files.HasAny);
            stage.Answer("file_too_large");
            Check.That(!chat.IsSending && chat.Files.All.Count == 1 && chat.Draft == "regarde");
            chat.Attach(Enumerable.Range(0, 9).Select(index => Make($"{index}", 1)));
            Check.That(chat.Files.All.Count == DraftFiles.Most && chat.SendProblem == "Files_TooMany(8)");
            while (chat.Files.HasAny) chat.Files.Remove(chat.Files.All[0]);
            chat.Attach([Make("gros", 17 * 1024 * 1024)]);
            Check.That(!chat.Files.HasAny && chat.SendProblem!.StartsWith("Files_TooLarge(gros", StringComparison.Ordinal));
        }
        finally { folder.Delete(recursive: true); }
    }

    private static byte[]? Cleaned(byte[] file) => PlaceInFile.Remove(file, "x").Clean;

    // A photo: the smallest of each kind, with the place it was taken.

    private static byte[] Segment(byte marker, params byte[] content) => [0xFF, marker, (byte)((content.Length + 2) >> 8), (byte)(content.Length + 2), .. content];

    private static byte[] Exif(byte orientation, bool isLittle)
    {
        byte[] Short(int value) => isLittle ? [(byte)value, (byte)(value >> 8)] : [(byte)(value >> 8), (byte)value];
        byte[] Long(int value) => isLittle ? [(byte)value, 0, 0, 0] : [0, 0, 0, (byte)value];
        return [.. "Exif\0\0"u8, .. isLittle ? "II"u8 : "MM"u8, .. Short(42), .. Long(8), .. Short(2), .. Short(0x0112), .. Short(3), .. Long(1), .. Short(orientation), 0, 0,
                .. Short(0x8825), .. Short(4), .. Long(1), .. Long(60), .. Long(0), .. "GPS 48.85 2.35"u8];
    }

    public void APhotoLeavesWithoutThePlaceItWasTaken()
    {
        byte[] picture = [0xFF, 0xDA, 0, 2, 1, 2, 3, 0xFF, 0xD9];
        foreach (var isLittle in new[] { true, false })
        {
            byte[] jpeg = [0xFF, 0xD8, .. Segment(0xE0, [.. "JFIF\0"u8, 1, 2, 0, 0, 1, 0, 1, 0, 0]), .. Segment(0xE1, Exif(6, isLittle)), .. Segment(0xE1, [.. "http://ns.adobe.com/xap/ 48.85"u8]), .. Segment(0xDB, 9, 9), .. picture];
            var cleaned = Cleaned(jpeg)!;
            Check.That(cleaned.AsSpan().IndexOf("48.85"u8) < 0 && cleaned.AsSpan().IndexOf("JFIF"u8) > 0 && cleaned.AsSpan().EndsWith(picture));
            // It stays the right way up, and there is nothing more to take away but that.
            Check.That(Cleaned(cleaned) is null && cleaned.AsSpan().IndexOf((ReadOnlySpan<byte>)[0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, 6]) > 0);
        }
        Check.Same(null, Cleaned([0xFF, 0xD8, .. Segment(0xDB, 1), .. picture]));

        byte[] Chunk(string name, params byte[] content) { var size = new byte[4]; BinaryPrimitives.WriteUInt32BigEndian(size, (uint)content.Length); return [.. size, .. System.Text.Encoding.ASCII.GetBytes(name), .. content, 0, 0, 0, 0]; }
        byte[] png = [0x89, .. "PNG\r\n"u8, 26, 10, .. Chunk("IHDR", 1, 2), .. Chunk("eXIf", 5, 5), .. Chunk("tEXt", 6), .. Chunk("IDAT", 7), .. Chunk("IEND")];
        byte[] wanted = [0x89, .. "PNG\r\n"u8, 26, 10, .. Chunk("IHDR", 1, 2), .. Chunk("IDAT", 7), .. Chunk("IEND")];
        Check.That(Cleaned(png)!.AsSpan().SequenceEqual(wanted));

        byte[] webp = [.. "RIFF"u8, 40, 0, 0, 0, .. "WEBPVP8X"u8, 4, 0, 0, 0, 0x1C, 0, 0, 0, .. "VP8 "u8, 1, 0, 0, 0, 7, 0, .. "EXIF"u8, 3, 0, 0, 0, 1, 2, 3, 0];
        var light = Cleaned(webp)!;
        Check.That(light.AsSpan().IndexOf("EXIF"u8) < 0 && light[20] == 0x10 && BinaryPrimitives.ReadUInt32LittleEndian(light.AsSpan(4)) == light.Length - 8);
    }

    public void TheSecondPictureOfAPhoneStaysBehind()
    {
        // Two scans, a restart and a plain 0xFF inside: none of them is the end.
        byte[] first = [0xFF, 0xD8, .. Segment(0xDB, 1), .. Segment(0xDA, 1), 5, 0xFF, 0, 6, 0xFF, 0xD3, 7, .. Segment(0xC4, 2), .. Segment(0xDA, 2), 8, 0xFF, 0xD9];
        Check.Same(null, Cleaned(first));
        byte[] second = [0xFF, 0xD8, .. Segment(0xE1, Exif(1, true)), 0xFF, 0xD9];
        Check.That(Cleaned([.. first, .. second])!.AsSpan().SequenceEqual(first));
        byte[] announced = [0xFF, 0xD8, .. Segment(0xE2, [.. "MPF\0"u8, 1, 2]), .. first[2..], .. second];
        Check.That(Cleaned(announced)!.AsSpan().SequenceEqual(first));
    }

    public void DamagedPhotosAreLeftAsTheyAre()
    {
        var random = new Random(3);
        byte[] whole = [0xFF, 0xD8, .. Segment(0xE1, Exif(6, true)), .. Segment(0xDB, 1), 0xFF, 0xDA, 1, 2, 3];
        for (var turn = 0; turn < 20_000; turn++)
        {
            var broken = whole[..random.Next(1, whole.Length)];
            for (var count = 0; count < 3; count++) broken[random.Next(broken.Length)] = (byte)random.Next(256);
            _ = Cleaned(broken);
        }
        foreach (var start in new byte[][] { [0x89, .. "PNG\r\n"u8, 26, 10, 0xFF, 0xFF, 0xFF, 0xFF, 1, 1, 1, 1, 1, 1, 1, 1], [.. "RIFF\0\0\0\0WEBPVP8 "u8, 0xFF, 0xFF, 0xFF, 0x7F, 1], [], [0xFF] })
            try { _ = Cleaned(start); } catch (OverflowException error) { throw new InvalidOperationException("a damaged picture ends the program", error); }
    }
}

internal sealed class FilesTests
{
    private static FileEntry File(string path, string kind = "file", ulong size = 10, bool writable = true) => new(path, path.Split('/')[^1], kind, size, 2, true, writable, 1_000);

    private static FilesModel Open(Stage stage)
    {
        stage.Online();
        stage.Server.Section = Section.Files;
        return stage.Server.Files;
    }

    public void FoldersFirstThenTheNamesAsTheExplorerSortsThem()
    {
        using var stage = new Stage();
        var files = Open(stage);
        Check.That(stage.Sent<FilesListCommand>().Path == "/" && stage.Sent<FilesWatchAllCommand>().Paths.SequenceEqual(["/"]) && files.Shelf.Text == "Shelf_Loading");
        stage.Tell(new FilesEvent("/", [File("/photo 10.jpg"), File("/photo 2.jpg"), File("/Zoo", "folder"), File("/été", "uploads")], true, true, false, 5_000_000));
        Check.Same("été Zoo photo 2.jpg photo 10.jpg", string.Join(' ', files.Entries.Select(file => file.Name)));
        Check.That(files.Shelf.Text is null && files.RoomText.StartsWith("File_Room(5", StringComparison.Ordinal));
        files.Open(files.Entries[1]);
        Check.That(files.Path == "/Zoo" && files.Entries.Count == 0 && stage.Sent<FilesListCommand>().Path == "/Zoo" && files.CanGoUp);
        Check.Same("Jardin partagé|/ Zoo|/Zoo", string.Join(' ', files.Crumbs.Select(crumb => $"{crumb.Name}|{crumb.Path}")));
        // What comes for the folder one left is not shown in this one.
        stage.Tell(new FilesEvent("/", [File("/x"), File("/Zoo", "folder")], true, true, false));
        Check.Same(0, files.Entries.Count);
        stage.Tell(new FilesEvent("/Zoo", [], true, true, false));
        Check.Same("File_Empty", files.Shelf.Text);
        files.GoBack();
        Check.That(files.Path == "/" && !files.CanGoBack);
        files.Go("/Zoo/a/b");
        files.GoUp();
        Check.Same("/Zoo/a", files.Path);
    }

    public void ALargeFolderShowsAtOnceThenWhole()
    {
        using var stage = new Stage();
        var files = Open(stage);
        stage.Tell(new FilesEvent("/", [File("/b"), File("/a")], true, false, false));
        Check.That(files.Entries.Count == 2 && files.Shelf.IsLoading && files.Shelf.Text is null);
        stage.Tell(new FilesEvent("/", [File("/c")], false, true, true));
        Check.That(files.Entries.Count == 3 && files.IsTruncated && !files.Shelf.IsLoading);
        // Read again, what is on screen stays until the new list is whole.
        stage.Tell(new FilesChangedEvent("/"));
        stage.Tell(new FilesChangedEvent("/"));
        stage.Thread.Advance(1);
        Check.Same(2, stage.Count<FilesListCommand>());
        stage.Tell(new FilesEvent("/", [File("/z")], true, false, false));
        Check.Same(3, files.Entries.Count);
        stage.Tell(new FilesEvent("/", [], false, true, false));
        Check.Same("z", files.Entries.Single().Name);
    }

    public void WhatTheAccountMayDo()
    {
        using var stage = new Stage();
        var files = Open(stage);
        stage.Tell(new FilesEvent("/", [File("/a"), File("/In", "uploads"), File("/Box", "dropbox", writable: false)], true, true, false));
        Check.That(!files.CanUpload && files.CanCreate, "no right to send anywhere");
        var (box, uploads, file) = (files.Entries.Single(item => item.Name == "Box"), files.Entries.Single(item => item.Name == "In"), files.Entries.Single(item => item.Name == "a"));
        Check.That(file is { CanDownload: true, CanDelete: true, CanRename: false } && !box.CanDelete && uploads.CanDownload);
        files.Open(uploads);
        Check.That(files.CanUpload);
        files.Go("/Box");
        Check.That(!files.CanUpload && !files.CanCreate);
    }

    public void NamesAndChanges()
    {
        using var stage = new Stage();
        var files = Open(stage);
        stage.Tell(new FilesEvent("/", [File("/a")], true, true, false));
        foreach (var name in new[] { "", "  ", ".", "..", "a/b", "a\nb", new string('é', 200) }) Check.That(files.Problem(name) is not null, name);
        Check.Same(null, files.Problem("Été 2026 : photos"));
        string? told = "?";
        files.Create(" Neuf ", problem => told = problem);
        Check.Same("/Neuf", stage.Sent<FilesCreateFolderCommand>().Path);
        stage.Answer("file_exists");
        Check.Same("Reason_file_exists", told);
        files.Rename(files.Entries[0], "b", problem => told = problem);
        Check.That(stage.Sent<FilesMoveCommand>() is { Path: "/a", To: "/b" });
        stage.Answer();
        Check.That(told is null && stage.Count<FilesListCommand>() == 2, "the folder is read again");
    }

    public void ATransferFromItsStartToItsEnd()
    {
        using var stage = new Stage();
        var files = Open(stage);
        stage.Tell(new FilesEvent("/", [File("/film.mp4", size: 1_000_000)], true, true, false));
        files.Download(files.Entries, "C:\\D");
        Check.That(stage.Sent<TransferDownloadCommand>() is { Path: "/film.mp4", Size: 1_000_000 });
        TransferEvent Told(string state, ulong done = 0, double speed = 0, string? reason = null) => new(5, false, "film.mp4", state, 3, done, 1_000_000, speed, "C:\\D\\film.mp4", "/film.mp4", reason);
        stage.Tell(Told("waiting"));
        var transfer = stage.Server.Transfers.All.Single();
        Check.That(transfer.IsUncertain && stage.Server.HasTransfers);
        stage.Tell(Told("queued"));
        Check.Same("Transfer_Queued(3)", transfer.Detail);
        stage.Tell(Told("running", 250_000, 5_000));
        Check.That(transfer.Percent == 25 && transfer.Detail.EndsWith("Transfer_Minutes(3))", StringComparison.Ordinal), transfer.Detail);
        stage.Tell(Told("failed", 250_000, reason: "interrupted"));
        Check.That(transfer is { CanRetry: true, IsOver: true, Detail: "Reason_interrupted" } && !stage.Server.HasTransfers);
        transfer.Retry.Execute(null);
        Check.Same(2, stage.Count<TransferDownloadCommand>());
        stage.Tell(Told("running", 250_000) with { Transfer = 6 });
        stage.Tell(Told("finished", 1_000_000) with { Transfer = 6 });
        var again = stage.Server.Transfers.All.Single();
        Check.That(again.CanShowFile && again.Percent == 100);
        stage.Server.Transfers.ClearFinished.Execute(null);
        Check.That(!stage.Server.Transfers.HasAny);
        // Refused at once, it leaves no trace, and the next one is not taken for it.
        files.Download(files.Entries, "C:\\D");
        stage.Answer("already_running");
        files.Upload(["C:\\x"]);
        Check.That(stage.Count<TransferUploadCommand>() == 0, "no right to send here");
        files.Download(files.Entries, "C:\\D");
        stage.Tell(Told("running", 1) with { Transfer = 9 });
        stage.Server.Disconnect.Execute(null);
        Check.That(stage.Server.Transfers.All.Single() is { IsOver: true, CanRetry: false });
    }

    public void AWholeFolder()
    {
        using var stage = new Stage();
        var files = Open(stage);
        stage.Tell(new FilesEvent("/", [File("/Photos", "folder"), File("/Box", "dropbox")], true, true, false));
        files.Download([files.Entries[1]], "C:\\D");
        Check.That(stage.Sent<TransferDownloadCommand>() is { Path: "/Photos", Whole: true, Size: null });
        TransferEvent Told(string state, uint done, uint skipped = 0) => new(5, false, "Photos", state, 0, done * 10, 30, 0, "C:\\D\\Photos", "/Photos", null, 3, done, skipped);
        stage.Tell(Told("connecting", 0));
        var transfer = stage.Server.Transfers.All.Single();
        Check.That(transfer.IsFolder && transfer.Detail == "Transfer_Listing");
        stage.Tell(Told("finished", 3));
        Check.That(transfer.CanShowFile && transfer.Detail.StartsWith("Transfer_Whole(3", StringComparison.Ordinal));
        stage.Tell(Told("finished", 2, skipped: 1));
        Check.That(transfer.Detail.StartsWith("Transfer_WholePart(2", StringComparison.Ordinal), transfer.Detail);
    }

    public void FilesInTheBoards()
    {
        using var stage = new Stage(answers: true);
        stage.Model.Start();
        stage.Thread.Run();
        var server = stage.Server;
        server.Section = Section.Boards;
        stage.Thread.Run();
        var boards = server.Boards;
        boards.SelectedBoard = boards.Boards.First(board => board.Name == "Jardin");
        stage.Thread.Run();
        boards.SelectedThread = boards.Threads[0];
        stage.Thread.Run();
        var path = Path.Combine(Path.GetTempPath(), $"wired-{Guid.NewGuid():N}.txt");
        System.IO.File.WriteAllText(path, "ici");
        try
        {
            Check.That(boards.CanAttach && !boards.SendReply.CanExecute(null));
            boards.Attach([path]);
            boards.SendReply.Execute(null);
            stage.Thread.Run();
            Check.That(boards.Posts[^1].Attachments.Count == 1 && !boards.Files.HasAny && !boards.IsSending, "a file alone is an answer");
            var files = boards.NewFiles();
            files.Add([path], _ => { });
            string? problem = "?";
            boards.Start("Plan", "", files, told => problem = told);
            stage.Thread.Run();
            Check.That(problem is null && !files.HasAny && stage.Sent<ThreadCreateCommand>().Files!.Single() == path);
            // Another thread: the files of the first do not follow.
            boards.Attach([path]);
            boards.SelectedThread = boards.Threads[^1];
            Check.That(!boards.Files.HasAny);
        }
        finally { System.IO.File.Delete(path); }
        boards.Quote(new PostModel(server, new Post("p", "Bob", "Vois\n\n[a](attachment://1)", false, 0, []), boards.SelectedThread!));
        Check.That(!boards.Draft.Contains("attachment", StringComparison.Ordinal), "a file quoted is not a file joined");
    }

    public void TheDemonstrationOfTheFiles()
    {
        using var stage = new Stage(answers: true);
        stage.Model.Start();
        stage.Thread.Run();
        var server = stage.Server;
        server.Section = Section.Files;
        stage.Thread.Run();
        Check.That(server.Files.Entries.Count == 7 && server.Files.CanUpload);
        server.Files.Open(server.Files.Entries.Single(file => file.Name == "Photos"));
        stage.Thread.Run();
        Check.Same("Jardin 10.jpg", server.Files.Entries[9].Name);
        server.Files.Download([server.Files.Entries[0]], "/tmp");
        for (var step = 0; step < 30; step++) stage.Thread.Advance(0.5);
        Check.That(server.Transfers.All.Single().IsFinished);
        var picture = server.Chats[0].Transcript.Lines.SelectMany(line => line.Attachments).First(attachment => attachment.IsImage);
        picture.Show();
        stage.Thread.Run();
        Check.That(picture.Preview is { Length: > 10_000 });
        FileCard? card = null;
        server.Files.Look(server.Files.Entries[0], found => card = found);
        stage.Thread.Run();
        Check.That(card is { Lines.Count: > 4 });
    }
}
