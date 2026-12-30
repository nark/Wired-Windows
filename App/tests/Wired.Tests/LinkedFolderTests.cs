using Wired.Bridge;
using Wired.ViewModels;
using Wired.ViewModels.Demo;

namespace Wired.Tests;

/// <summary>The folders of linked servers, and those shared with them.</summary>
internal sealed class LinkedFolderTests
{
    private const string There = "The Workshop", Root = "/Shared by The Workshop";
    private static readonly string Print = string.Concat(Enumerable.Repeat("77d0", 16));

    private static FileEntry Own(string path, string kind = "folder", params string[] readers) => new(path, path.Split('/')[^1], kind, 0, 0, true, true, SharedWith: readers.Length > 0 ? readers : null);
    private static FileEntry Away(string path, string kind = "folder", bool isThere = true) => new(path, path.Split('/')[^1], kind, kind == "file" ? 10u : 0, 0, true, true, null, null, There, isThere);
    private static LinkedServer Link(string name, string[]? shares = null, uint offered = 0, string[]? offers = null) => new(name, name, "a", Print, Print, "connected", offered == 0, 0, 1, SharedFolders: shares, OfferedFolders: offers, OfferedFolderCount: offered);
    private static void List(Stage stage, string path, params FileEntry[] files) => stage.Tell(new FilesEvent(path, files, true, true, false));

    private static FilesModel Enter(Stage stage, FilesLayout layout = FilesLayout.Columns)
    {
        stage.Online();
        stage.Tell(new ServerEvent("X", "", "1", "", 3, 5_000, 0, "c", true, 1, false, null, "3.6", "3.6"));
        stage.Tell(new PrivilegesEvent(["wired.account.settings.set_settings", "wired.account.board.rename_boards", "wired.account.board.delete_boards", "wired.account.file.search_files", "wired.account.file.get_info", "wired.account.file.move_files", "wired.account.file.delete_files",
                                        "wired.account.file.create_links", "wired.account.file.set_label", "wired.account.file.create_directories", "wired.account.transfer.download_files", "wired.account.transfer.upload_files", "wired.account.transfer.upload_anywhere"]));
        stage.Tell(new LinksEvent([Link(There)], []));
        stage.Server.Files.Layout = layout;
        stage.Server.Section = Section.Files;
        stage.Thread.Run();
        List(stage, "/", Away(Root), Own("/Photos"), Own("/Zebra"));
        return stage.Server.Files;
    }

    public void ItHasTheNameOfItsServerAndComesLast()
    {
        using var stage = new Stage();
        var files = Enter(stage);
        Check.Same($"Photos|Zebra|{There}", string.Join('|', files.Entries.Select(file => file.Name)));
        Check.That(files.Entries[^1] is { IsShareRoot: true, IsAway: false } && !files.Entries[0].IsFromElsewhere);
        files.Go(Root + "/Plans");
        Check.Same($"{There}|Plans", string.Join('|', files.Crumbs.Skip(1).Select(crumb => crumb.Name)));
        // Given another name here, it has that one.
        List(stage, "/", Away("/The neighbours"));
        Check.Same("The neighbours /The neighbours/Plans", $"{files.Columns[0].Entries[0].Name} {files.Path}");
    }

    public void NothingIsChangedInIt()
    {
        using var stage = new Stage();
        var files = Enter(stage);
        var photos = files.Entries[0];
        files.Go(Root);
        List(stage, Root, Away(Root + "/Plans"), Away(Root + "/a.txt", "file"));
        Check.Same($"Linked_SharedBy({There})", files.SourceText);
        Check.That(files is { CanUpload: false, CanCreate: false, CanUploadFolder: false });
        var (plans, text) = (files.Entries[0], files.Entries[1]);
        foreach (var file in new[] { plans, text }) Check.That(file is { CanRename: false, CanDelete: false, CanLabel: false, CanDownload: true, CanLook: true } && !file.CanLeave(true) && !file.CanLeave(false));
        Check.That(text.CanPreview && photos is { CanRename: true, CanDelete: true });
        foreach (var isLink in new[] { true, false })
        {
            Check.Same($"Linked_FilesReadOnly({There})", files.Weigh(files.Hold([photos]), plans, isLink).Text);
            Check.That(!files.Weigh(files.Hold([text]), photos, isLink).IsPossible);
        }
        Check.Same($"Linked_FilesReadOnly({There})", files.WeighUpload(plans).Text);
        files.Upload([typeof(LinkedFolderTests).Assembly.Location], plans);
        Check.Same(0, stage.Count<TransferUploadCommand>());
        // A search is for this server only.
        files.Find("a");
        Check.That(files is { IsSearching: true, HasSearchFolder: false, HasSource: false } && stage.Sent<FilesSearchCommand>().Folder is null);
    }

    public void ItsFilesAreFetchedWithItsName()
    {
        using var stage = new Stage();
        var files = Enter(stage);
        files.Go(Root);
        List(stage, Root, Away(Root + "/Plans"), Away(Root + "/a.txt", "file"));
        files.Download(files.Entries, "/tmp");
        stage.Thread.Run();
        Check.Same($"{There} {There}", $"{stage.Bridge.Sent.Select(sent => sent.Command).OfType<TransferDownloadCommand>().First().Origin} {stage.Sent<TransferDownloadCommand>().Origin}");
        stage.Tell(new TransferEvent(5, false, "Plans", "queued", 3, 0, 100, 0, "", Root + "/Plans", Origin: There));
        var transfer = stage.Server.Transfers.All[0];
        Check.Same($"Transfer_QueuedAway({There},3) Transfer_From({There})", $"{transfer.Detail} {transfer.ServerName}");
        stage.Tell(new TransferEvent(5, false, "Plans", "failed", 0, 40, 100, 0, "", Root + "/Plans", "interrupted", Origin: There));
        Check.That(transfer.CanTryAgain && TransferModel.Restore(stage.Server, transfer.Kept!).Asked is TransferDownloadCommand { Origin: There });
    }

    public void TooManyAtOnceIsSaid()
    {
        using var stage = new Stage();
        var files = Enter(stage);
        files.Go(Root);
        List(stage, Root, Away(Root + "/a.txt", "file"));
        List(stage, "/", Away(Root), Own("/b.txt", "file"));
        string? told = null;
        foreach (var (file, code, expected) in new[] { (files.Entries[0], "internal_error", $"Linked_PreviewLater({There})"), (files.Entries[0], "link_unreachable", $"Linked_Away({There})"), (files.Columns[0].Entries.First(one => one.Name == "b.txt"), "internal_error", "Reason_internal_error") })
        {
            files.Preview(file, (_, problem) => told = problem);
            stage.Answer(code);
            Check.Same(expected, told);
        }
    }

    public void AwayItIsGreyedAndComesBack()
    {
        foreach (var layout in new[] { FilesLayout.Columns, FilesLayout.List })
        {
            using var stage = new Stage();
            var files = Enter(stage, layout);
            files.Go(Root + "/Plans");
            List(stage, Root + "/Plans", Away(Root + "/Plans/a.txt", "file"));
            Check.That(stage.Sent<FilesWatchAllCommand>().Paths.Contains(Root), "its first folder is watched");
            var file = files.Entries[0];
            files.Reload();
            files.Folder.Shelf.Load();
            stage.Answer("link_unreachable");
            Check.Same($"Linked_Away({There}) Linked_Away({There})", $"{files.SourceText} {files.Shelf.Problem}");
            Check.That(file is { IsAway: true, CanDownload: false, CanPreview: false });
            // Back: said of its first folder only.
            var asked = stage.Count<FilesListCommand>();
            stage.Tell(new FilesChangedEvent(Root));
            stage.Thread.Advance(1);
            Check.That(stage.Count<FilesListCommand>() > asked);
            List(stage, Root + "/Plans", Away(Root + "/Plans/a.txt", "file"));
            Check.That(files.Entries[0] is { IsAway: false, CanDownload: true } && files.SourceText == $"Linked_SharedBy({There})");
        }
    }

    public void OneKnowsWhoElseReads()
    {
        using var stage = new Stage();
        var files = Enter(stage);
        List(stage, "/", Own("/Photos", readers: [There, "Night Radio"]), Own("/Zebra"));
        Check.That(!files.HasSource);
        files.Go("/Photos");
        Check.That(files.SourceText!.StartsWith("Linked_AlsoRead", StringComparison.Ordinal) && files.SourceTip == $"{There}, Night Radio" && files.CanUpload);
        files.Go("/Zebra");
        Check.That(!files.HasSource);
        List(stage, "/", Own("/Photos"), Own("/Zebra"));
        files.Go("/Photos");
        Check.That(!files.HasSource);
    }

    public void OnlyWhatWasSharedIsMarked()
    {
        using var stage = new Stage();
        var files = Enter(stage);
        Check.Same($"False False True Linked_BoardName({There})", $"{files.Entries[0].HasMark} {files.Entries[1].HasMark} {files.Entries[2].HasMark} {files.Entries[2].MarkTip}");
        // Shared while one looks inside: the mark comes, the choice stays, and what it holds is asked for again.
        files.Go("/Photos");
        List(stage, "/Photos", Own("/Photos/Garden"), Own("/Photos/a.jpg", "file"));
        var photos = files.Columns[0].Entries[0];
        var garden = files.Entries[0];
        files.Choose(files.Folder, [garden]);
        var asked = stage.Count<FilesListCommand>();
        List(stage, "/", Own("/Photos", readers: There), Own("/Zebra"));
        stage.Thread.Advance(1);
        Check.That(stage.Count<FilesListCommand>() > asked && files.Selection.Single() == garden);
        Check.Same($"True Linked_AlsoRead({There}) {FilesModel.ReadersGlyph}", $"{photos.HasMark} {photos.MarkTip} {photos.MarkGlyph}");
        List(stage, "/Photos", Own("/Photos/Garden", readers: There), Own("/Photos/a.jpg", "file", There));
        Check.That(!garden.HasMark && files.Entries.All(file => !file.HasMark) && files.Selection.Single() == garden);
        // One inside that others read too.
        List(stage, "/Photos", Own("/Photos/Garden", readers: [There, "Night Radio"]), Own("/Photos/a.jpg", "file", There));
        Check.That(garden.HasMark);
        List(stage, "/", Own("/Photos"), Own("/Zebra"));
        Check.That(!photos.HasMark);

        // The boards and the chats, by the same rule.
        Board Of(string path, string? origin = null, params string[] readers) => new(path, true, true, origin, origin is null ? null : true, readers.Length > 0 ? readers : null);
        stage.Tell(new BoardsEvent([Of("Tools", null, There), Of("Tools/Lathes", null, There), Of("Tools/Saws", null, There, "Night Radio"), Of("Quiet"), Of("Shared by X", "X"), Of("Shared by X/Seeds", "X")]));
        Check.Same("Tools Tools/Saws", string.Join(' ', stage.Server.Boards.Boards.Where(board => board.IsSharedHere).Select(board => board.Path)));
        Check.That(stage.Server.Boards.Boards.First(board => board.Path == "Tools").ToString().EndsWith($"Linked_AlsoRead({There})", StringComparison.Ordinal));
        ChatModel Chat(string? origin, params string[] readers) => new(stage.Server, new Chat(9, "A", true, false, false, Origin: origin, SharedWith: readers));
        Check.That(Chat(null, There) is { IsSharedHere: true } shared && shared.MarkTip == $"Linked_AlsoRead({There})" && Chat(null) is { IsSharedHere: false, MarkTip: null } && Chat("X") is { IsSharedHere: false });
    }

    public void AFolderIsSharedToBeRead()
    {
        using var stage = new Stage();
        var files = Enter(stage);
        Check.That(files.CanShare(files.Entries[0]) && !files.CanShare(files.Entries[^1]) && !files.CanShare(files.FolderAt("/")));
        (ShareDraft? draft, string? wrong) = (null, null);
        void Ask(string path, params string[] links) { files.Share(files.FolderAt(path), (made, problem) => (draft, wrong) = (made, problem)); stage.Tell(new FolderSharesEvent(path, links)); }
        Ask("/Photos");
        Check.That(draft is { HasWriting: false, HasPrivate: false, CanSave: false });
        draft!.Choices[0].IsChosen = true;
        Check.Same($"Linked_ShareFolderOne({There}) Linked_Share", $"{draft.Consequence} {draft.SaveText}");
        draft.Save(_ => { });
        Check.Same($"/Photos {There}", $"{stage.Sent<FolderShareCommand>().Path} {string.Join(',', stage.Sent<FolderShareCommand>().Links)}");
        stage.Answer();
        // One with its own rights: a drop box never, a restricted one with a word.
        List(stage, "/", Own("/Box", "dropbox"));
        FilesInfoEvent About(Rights rights) => new(Own("/Box", "dropbox"), "", "", "", Rights: rights);
        Ask("/Box");
        stage.Tell(About(new("a", true, true, "", false, false, false, true)));
        Check.Same("Linked_NoDropBox", wrong);
        Ask("/Box");
        stage.Tell(About(new("a", true, true, "g", true, true, false, false)));
        Check.Same("Linked_ShareFolderPrivate", draft?.PrivateText);
        // Its window of rights warns.
        stage.Tell(new LinksEvent([Link(There, ["/Photos"])], []));
        Check.That(files.SharedWarning("/Photos") is not null && files.SharedWarning("/Box") is null && stage.Server.Administration.Links.All[0].SharedText.Contains("Linked_FolderNamed(Photos)", StringComparison.Ordinal));
    }

    public void WhatIsOfferedIsShownAndHidden()
    {
        using var stage = new Stage();
        var files = Enter(stage);
        stage.Tell(new LinksEvent([Link(There, offered: 2)], []));
        Check.That(stage.Server.Administration.Links.Offers.Single().OfferText.StartsWith($"Linked_OffersSome({There})", StringComparison.Ordinal));
        stage.Tell(new LinksEvent([Link(There, offered: 1, offers: ["Plans"])], []));
        Check.That(stage.Server.Administration.Links.Offers.Single().OfferText.Contains("Linked_FolderNamed(Plans)", StringComparison.Ordinal));
        // Its name and its rights are those of its board, whether it shares one or not.
        var branch = files.BranchOf(files.Entries[^1])!;
        Check.That(files.BranchOf(files.Entries[0]) is null && stage.Server.Boards.CanRenameBoard(branch) && stage.Server.Boards.CanDeleteBoard(branch));
        stage.Server.Boards.Rename(branch, "The neighbours", _ => { });
        Check.Same("Shared by The Workshop The neighbours", $"{stage.Sent<BoardRenameCommand>().Path} {stage.Sent<BoardRenameCommand>().To}");
        stage.Server.Boards.Delete(branch, _ => { });
        Check.Same("Shared by The Workshop", stage.Sent<BoardDeleteCommand>().Path);
    }

    public void AVisitThroughTheDemonstration()
    {
        var thread = new HandThread(new HandClock());
        using var bridge = new DemoBridge { HasLinks = true };
        var store = new DemoStore();
        using var model = new AppModel(bridge, store, store, store, store, new KeyTexts(), thread);
        var server = model.Servers[0];
        void Go(Action act) { act(); thread.Run(); thread.Advance(1); }
        Go(() => server.Connect.Execute(null));
        Go(() => server.Section = Section.Boards);
        Go(() => server.Section = Section.Files);
        Go(() => server.Files.Go(Root + "/Plans"));
        Check.That(server.Files is { Entries.Count: 3, HasSource: true });
        Go(() => server.Files.Go("/"));
        ShareDraft? draft = null;
        Go(() => server.Files.Share(server.Files.Entries.First(file => file.Name == "Photos"), (made, _) => draft = made));
        Go(() => { draft!.Choices[0].IsChosen = true; draft.Save(_ => { }); });
        Go(() => server.Files.Go("/Photos"));
        Check.That(server.Files.HasSource);
        Go(() => server.Files.Go("/"));
        Go(() => server.Administration.Links.Hide(server.Administration.Links.All.First(link => link.Name == There), _ => { }));
        Check.That(server.Files.Entries.All(file => !file.IsFromElsewhere));
    }
}
