using System.Collections.ObjectModel;
using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>
/// The files of a server. The place is a folder; on screen are that folder and those that lead to it, as columns, or those that
/// are unfolded in it, as a list. All of them follow the server.
/// </summary>
public sealed partial class FilesModel : Observable
{
    private readonly ServerModel server;
    private readonly List<FileEntry> coming = [];
    private readonly Stack<string> former = [], latter = [];
    /// <summary>What is known of each folder, from the list it is in: its rights.</summary>
    private readonly Dictionary<string, FileEntry> known = [];
    private readonly Dictionary<string, FolderModel> shown = [];
    private readonly HashSet<string> unfolded = [];
    private IReadOnlyList<string> watched = [];
    private Action<FileCard?>? cardAsked;
    private IReadOnlyList<FileModel> found = [], selection = [];
    private FolderModel here;
    private string? toReveal;

    internal FilesModel(ServerModel server)
    {
        this.server = server;
        searchShelf = new(server, "File_NotFound", LoadSearch) { Hides = () => searchShelf!.HasContent || Search is not { } wanted ? null : new(server.Texts.Format("File_NotFoundFor", wanted)) };
        here = shown["/"] = new(server, this, "/");
        Columns.Add(here);
    }

    private readonly Shelf searchShelf;

    // The place

    public string Path { get; private set; } = "/";
    /// <summary>The one files are sent to, and folders made in.</summary>
    public FolderModel Folder => here;
    public Shelf Shelf => IsSearching ? searchShelf : here.Shelf;
    public IReadOnlyList<FileModel> Entries => IsSearching ? found : here.Entries;

    public FilesLayout Layout
    {
        get => server.App.Preferences.FilesLayout;
        set
        {
            if (value == Layout) return;
            server.App.Preferences = server.App.Preferences with { FilesLayout = value };
            foreach (var other in server.App.Servers) other.Files.LaidOut();
        }
    }

    private void LaidOut()
    {
        if (!IsSearching) Select([]);
        Sort();
        Arrange();
        if (server.IsOnline && IsLooked) Look();
        Tell();
    }

    /// <summary>The results of a search are in many folders: a list, whatever the layout.</summary>
    public bool ShowsColumns => Layout == FilesLayout.Columns && !IsSearching;
    public bool ShowsList => !ShowsColumns;
    /// <summary>From the first folder to the place.</summary>
    public ObservableCollection<FolderModel> Columns { get; } = [];
    /// <summary>What the place holds, and what is in the folders that are unfolded.</summary>
    public LongList<FileRow> Rows { get; } = [];
    /// <summary>The list changed: what was chosen is to be chosen again.</summary>
    public event Action? RowsFilled;

    public IReadOnlyList<Crumb> Crumbs => [.. Paths.Way(Path).Select(path => new Crumb(path == "/" ? server.Name : ShownName(path), path))];
    public bool CanGoBack => former.Count > 0;
    public bool CanGoForward => latter.Count > 0;
    public bool CanGoUp => Path != "/";
    public string RoomText => here.Available is { } room ? server.Texts.Format("File_Room", ServerModel.SizeText(room)) : "";
    public bool IsTruncated => IsSearching ? isFoundTruncated : here.IsTruncated;

    /// <summary>The files are on screen.</summary>
    internal void Look()
    {
        IsLooked = true;
        if (IsSearching) { searchShelf.Shown(); return; }
        foreach (var folder in OnScreen()) folder.Shelf.Shown();
        Watch();
    }

    private bool IsLooked { get; set; }

    public void Open(FileModel folder) { if (folder.IsFolder) Go(folder.Path); }

    public void Go(string path)
    {
        if (!IsSearching && path == Path) return;
        if (path != Path) { former.Push(Path); latter.Clear(); }
        MoveTo(path);
    }

    public void GoUp() { if (CanGoUp) Go(Paths.Parent(Path)); }
    public void GoBack() { if (former.TryPop(out var path)) { latter.Push(Path); MoveTo(path); } }
    public void GoForward() { if (latter.TryPop(out var path)) { former.Push(Path); MoveTo(path); } }

    private void MoveTo(string path)
    {
        if (IsSearching) { (Search, SearchFolder, limit) = (null, null, null); found = []; }
        Path = path;
        // The folder one comes from is not chosen in the place one goes to.
        if (shown.TryGetValue(path, out var place)) place.Chosen = [];
        Arrange();
        selection = [.. Columns.SkipLast(1).TakeLast(1).SelectMany(column => column.ChosenFiles)];
        Tell();
        if (server.IsOnline || IsLooked) Look();
    }

    /// <summary>The folders on screen for this place, and nothing of the others.</summary>
    private void Arrange()
    {
        var way = Paths.Way(Path);
        FolderModel Of(string path) => shown.TryGetValue(path, out var folder) ? folder : shown[path] = new(server, this, path);
        here = Of(Path);
        var columns = Layout == FilesLayout.Columns ? way.Select(Of).ToList() : [here];
        for (var at = 0; at < columns.Count - 1; at++) columns[at].Chosen = [columns[at + 1].Path];
        while (Columns.Count > 0 && (Columns.Count > columns.Count || Columns[^1] != columns[Columns.Count - 1])) Columns.RemoveAt(Columns.Count - 1);
        foreach (var column in columns.Skip(Columns.Count).ToList()) Columns.Add(column);
        ShowRows();
        var kept = OnScreen().Select(folder => folder.Path).ToHashSet();
        foreach (var path in shown.Keys.Where(path => !kept.Contains(path)).ToList()) shown.Remove(path);
    }

    internal bool IsShown(FolderModel folder) => shown.GetValueOrDefault(folder.Path) == folder;

    private IEnumerable<FolderModel> OnScreen() => Layout == FilesLayout.Columns ? Columns : Unfolded(here);

    private IEnumerable<FolderModel> Unfolded(FolderModel folder)
    {
        yield return folder;
        foreach (var file in folder.Entries.Where(file => file.IsFolder && unfolded.Contains(file.Path)).ToList())
        {
            if (!shown.TryGetValue(file.Path, out var inside)) inside = shown[file.Path] = new(server, this, file.Path);
            foreach (var one in Unfolded(inside)) yield return one;
        }
    }

    private void Watch()
    {
        // That another server left or is back is told at the folder that holds all it shares.
        IReadOnlyList<string> wanted = [.. OnScreen().Select(folder => folder.Path).Concat(OriginOf(Path) is null ? [] : Paths.Way(Path).Skip(1).Take(1)).Distinct()];
        if (!server.IsOnline || wanted.SequenceEqual(watched)) return;
        watched = wanted;
        server.Ask(new FilesWatchAllCommand(wanted));
    }

    // The list

    private void ShowRows()
    {
        if (Layout == FilesLayout.Columns && !IsSearching) { if (Rows.Count > 0) Rows.Replace([]); return; }
        var before = Rows.ToDictionary(row => (row.File, row.Level));
        List<FileRow> made = [];
        void Add(IEnumerable<FileModel> files, int level)
        {
            foreach (var file in files)
            {
                var row = before.GetValueOrDefault((file, level)) ?? new(file, level);
                row.IsUnfolded = row.CanUnfold && unfolded.Contains(file.Path);
                made.Add(row);
                if (row.IsUnfolded && shown.TryGetValue(file.Path, out var inside) && level < 60) Add(inside.Entries, level + 1);
            }
        }
        Add(Entries, 0);
        Rows.Become(made);
        RowsFilled?.Invoke();
    }

    public void Unfold(FileRow row, bool isUnfolded)
    {
        if (!row.CanUnfold || row.IsUnfolded == isUnfolded) return;
        if (isUnfolded) unfolded.Add(row.File.Path); else unfolded.Remove(row.File.Path);
        Arrange();
        Look();
    }

    public FileOrder Order => server.App.Preferences.FileOrder;
    public bool IsOrderReversed => server.App.Preferences.IsFileOrderReversed;

    /// <summary>By that column; the same one again turns it round. The dates begin with the last, as in the Explorer.</summary>
    public void SortBy(FileOrder order)
    {
        var isReversed = order == Order ? !IsOrderReversed : order is FileOrder.Time or FileOrder.Size;
        server.App.Preferences = server.App.Preferences with { FileOrder = order, IsFileOrderReversed = isReversed };
        foreach (var other in server.App.Servers) other.Files.Sort();
    }

    /// <summary>The columns are for finding one's way: always by name.</summary>
    internal IReadOnlyList<FileModel> InOrder(IReadOnlyList<FileModel> files) => Layout == FilesLayout.Columns ? FileSort.Sort(files, FileOrder.Name, false) : FileSort.Sort(files, Order, IsOrderReversed);

    private void Sort()
    {
        foreach (var folder in shown.Values) folder.Sort();
        found = FoundInOrder(found);
        ShowRows();
        foreach (var name in new[] { nameof(Order), nameof(IsOrderReversed), nameof(Entries) }) Changed(name);
    }

    // What is chosen

    /// <summary>In the last folder where something is: those before it only lead there.</summary>
    public IReadOnlyList<FileModel> Selection => selection;
    /// <summary>What is told beside the columns.</summary>
    public FileModel? Shown => selection is [var one] ? one : null;
    public bool HasShown => Shown is not null;

    private void Select(IReadOnlyList<FileModel> files)
    {
        selection = files;
        foreach (var name in new[] { nameof(Selection), nameof(Shown), nameof(HasShown) }) Changed(name);
    }

    /// <summary>Something was chosen in a column. One folder opens beside; a file, several, or nothing close what was open.</summary>
    public void Choose(FolderModel column, IReadOnlyList<FileModel> files)
    {
        if (!Columns.Contains(column)) return;
        List<string> paths = [.. files.Select(file => file.Path)];
        if (column.Chosen.SequenceEqual(paths) && (Path != column.Path || paths.Count > 0 && selection.SequenceEqual(files))) return;
        column.Chosen = paths;
        var place = files is [{ IsFolder: true } folder] ? folder.Path : column.Path;
        if (place != Path)
        {
            former.Push(Path);
            latter.Clear();
            Path = place;
            Arrange();
            Tell();
            Look();
        }
        // With nothing in it, the folder itself is what one looks at.
        Select(files.Count > 0 ? files : [.. Columns.TakeWhile(other => other != column).TakeLast(1).SelectMany(other => other.ChosenFiles)]);
    }

    /// <summary>In the list, or among the results of a search.</summary>
    public void Choose(IReadOnlyList<FileModel> files)
    {
        if (selection.SequenceEqual(files)) return;
        if (!IsSearching) here.Chosen = [.. files.Select(file => file.Path)];
        Select(files);
    }

    /// <summary>A file, in its folder, chosen and brought into view.</summary>
    public void Reveal(string path)
    {
        toReveal = path;
        Go(Paths.Parent(path));
        if (here.Shelf.IsLoaded && !here.Shelf.IsLoading) RevealIn(here, isWhole: false);
        // It may have come a moment ago.
        if (toReveal is not null && here.Shelf is { IsLoaded: true, IsLoading: false }) here.Shelf.Load();
    }

    /// <summary>The folder, and what is to be brought into view in it.</summary>
    public event Action<FolderModel, FileModel>? Revealed;

    private void RevealIn(FolderModel folder, bool isWhole)
    {
        if (toReveal is not { } path || !Paths.AreSame(folder.Path, Paths.Parent(path))) return;
        if (folder.Entries.FirstOrDefault(file => Paths.AreSame(file.Path, path)) is not { } file)
        {
            if (!isWhole) return;
            toReveal = null;
            server.Say(server.Texts.Format("File_Gone", Paths.Name(path)));
            return;
        }
        toReveal = null;
        folder.Chosen = [file.Path];
        if (Layout == FilesLayout.Columns) { folder.Chosen = []; Choose(folder, [file]); } else Choose([file]);
        Revealed?.Invoke(folder, file);
    }

    // Searching, in all the server or in the folder one was in

    /// <summary>What was looked for, or null: the folder.</summary>
    public string? Search { get; private set; }
    /// <summary>The folder that was on screen when the search began. Null at the top, where it is the whole server.</summary>
    public string? SearchFolder { get; private set; }
    public bool HasSearchFolder => SearchFolder is not null;
    public string SearchFolderName => SearchFolder is { } folder ? server.Texts.Format("File_InFolder", Paths.Name(folder) is { Length: > 30 } name ? $"{name[..16]}…{name[^12..]}" : Paths.Name(folder)) : "";
    private bool searchesFolderOnly;
    /// <summary>From one search to the next, as long as Wired is open.</summary>
    public bool SearchesFolderOnly
    {
        get => searchesFolderOnly;
        set
        {
            if (!Set(ref searchesFolderOnly, value) || !IsSearching || !HasSearchFolder) return;
            (found, limit) = ([], null);
            coming.Clear();
            Select([]);
            searchShelf.Expire(forgetsContent: true);
            ShowRows();
            Tell();
            searchShelf.Shown();
        }
    }
    private string? SearchedFolder => searchesFolderOnly ? SearchFolder : null;
    public bool IsSearching => Search is not null;
    public bool CanSearch => server.IsOnline && server.May("wired.account.file.search_files");
    private bool isFoundTruncated;
    /// <summary>The server gave as many as it can: "reached", or "elsewhere" when it looked everywhere for a folder.</summary>
    private string? limit;
    public string FoundText => !IsSearching || !searchShelf.IsLoaded || found.Count == 0 && limit is null ? "" : (found.Count == 1 ? server.Texts["File_FoundOne"] : server.Texts.Format("File_Found", found.Count)) + (limit is null ? "" : " " + server.Texts[limit == "elsewhere" ? "File_LimitElsewhere" : "File_Limit"]);

    /// <summary>Without a text, back to the folder.</summary>
    public void Find(string text)
    {
        var wanted = text.Trim();
        if (wanted.Length > 0 && !CanSearch) return;
        if (wanted == (Search ?? "")) { if (IsSearching) searchShelf.Load(); return; }
        if (wanted.Length == 0) SearchFolder = null; else if (!IsSearching) SearchFolder = Path == "/" || OriginOf(Path) is not null ? null : Path;
        Search = wanted.Length > 0 ? wanted : null;
        (found, limit) = ([], null);
        coming.Clear();
        Select([]);
        searchShelf.Expire(forgetsContent: true);
        Arrange();
        Tell();
        if (IsSearching) searchShelf.Shown(); else here.Shelf.Load();
    }

    private void LoadSearch()
    {
        if (Search is not { } asked) return;
        coming.Clear();
        var folder = SearchedFolder;
        server.Ask(new FilesSearchCommand(asked, folder), problem => { if (problem is not null && asked == Search && folder == SearchedFolder) searchShelf.Failed(problem); });
    }

    private IReadOnlyList<FileModel> FoundInOrder(IReadOnlyList<FileModel> files) => Layout == FilesLayout.Columns ? FileSort.Sort(files, FileOrder.Name, false) : FileSort.Sort(files, Order, IsOrderReversed);

    internal void Apply(FilesFoundEvent e)
    {
        // Another search has begun since, or it is over: too late.
        if (e.Text != Search || e.Folder != SearchedFolder) return;
        if (e.First) coming.Clear();
        coming.AddRange(e.Entries);
        if (!e.Last) return;
        found = FoundInOrder([.. coming.Select(entry => new FileModel(server, entry) { IsFound = true })]);
        coming.Clear();
        (isFoundTruncated, limit) = (e.Truncated, e.Limit);
        searchShelf.Loaded(found.Count > 0);
        ShowRows();
        Tell();
    }

    /// <summary>The folder something was found in, with it chosen.</summary>
    public void ShowPlace(FileModel file) => Reveal(file.Path);

    // Looking at a file

    private (string Path, Action<byte[]?, string?> Then)? previewAsked;

    /// <summary>Gives the file, or what went wrong.</summary>
    public void Preview(FileModel file, Action<byte[]?, string?> then)
    {
        previewAsked = (file.Path, then);
        server.AskWithCode(new FilesPreviewCommand(file.Path), code =>
        {
            if (previewAsked is not { } asked || asked.Path != file.Path) return;
            previewAsked = null;
            // It gives few at a time.
            asked.Then(null, OriginOf(file.Path) is { } from && code is "internal_error" or "link_unreachable" ? server.Texts.Format(code == "internal_error" ? "Linked_PreviewLater" : "Linked_Away", from) : server.Reason(code ?? "invalid_answer"));
        });
    }

    /// <summary>Those one goes through when one looks at that one: what is chosen, or its neighbours.</summary>
    public IReadOnlyList<FileModel> Around(FileModel file)
    {
        var all = selection.Count > 1 && selection.Contains(file) ? selection : IsSearching ? found : shown.GetValueOrDefault(Paths.Parent(file.Path))?.Entries ?? (IReadOnlyList<FileModel>)[file];
        return all.Contains(file) ? [.. all.Where(other => other.CanPreview || other == file)] : [file];
    }

    internal void Apply(FilesPreviewedEvent e)
    {
        if (previewAsked is not { } asked || asked.Path != e.Path) return;
        previewAsked = null;
        asked.Then(e.Data, null);
    }

    // What the account may do

    /// <summary>A folder as something one can be allowed to change, whether its list was read or not.</summary>
    public FileModel FolderAt(string path) => new(server, known.GetValueOrDefault(path) ?? new(path, Paths.Name(path), "folder", 0, 0, true, true, Origin: OriginOf(path)));
    public bool CanUpload => !IsSearching && CanUploadTo(FolderAt(Path));
    public bool CanUploadTo(FileModel folder) => server.IsOnline && server.May("wired.account.transfer.upload_files") && folder.CanUpload;
    public bool CanCreate => !IsSearching && CanCreateIn(FolderAt(Path));
    public bool CanCreateIn(FileModel folder) => server.IsOnline && folder.CanCreate;
    /// <summary>The folders are made first; the files then go in ordinary folders, wherever these are.</summary>
    public bool CanUploadFolder => CanUpload && CanCreate && server.May("wired.account.transfer.upload_anywhere");
    private bool CanUploadFolderTo(FileModel folder) => CanUploadTo(folder) && CanCreateIn(folder) && server.May("wired.account.transfer.upload_anywhere");
    /// <summary>When a folder is made: some of them have their own rights.</summary>
    public bool CanChooseKind => server.IsOnline && server.May("wired.account.file.set_type");

    // What the user asks

    /// <summary>Null, or what is wrong with a name.</summary>
    public string? Problem(string name)
    {
        var text = name.Trim();
        if (text.Length == 0) return server.Texts["File_NameEmpty"];
        return text is "." or ".." || text.Contains('/', StringComparison.Ordinal) || text.Any(char.IsControl) || System.Text.Encoding.UTF8.GetByteCount(text) > 255 ? server.Texts["File_NameWrong"] : null;
    }

    /// <param name="kind">An ordinary folder when it is not said.</param>
    /// <param name="place">The one on screen when it is not said.</param>
    public void Create(string name, Action<string?> then, string? kind = null, string? place = null)
    {
        var (folder, path) = (place ?? Path, Paths.Join(place ?? Path, name.Trim()));
        Ask([new FilesCreateFolderCommand(path, kind is "folder" ? null : kind)], [folder], problem =>
        {
            if (problem is null && folder == Path && !IsSearching) toReveal = path;
            then(problem);
        });
    }

    public void Rename(FileModel file, string name, Action<string?> then) => Displace([(file, Paths.Join(Paths.Parent(file.Path), name.Trim()))], then);

    public void Delete(IReadOnlyList<FileModel> files, Action<string?> then)
    {
        var gone = Paths.Outermost(files);
        foreach (var file in gone) own.Add(file.Path);
        Ask([.. gone.Select(file => new FilesDeleteCommand(file.Path))], [.. gone.Select(file => Paths.Parent(file.Path))], then);
    }

    /// <summary>What the user takes away here is not news to them.</summary>
    private readonly HashSet<string> own = [];

    public void Label(IReadOnlyList<FileModel> files, uint label, Action<string?> then)
    {
        FileModel[] wanted = [.. files.Where(file => file.CanLabel && file.Label != label)];
        Ask([.. wanted.Select(file => new FilesLabelCommand(file.Path, label))], [.. wanted.Select(file => Paths.Parent(file.Path))], then);
    }

    /// <summary>Files let go on a folder of the same server.</summary>
    public void Take(Held held, FileModel folder, bool isLink, Action<string?> then)
    {
        if (!Weigh(held, folder, isLink).IsPossible) return;
        (FileModel File, string To)[] wanted = [.. held.Files.Where(file => isLink || !Paths.AreSame(Paths.Parent(file.Path), folder.Path)).Select(file => (file, Paths.Join(folder.Path, file.Name)))];
        if (!isLink) { Displace(wanted, then); return; }
        Ask([.. wanted.Select(one => new FilesLinkCommand(one.File.Path, one.To))], [folder.Path], then);
    }

    /// <summary>What the mouse takes along.</summary>
    public Held Hold(IReadOnlyList<FileModel> files) => new(this, Paths.Outermost(files));

    /// <summary>What would become of them there, as the mouse says while one holds them.</summary>
    public Drop Weigh(Held held, FileModel folder, bool isLink)
    {
        var name = folder.Path == "/" ? server.Name : folder.Name;
        Drop No(string key) => new(server.Texts[key], false);
        if (held.From != this) return No("Drop_OtherServer");
        if (!folder.IsFolder) return No("Drop_NotFolder");
        if ((folder.Origin ?? held.Files.Select(file => file.Origin).FirstOrDefault(from => from is not null)) is { } origin) return new(server.Texts.Format("Linked_FilesReadOnly", origin), false);
        // Into itself, or into something it holds, it would vanish.
        if (held.Files.Any(file => file.IsFolder && Paths.IsIn(folder.Path, file.Path))) return No("Drop_Itself");
        if (held.Files.All(file => Paths.AreSame(Paths.Parent(file.Path), folder.Path))) return No("Drop_There");
        if (!folder.CanReceive(isLink) || !held.Files.All(file => file.CanLeave(isLink))) return No(isLink ? "Drop_NoLink" : "Drop_NoRight");
        return new(server.Texts.Format(isLink ? "Drop_Link" : "Drop_Move", name), true, isLink);
    }

    /// <summary>The same, for files of this computer.</summary>
    public Drop WeighUpload(FileModel folder) => folder.Origin is { } from ? new(server.Texts.Format("Linked_FilesReadOnly", from), false) : CanUploadTo(folder) ? new(server.Texts.Format("Drop_Send", folder.Path == "/" ? server.Name : folder.Name), true) : new(server.Texts["Drop_NoSending"], false);

    private void Displace(IReadOnlyList<(FileModel File, string To)> wanted, Action<string?> then)
    {
        var moved = wanted.Select(one => (From: one.File.Path, one.To)).ToList();
        // The server may tell of it before it answers.
        foreach (var (from, _) in moved) own.Add(from);
        Ask([.. moved.Select(one => new FilesMoveCommand(one.From, one.To))], [.. moved.SelectMany(one => new[] { Paths.Parent(one.From), Paths.Parent(one.To) })], then, at =>
        {
            var (from, to) = moved[at];
            // One is in it, or it is unfolded: one goes along.
            foreach (var path in unfolded.Where(path => Paths.IsIn(path, from)).ToList()) { unfolded.Remove(path); unfolded.Add(to + path[from.Length..]); }
            foreach (var folder in shown.Values) folder.Chosen = [.. folder.Chosen.Select(path => path == from ? to : path)];
            if (from != to && Paths.IsIn(Path, from)) { Path = to + Path[from.Length..]; Arrange(); Tell(); Look(); }
        });
    }

    /// <summary>One after the other in the eyes of the user: what did not go is told once, by its name, and the folders are read again at the end.</summary>
    private void Ask(IReadOnlyList<BridgeCommand> commands, IReadOnlyList<string> folders, Action<string?> then, Action<int>? done = null)
    {
        var (left, refused) = (commands.Count, new List<string>());
        if (left == 0) { then(null); return; }
        for (var index = 0; index < commands.Count; index++)
        {
            var at = index;
            server.Ask(commands[at], problem =>
            {
                if (problem is null) done?.Invoke(at); else refused.Add(problem);
                if (--left > 0) return;
                then(refused.Count == 0 ? null : commands.Count == 1 ? refused[0] : server.Texts.Format("File_SomeRefused", refused.Count, commands.Count, refused[0]));
                if (refused.Count < commands.Count) foreach (var folder in folders.Distinct()) Reload(folder);
            });
        }
    }

    private void Reload(string path) { if (server.IsOnline && shown.GetValueOrDefault(path) is { Shelf.IsLoaded: true } folder) folder.Shelf.Load(); }
    public void Reload() { if (IsSearching) searchShelf.Load(); else foreach (var folder in OnScreen().ToList()) folder.Shelf.Load(); }

    /// <summary>Something came in that folder.</summary>
    internal void ReloadSoon(string path) => shown.Values.FirstOrDefault(folder => Paths.AreSame(folder.Path, path))?.ReloadSoon();

    public void Download(IReadOnlyList<FileModel> files, string folder)
    {
        foreach (var file in Paths.Outermost(files).Where(file => file.CanDownload)) server.Transfers.Download(file.Path, folder, file.Entry.Size, file.IsFolder, file.Origin);
    }

    /// <summary>One file, for what is dragged out of the program.</summary>
    public void Fetch(FileModel file, string folder, Action<string?> then) => server.Transfers.Fetch(file, folder, transfer =>
    {
        then(transfer is { IsFinished: true } ? transfer.LocalPath : null);
        // Where it was put for a moment is nobody's business.
        if (transfer is { IsFinished: true }) transfer.Forget();
    });

    public void Upload(IEnumerable<string> files) => Upload(files, FolderAt(Path));

    public void Upload(IEnumerable<string> files, FileModel folder)
    {
        if (!CanUploadTo(folder)) return;
        foreach (var file in files)
        {
            var isFolder = Directory.Exists(file);
            if (isFolder && !CanUploadFolderTo(folder)) { server.Say(server.Reason("permission_denied")); continue; }
            server.Transfers.Upload(file, folder.Path, isFolder);
        }
    }

    public void Look(FileModel file, Action<FileCard?> then)
    {
        cardAsked = then;
        server.Ask(new FilesDetailsCommand(file.Path), problem =>
        {
            if (problem is null) return;
            cardAsked = null;
            server.Say(problem);
            then(null);
        });
    }

    // What the bridge tells

    internal void Apply(FilesEvent e)
    {
        // Shared, or no longer: what these hold says it too, and nothing announces it.
        var changed = e.Entries.Where(entry => known.GetValueOrDefault(entry.Path) is { } former && !AreSame(former.SharedWith, entry.SharedWith)).Select(entry => entry.Path).ToList();
        foreach (var entry in e.Entries) if (entry.Kind != "file") known[entry.Path] = entry;
        Learn(e);
        shown.GetValueOrDefault(e.Path)?.Apply(e);
        foreach (var path in changed) ReadAgain(path);
    }

    /// <summary>A list changed on screen.</summary>
    internal void Changed(FolderModel folder)
    {
        if (!IsShown(folder)) return;
        if (Layout == FilesLayout.List && !IsSearching) { Arrange(); if (IsLooked) Look(); }
        // The files stay the same ones: only those that went leave what is chosen.
        if (!IsSearching && selection.Any(file => Paths.Parent(file.Path) == folder.Path && !folder.Entries.Contains(file))) Select([.. selection.Where(file => Paths.Parent(file.Path) != folder.Path || folder.Entries.Contains(file))]);
        else if (selection.Count == 1) Changed(nameof(Shown));
        if (folder == here) Tell();
    }

    /// <summary>A folder was read to its end.</summary>
    internal void Read(FolderModel folder)
    {
        RevealIn(folder, isWhole: true);
        // The next one on the way is no more in it: someone took it away.
        if (folder.IsTruncated || Columns.IndexOf(folder) is not (>= 0 and var at) || at + 1 >= Columns.Count || Columns[at + 1].Path is var next && folder.Entries.Any(file => Paths.AreSame(file.Path, next))) { Tell(); return; }
        if (!Renamed(folder, next)) Left(next);
    }

    internal void Failed(FolderModel folder, string problem)
    {
        if (!IsShown(folder)) return;
        if (problem == server.Reason("file_not_found") && folder.Path != "/") { Left(folder.Path); return; }
        if (problem == server.Reason("link_unreachable") && OriginOf(folder.Path) is { } from) { SetAway(from, true); problem = server.Texts.Format("Linked_Away", from); }
        folder.Shelf.Failed(problem);
    }

    internal void Apply(FilesChangedEvent e)
    {
        if (e.Deleted == true) { Left(e.Path); ReloadSoon(Paths.Parent(e.Path)); }
        else if (e.Path != "/" && Paths.Parent(e.Path) == "/" && OriginOf(e.Path) is not null) ReadAgain(e.Path);
        else ReloadSoon(e.Path);
    }

    /// <summary>A folder is no more on the server. Who was in it finds themselves in the one that held it.</summary>
    private void Left(string path)
    {
        foreach (var inside in unfolded.Where(one => Paths.IsIn(one, path)).ToList()) unfolded.Remove(inside);
        // The server forgot it.
        if (watched.Any(one => Paths.IsIn(one, path))) watched = [];
        var isOwn = own.Remove(path);
        if (!Paths.IsIn(Path, path)) { if (Layout == FilesLayout.List) { Arrange(); Look(); } return; }
        var isSeen = server.App.IsOnScreen(server) && server.Section == Section.Files;
        MoveBeside(Paths.Parent(path));
        if (!isOwn && isSeen) server.Say(server.Texts.Format("File_FolderGone", Paths.Name(path)));
    }

    private void MoveBeside(string path)
    {
        Path = path;
        if (shown.TryGetValue(path, out var place)) place.Chosen = [];
        selection = [];
        Arrange();
        Tell();
        Look();
    }

    internal void Apply(FilesInfoEvent e)
    {
        if (RightsRead(e.Entry.Path, e.Rights)) return;
        var file = new FileModel(server, e.Entry);
        var details = new FileDetails(server, e);
        var lines = new List<KeyValuePair<string, string>>();
        void Line(string key, string value) { if (value.Length > 0) lines.Add(new(server.Texts[key], value)); }
        string Moment(long? time) => time is > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(time.Value).ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture) : "";
        Line("FileCard_Kind", file.KindText);
        Line("FileCard_Size", file.SizeText);
        Line("FileCard_Place", ShownPath(Paths.Parent(file.Path)));
        Line("FileCard_Created", Moment(e.Created));
        Line("FileCard_Changed", Moment(e.Entry.Time));
        cardAsked?.Invoke(new(file.Name, lines, details));
        cardAsked = null;
    }

    internal void ConnectionLost()
    {
        cardAsked?.Invoke(null);
        cardAsked = null;
        previewAsked?.Then(null, server.Reason("not_connected"));
        previewAsked = null;
        sharesAsked?.Then(null, server.Reason("not_connected"));
        (sharesAsked, rightsAsked) = (null, null);
        away.Clear();
        toReveal = null;
        coming.Clear();
        own.Clear();
        watched = [];
        foreach (var folder in shown.Values) folder.ConnectionLost();
        searchShelf.Expire();
        Tell();
    }

    internal void Tell()
    {
        foreach (var name in new[] { nameof(Path), nameof(Folder), nameof(Entries), nameof(Crumbs), nameof(CanGoBack), nameof(CanGoForward), nameof(CanGoUp), nameof(RoomText), nameof(IsTruncated), nameof(CanUpload), nameof(CanCreate), nameof(CanUploadFolder),
                                     nameof(Search), nameof(IsSearching), nameof(CanSearch), nameof(SearchFolder), nameof(HasSearchFolder), nameof(SearchFolderName), nameof(SearchesFolderOnly), nameof(FoundText), nameof(Shelf), nameof(Layout), nameof(ShowsColumns), nameof(ShowsList), nameof(Order), nameof(IsOrderReversed), nameof(Selection), nameof(Shown), nameof(HasShown), nameof(SourceText), nameof(SourceTip), nameof(SourceGlyph), nameof(HasSource) }) Changed(name);
    }
}
