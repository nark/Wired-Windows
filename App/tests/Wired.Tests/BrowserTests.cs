using Wired.Bridge;
using Wired.ViewModels;

namespace Wired.Tests;

internal sealed class BrowserTests
{
    private static FileEntry File(string path, string kind = "file", ulong size = 10, long time = 1_000, uint? label = null) => new(path, path.Split('/')[^1], kind, size, 2, true, true, time, label);
    private static FileEntry Folder(string path) => File(path, "folder");
    private static readonly string[] Rights = ["wired.account.file.move_files", "wired.account.file.create_links", "wired.account.file.create_directories", "wired.account.file.delete_files", "wired.account.file.set_label",
                                               "wired.account.transfer.upload_files", "wired.account.transfer.upload_anywhere", "wired.account.transfer.download_files"];

    private static FilesModel Open(Stage stage, FilesLayout layout = FilesLayout.Columns)
    {
        stage.Online();
        stage.Tell(new PrivilegesEvent(Rights));
        stage.Server.Files.Layout = layout;
        stage.Server.Section = Section.Files;
        return stage.Server.Files;
    }

    private static void List(Stage stage, string path, params FileEntry[] entries) => stage.Tell(new FilesEvent(path, entries, true, true, false));
    private static FileModel At(FilesModel files, string path) => files.Columns.SelectMany(column => column.Entries).Concat(files.Rows.Select(row => row.File)).First(file => file.Path == path);
    private static string Shown(FilesModel files) => string.Join(' ', files.Columns.Select(column => column.Path));
    private static string Rows(FilesModel files) => string.Join(' ', files.Rows.Select(row => new string('.', row.Level) + row.File.Name));

    public void ColumnsOpenOneBesideTheOther()
    {
        using var stage = new Stage();
        var files = Open(stage);
        List(stage, "/", Folder("/A"), Folder("/B"), File("/x.txt"));
        files.Choose(files.Columns[0], [At(files, "/A")]);
        Check.That(Shown(files) == "/ /A" && files.Path == "/A" && files.Selection.Single().Path == "/A" && files.Shown!.Name == "A");
        List(stage, "/A", Folder("/A/In"), File("/A/y.txt"));
        files.Choose(files.Columns[1], [At(files, "/A/In")]);
        List(stage, "/A/In");
        Check.That(Shown(files) == "/ /A /A/In" && stage.Sent<FilesWatchAllCommand>().Paths.SequenceEqual(["/", "/A", "/A/In"]));
        // A file closes what was open beside, and is what the page is about.
        files.Choose(files.Columns[1], [At(files, "/A/y.txt")]);
        Check.That(Shown(files) == "/ /A" && files.Shown!.Name == "y.txt" && files.CanUpload);
        // The background: nothing in it, and the folder is what one looks at again.
        files.Choose(files.Columns[1], []);
        Check.That(Shown(files) == "/ /A" && files.Selection.Single().Path == "/A");
        files.Choose(files.Columns[0], [At(files, "/A"), At(files, "/x.txt")]);
        Check.That(Shown(files) == "/" && files.Selection.Count == 2 && files.Shown is null);
        // The list of a folder one has left adds no column.
        files.Choose(files.Columns[0], [At(files, "/A")]);
        files.Choose(files.Columns[0], [At(files, "/B")]);
        List(stage, "/A", File("/A/late"));
        Check.That(Shown(files) == "/ /B" && files.Entries.Count == 0);
        files.GoBack();
        Check.That(files.Path == "/A" && files.CanGoForward && files.Columns[0].ChosenFiles.Single().Path == "/A");
        files.GoForward();
        Check.That(files.Path == "/B" && !files.CanGoForward);
    }

    public void AFolderReadAgainKeepsWhatIsChosen()
    {
        using var stage = new Stage();
        var files = Open(stage);
        List(stage, "/", Folder("/A"));
        files.Open(At(files, "/A"));
        List(stage, "/A", File("/A/1"), File("/A/2"), File("/A/3"));
        var (column, two) = (files.Columns[1], At(files, "/A/2"));
        files.Choose(column, [two]);
        var resets = 0;
        column.Entries.CollectionChanged += (_, change) => { if (change.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset) resets++; };
        // Someone sends a file in a folder on the way, then in this one: each is read again, once.
        var lists = stage.Count<FilesListCommand>();
        stage.Tell(new FilesChangedEvent("/"));
        for (var turn = 0; turn < 5; turn++) stage.Tell(new FilesChangedEvent("/A"));
        stage.Thread.Advance(1);
        Check.Same(lists + 2, stage.Count<FilesListCommand>());
        List(stage, "/A", File("/A/0"), File("/A/2", size: 99), File("/A/3"));
        Check.That(column.ChosenFiles.Single() == two && files.Selection.Single() == two && two.SizeText.StartsWith("99", StringComparison.Ordinal) && resets == 0, "the same file, brought up to date");
        Check.Same("0 2 3", string.Join(' ', column.Entries.Select(file => file.Name)));
        // A change that comes while the folder is being read is not lost.
        stage.Tell(new FilesChangedEvent("/A"));
        stage.Thread.Advance(1);
        lists = stage.Count<FilesListCommand>();
        stage.Tell(new FilesChangedEvent("/A"));
        stage.Thread.Advance(1);
        List(stage, "/A", File("/A/2"));
        stage.Thread.Advance(1);
        Check.Same(lists + 1, stage.Count<FilesListCommand>());
        List(stage, "/A");
        Check.That(files.Selection.All(file => file != two), "it is gone");
    }

    public void WhatOneSendsShows()
    {
        using var stage = new Stage();
        var files = Open(stage);
        List(stage, "/", Folder("/E\u0301te\u0301"));
        files.Open(files.Entries[0]);
        List(stage, "/E\u0301te\u0301");
        files.Upload(["C:\\x.txt"], files.FolderAt("/"));
        Check.Same("/", stage.Sent<TransferUploadCommand>().Folder);
        files.Upload(["C:\\y.txt"]);
        var lists = stage.Count<FilesListCommand>();
        TransferEvent Told(ulong id, string state, string path, string? reason = null) => new(id, true, path.Split('/')[^1], state, 0, 1, 1, 0, "C:\\x", path, reason);
        stage.Tell(Told(1, "running", "/x.txt"));
        stage.Tell(Told(2, "running", "/E\u0301te\u0301/y.txt"));
        stage.Tell(Told(1, "finished", "/x.txt"));
        stage.Tell(Told(2, "finished", "/Été/y.txt"));
        stage.Thread.Advance(1);
        Check.Same(lists + 2, stage.Count<FilesListCommand>());
        string? told = null;
        stage.Model.Told += (text, _) => told = text;
        files.Upload(["C:\\x.txt"], files.FolderAt("/"));
        stage.Tell(Told(3, "failed", "/x.txt", "file_exists"));
        Check.Same("File_Exists(x.txt)", told);
    }

    public void MovingWithTheMouse()
    {
        using var stage = new Stage();
        var files = Open(stage);
        List(stage, "/", Folder("/A"), Folder("/B"), File("/x"), File("/y"), new("/Box", "Box", "dropbox", 0, 0, false, false, 1), new("/In", "In", "uploads", 0, 0, true, true, 1));
        files.Open(At(files, "/A"));
        List(stage, "/A", Folder("/A/In"));
        var (a, b, x, y, inside) = (At(files, "/A"), At(files, "/B"), At(files, "/x"), At(files, "/y"), At(files, "/A/In"));
        string Weighed(IReadOnlyList<FileModel> held, FileModel folder, bool isLink = false) => files.Weigh(files.Hold(held), folder, isLink).Text;
        Check.Same("Drop_Move(B)", Weighed([x, y], b));
        Check.Same("Drop_Link(B)", Weighed([x], b, isLink: true));
        Check.Same("Drop_Itself", Weighed([a], a));
        Check.Same("Drop_Itself", Weighed([a, x], inside));
        Check.Same("Drop_There", Weighed([x], files.FolderAt("/")));
        Check.Same("Drop_NoRight", Weighed([x], At(files, "/Box")));
        Check.Same("Drop_NotFolder", Weighed([x], y));
        Check.Same("Drop_Send(B)", files.WeighUpload(b).Text);
        Check.That(files.Hold([a, inside]).Files.Single() == a, "what is inside goes along");
        Check.Same("Drop_OtherServer", stage.Model.Servers[1].Files.Weigh(files.Hold([x]), b, false).Text);

        string? told = "?";
        files.Take(files.Hold([x, y]), b, false, problem => told = problem);
        var moves = stage.Bridge.Sent.Select(sent => sent.Command).OfType<FilesMoveCommand>().ToList();
        Check.That(moves is [{ Path: "/x", To: "/B/x" }, { Path: "/y", To: "/B/y" }] && told == "?");
        var lists = stage.Count<FilesListCommand>();
        var last = (ulong)stage.Bridge.Sent.Count + stage.Server.Session;
        stage.Tell(new RequestDoneEvent(last - 1));
        stage.Tell(new RequestFailedEvent(last, "file_exists", ""));
        Check.That(told == "File_SomeRefused(1,2,Reason_file_exists)" && stage.Count<FilesListCommand>() == lists + 1, $"{told}");
        // The folder one is in is moved: one goes along.
        files.Take(files.Hold([a]), b, false, _ => { });
        stage.Answer();
        Check.That(files.Path == "/B/A" && Shown(files) == "/ /B /B/A");
        List(stage, "/", Folder("/B"));
        List(stage, "/B", Folder("/B/A"));
        List(stage, "/B/A", Folder("/B/A/In"));
        Check.Same("/B/A", files.Path);
        files.Take(files.Hold([At(files, "/B/A/In")]), files.FolderAt("/"), true, _ => { });
        Check.That(stage.Sent<FilesLinkCommand>() is { Path: "/B/A/In", To: "/In" });
    }

    public void AFolderDeletedUnderOnesEyes()
    {
        using var stage = new Stage();
        var files = Open(stage);
        string? told = null;
        stage.Model.Told += (text, _) => told = text;
        List(stage, "/", Folder("/A"));
        files.Open(At(files, "/A"));
        List(stage, "/A", Folder("/A/In"));
        files.Open(At(files, "/A/In"));
        List(stage, "/A/In", File("/A/In/x"));
        stage.Tell(new FilesChangedEvent("/A", true));
        Check.That(files.Path == "/" && Shown(files) == "/" && told == "File_FolderGone(A)" && files.Shelf.Problem is null);
        // One's own deed is not news; the server tells of it before it answers.
        List(stage, "/", Folder("/A"), Folder("/B"));
        files.Open(At(files, "/A"));
        told = null;
        files.Delete([At(files, "/A")], _ => { });
        stage.Tell(new FilesChangedEvent("/A", true));
        stage.Answer();
        Check.That(files.Path == "/" && told is null, told);
        // A server that says nothing of it: the list of the folder before, or the refusal, tells.
        List(stage, "/", Folder("/B"), Folder("/C"));
        files.Open(At(files, "/B"));
        List(stage, "/", Folder("/C"));
        Check.That(files.Path == "/" && told == "File_FolderGone(B)");
        files.Open(At(files, "/C"));
        stage.Bridge.Tell(stage.Server.Session, new RequestFailedEvent((ulong)stage.Bridge.Sent.ToList().FindLastIndex(sent => sent.Command is FilesListCommand) + 1 + stage.Server.Session, "file_not_found", ""));
        stage.Thread.Run();
        Check.Same("/", files.Path);
    }

    public void AListWhoseFoldersUnfold()
    {
        using var stage = new Stage();
        var files = Open(stage, FilesLayout.List);
        List(stage, "/", Folder("/A"), Folder("/B"), File("/z", size: 5, time: 9), File("/b", size: 50, time: 1));
        Check.Same("A B b z", Rows(files));
        files.Unfold(files.Rows[0], true);
        List(stage, "/A", Folder("/A/In"), File("/A/y"));
        Check.That(Rows(files) == "A .In .y B b z" && stage.Sent<FilesWatchAllCommand>().Paths.SequenceEqual(["/", "/A"]), Rows(files));
        var chosen = files.Rows[2];
        files.Choose([chosen.File]);
        // By size: the largest first; the folders stay on top. The rows are the same ones.
        files.SortBy(FileOrder.Size);
        Check.That(Rows(files) == "A .In .y B b z" && files.IsOrderReversed && files.Rows[2] == chosen);
        files.SortBy(FileOrder.Size);
        Check.Same("A .In .y B z b", Rows(files));
        files.SortBy(FileOrder.Time);
        Check.Same("A .In .y B z b", Rows(files));
        // Changed inside a folder that is unfolded.
        stage.Tell(new FilesChangedEvent("/A"));
        stage.Thread.Advance(1);
        List(stage, "/A", File("/A/y"), File("/A/new", time: 5_000));
        Check.That(Rows(files) == "A .new .y B z b" && files.Selection.Single().Name == "y", Rows(files));
        files.Unfold(files.Rows[0], false);
        Check.Same("A B z b", Rows(files));
        Check.That(stage.Sent<FilesWatchAllCommand>().Paths.SequenceEqual(["/"]));
        files.SortBy(FileOrder.Name);
        // The choice is of the user, for all the servers. The columns are by name.
        files.Layout = FilesLayout.Columns;
        Check.That(files.ShowsColumns && files.Rows.Count == 0 && stage.Model.Servers[1].Files.ShowsColumns);
    }

    public void ATransferShowsItsPlace()
    {
        using var stage = new Stage();
        var files = Open(stage);
        List(stage, "/", Folder("/A"));
        stage.Server.Section = Section.Chat;
        files.Upload(["C:\\x.txt"], files.FolderAt("/A"));
        stage.Tell(new TransferEvent(4, true, "x.txt", "running", 0, 1, 2, 1, "C:\\x.txt", "/A/x.txt"));
        var transfer = stage.Server.Transfers.All.Single();
        Check.That(transfer is { CanShowFile: true, CanShowOnServer: false });
        stage.Tell(new TransferEvent(4, true, "x.txt", "finished", 0, 2, 2, 0, "C:\\x.txt", "/A/x.txt"));
        (FolderModel, FileModel)? revealed = null;
        files.Revealed += (folder, file) => revealed = (folder, file);
        transfer.ShowOnServer();
        Check.That(stage.Server.Section == Section.Files && files.Path == "/A" && revealed is null);
        List(stage, "/A", File("/A/w"), File("/A/x.txt"));
        Check.That(revealed is var (folder, file) && folder.Path == "/A" && file.Name == "x.txt" && files.Selection.Single() == file);
        // Gone since: it is said, and one is in the folder.
        string? told = null;
        stage.Model.Told += (text, _) => told = text;
        files.Reveal("/A/gone");
        List(stage, "/A", File("/A/w"));
        Check.Same("File_Gone(gone)", told);
        // One just made is chosen too.
        files.Create("Neuf", _ => { });
        Check.That(stage.Sent<FilesCreateFolderCommand>() is { Path: "/A/Neuf", Kind: null });
        stage.Answer();
        List(stage, "/A", Folder("/A/Neuf"), File("/A/w"));
        Check.Same("/A/Neuf", files.Path);
        files.Create("Dépôt", _ => { }, "uploads", "/");
        Check.That(stage.Sent<FilesCreateFolderCommand>() is { Path: "/Dépôt", Kind: "uploads" });
    }

    public void LabelsOnSeveral()
    {
        using var stage = new Stage();
        var files = Open(stage);
        List(stage, "/", File("/a", label: 2), File("/b"));
        Check.That(At(files, "/a") is { Label: 2, HasLabel: true } && At(files, "/a").AccessibleName.EndsWith("Label_2", StringComparison.Ordinal));
        files.Label(files.Entries, 2, _ => { });
        Check.That(stage.Count<FilesLabelCommand>() == 1 && stage.Sent<FilesLabelCommand>() is { Path: "/b", Label: 2 }, "the other has it");
    }

    public void AFileGoesOutOfTheProgram()
    {
        using var stage = new Stage();
        var files = Open(stage);
        List(stage, "/", File("/a"));
        var told = new List<string>();
        files.Fetch(files.Entries[0], "C:\\T", path => told.Add(path ?? "none"));
        TransferEvent Told(ulong id, string state) => new(id, false, "a", state, 0, 1, 1, 0, "C:\\T\\a", "/a", state == "failed" ? "interrupted" : null);
        stage.Tell(Told(1, "running"));
        stage.Tell(Told(1, "finished"));
        Check.That(!stage.Server.Transfers.HasAny, "its place for a moment is not shown");
        files.Fetch(files.Entries[0], "C:\\T", path => told.Add(path ?? "none"));
        stage.Answer("busy");
        files.Fetch(files.Entries[0], "C:\\T", path => told.Add(path ?? "none"));
        stage.Tell(Told(2, "running"));
        stage.Server.Disconnect.Execute(null);
        Check.Same("C:\\T\\a none none", string.Join(' ', told));
    }

    public void TheColumnInUseIsBroughtIntoSight()
    {
        static double At(double from, double left, double right, double end, double visible = 800, double whole = 2_000) => ColumnsSight.Offset(from, visible, whole, left, right, end);
        Check.Same(0.0, At(0, 240, 480, 720));
        Check.Same(160.0, At(0, 480, 720, 960));
        Check.Same(240.0, At(400, 240, 480, 720));
        Check.Same(480.0, At(0, 480, 720, 1_500, visible: 600));
        Check.Same(1_200.0, At(1_900, 1_700, 1_940, 2_000));
        Check.Same(0.0, At(300, 0, 240, 480, whole: 500));
    }

    public void TheFirstLetters()
    {
        var clock = new HandClock();
        var typed = new TypeAhead(clock);
        string[] names = ["Album", "Notes", "Nord", "Zoo"];
        Check.Same(1, typed.Find('n', names, 0));
        Check.Same(2, typed.Find('n', names, 1));
        clock.Advance(TimeSpan.FromSeconds(2));
        Check.Same(1, typed.Find('N', names, 3));
        Check.Same(1, typed.Find('o', names, 1));
        Check.Same(2, typed.Find('r', names, 1));
        Check.Same(-1, typed.Find('q', names, 2));
    }
}

internal sealed class SmallDefectTests
{
    public void ABoardMovesWithThoseInside()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Server.Section = Section.Boards;
        stage.Tell(new BoardsEvent([new("A", true, true), new("A/B", true, true), new("A/B/C", true, true), new("Ab", true, true)]));
        var boards = stage.Server.Boards;
        string? told = "?";
        boards.Move(boards.Boards.First(board => board.Path == "A"), "Ab", problem => told = problem);
        Check.That(stage.Sent<BoardMoveCommand>() is { Path: "A", To: "Ab/A" } && stage.Count<BoardMoveCommand>() == 1);
        stage.Answer();
        Check.That(stage.Sent<BoardMoveCommand>() is { Path: "A/B", To: "Ab/A/B" });
        stage.Answer();
        Check.That(stage.Sent<BoardMoveCommand>() is { Path: "A/B/C", To: "Ab/A/B/C" } && told == "?");
        stage.Answer();
        Check.That(told is null && stage.Count<BoardMoveCommand>() == 3);
        boards.Rename(boards.Boards.First(board => board.Path == "A"), "Z", problem => told = problem);
        stage.Answer("permission_denied");
        Check.That(told == "Reason_permission_denied" && stage.Count<BoardRenameCommand>() == 1);
    }

    public void AReplyWaitsInItsThread()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Server.Section = Section.Boards;
        stage.Tell(new BoardsEvent([new("A", true, true)]));
        var boards = stage.Server.Boards;
        boards.SelectedBoard = boards.Boards[0];
        stage.Tell(new ThreadsEvent("A", [new("1", "A", "Un", "Bob", false, 1, 0), new("2", "A", "Deux", "Bob", false, 2, 0)], true, true, false));
        ThreadModel Thread(string id) => boards.Threads.First(thread => thread.Id == id);
        boards.SelectedThread = Thread("1");
        boards.Draft = "à finir";
        boards.SelectedThread = Thread("2");
        Check.Same("", boards.Draft);
        boards.SelectedThread = Thread("1");
        Check.Same("à finir", boards.Draft);
        // Refused while one reads another thread: it waits in its own.
        boards.SendReply.Execute(null);
        boards.SelectedThread = Thread("2");
        var sent = (ulong)stage.Bridge.Sent.ToList().FindLastIndex(one => one.Command is ThreadReplyCommand) + 1 + stage.Server.Session;
        stage.Tell(new RequestFailedEvent(sent, "permission_denied", ""));
        Check.Same("", boards.Draft);
        boards.SelectedThread = Thread("1");
        Check.Same("à finir", boards.Draft);
    }

    /// <summary>In the order they are shown: Ctrl and their number go to them.</summary>
    public void TheSectionsAreInTheOrderOfTheScreen() =>
        Check.Same("Chat Messages Boards Files Administration About", string.Join(' ', Enum.GetNames<Section>()));
}
