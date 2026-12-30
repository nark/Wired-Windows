using System.Collections.ObjectModel;
using System.Globalization;
using Wired.Bridge;

namespace Wired.ViewModels;

public sealed class FileModel(ServerModel server, FileEntry entry) : Observable
{
    private FileEntry entry = entry;
    /// <summary>The same file, read again: what is chosen in a list stays chosen.</summary>
    internal FileEntry Entry { get => entry; set { if (entry == value) return; entry = value; Changed(string.Empty); } }
    public string Path => entry.Path;
    /// <summary>For the folder of another server, the name of that server.</summary>
    public string Name => NameOf(entry);
    public string Kind => entry.Kind;
    /// <summary>The linked server that shares it. Null for what is of this one.</summary>
    public string? Origin => entry.Origin;
    public bool IsFromElsewhere => entry.Origin is not null;
    /// <summary>The first one, which holds all that server shares.</summary>
    public bool IsShareRoot => IsFromElsewhere && entry.Path.LastIndexOf('/') == 0;
    public bool IsAway => entry.Origin is { } from && server.Files.IsAway(from);
    /// <summary>The one of this server that was shared. What it holds is read elsewhere too, and does not say it.</summary>
    public bool IsSharedHere => entry is { Origin: null, SharedWith.Count: > 0 } && IsFolder && server.Files.IsWhereSharingStarts(entry);
    /// <summary>At the end of its name: a link for the folder of another server, two people for one that others read.</summary>
    public bool HasMark => IsShareRoot || IsSharedHere;
    public string MarkGlyph => IsShareRoot ? FilesModel.LinkGlyph : FilesModel.ReadersGlyph;
    public string? MarkTip => IsShareRoot ? server.Texts.Format("Linked_BoardName", entry.Origin!) : IsSharedHere ? server.Texts.Format("Linked_AlsoRead", string.Join(", ", entry.SharedWith!)) : null;
    internal void Refresh() => Changed(string.Empty);

    /// <summary>The servers name it in English, "Shared by The Workshop", unless who runs this one gave it another name.</summary>
    internal static string NameOf(FileEntry entry)
    {
        if (entry.Origin is not { } from || entry.Path.LastIndexOf('/') != 0) return entry.Name;
        var usual = $"Shared by {from.Replace('/', '-')}";
        if (!entry.Name.StartsWith(usual, StringComparison.Ordinal)) return entry.Name;
        var end = entry.Name[usual.Length..];
        return end.Length == 0 || end.StartsWith(" (", StringComparison.Ordinal) ? from + end : entry.Name;
    }
    public bool IsFolder => entry.Kind is "folder" or "uploads" or "dropbox" or "sync";
    /// <summary>A folder whose rights are its own, whatever those of the account.</summary>
    private bool IsManaged => entry.Kind is "dropbox" or "sync";
    /// <summary>In the symbols of Windows.</summary>
    public string Glyph => entry.Kind switch
    {
        "folder" => "\uE8B7", "uploads" => "\uE898", "dropbox" => "\uE7B8", "sync" => "\uE895",
        _ => System.IO.Path.GetExtension(entry.Name).ToUpperInvariant() switch
        {
            ".PNG" or ".JPG" or ".JPEG" or ".GIF" or ".WEBP" or ".HEIC" or ".BMP" or ".TIF" or ".TIFF" => "\uEB9F",
            ".MP3" or ".WAV" or ".FLAC" or ".AAC" or ".M4A" or ".OGG" => "\uE8D6",
            ".MP4" or ".MOV" or ".MKV" or ".AVI" or ".WEBM" => "\uE8B2",
            ".ZIP" or ".RAR" or ".7Z" or ".GZ" or ".DMG" or ".TAR" => "\uE8DE",
            _ => "\uE8A5",
        },
    };
    private string Ending => System.IO.Path.GetExtension(entry.Name).ToUpperInvariant();
    public bool IsPicture => !IsFolder && Ending is ".PNG" or ".JPG" or ".JPEG" or ".GIF" or ".WEBP" or ".HEIC" or ".BMP" or ".TIF" or ".TIFF";
    private bool IsText => !IsFolder && Ending is ".TXT" or ".MD" or ".LOG" or ".CSV" or ".JSON" or ".XML" or ".INI" or ".YML" or ".YAML" or ".SRT" or ".NFO" or ".RTF" or ".HTML" or ".HTM" or ".CSS" or ".JS" or ".SWIFT" or ".CS" or ".C" or ".H" or ".PY" or ".SH" or ".PLIST" or ".CONF" or ".CFG" or ".TOML";
    public bool IsDocument => !IsFolder && Ending == ".PDF";
    /// <summary>What Windows plays by itself, by the name it gives to its kind. Null for anything else.</summary>
    public string? PlayedAs => IsFolder ? null : Ending switch
    {
        ".MP3" => "audio/mpeg", ".M4A" or ".AAC" => "audio/mp4", ".WAV" => "audio/wav", ".FLAC" => "audio/flac", ".WMA" => "audio/x-ms-wma",
        ".MP4" or ".M4V" => "video/mp4", ".MOV" => "video/quicktime", ".AVI" => "video/avi", ".WMV" => "video/x-ms-wmv", ".MKV" => "video/x-matroska", ".WEBM" => "video/webm", _ => null,
    };
    /// <summary>The server sends the whole file on the connection of the chat: not a large one.</summary>
    public bool CanPreview => server.IsOnline && !IsAway && (IsPicture || IsText || IsDocument || PlayedAs is not null) && entry.Size is > 0 and <= 10 * 1024 * 1024 && server.May("wired.account.transfer.download_files") && (!IsManaged || entry.Readable);
    /// <summary>In a search, what matters is where it is.</summary>
    public bool IsFound { get; init; }
    public string Place => entry.Path[..Math.Max(1, entry.Path.LastIndexOf('/'))];
    public string DetailText => IsFound ? Place : TimeText;
    public string KindText => server.Texts[$"File_{(entry.Kind is "folder" or "uploads" or "dropbox" or "sync" ? entry.Kind : "file")}"];
    /// <summary>As the Explorer names it: "JPG file".</summary>
    public string KindName => IsFolder || Ending.Length < 2 ? KindText : server.Texts.Format("File_Ending", Ending[1..]);
    public string SizeText => !IsFolder ? ServerModel.SizeText(entry.Size) : entry.Items == 1 ? server.Texts["File_OneItem"] : server.Texts.Format("File_Items", entry.Items);
    /// <summary>The colour given to it, from 0 (none) to 7.</summary>
    public uint Label => entry.Label is { } label and <= 7 ? label : 0;
    public bool HasLabel => Label > 0;
    public string TimeText => entry.Time is > 0 and var time ? server.ShortTime(DateTimeOffset.FromUnixTimeMilliseconds(time)) : "";
    public string AccessibleName => $"{Name}, {(IsShareRoot ? MarkTip : KindText)}, {SizeText}{(IsSharedHere ? ", " + MarkTip : "")}{(DetailText.Length > 0 ? ", " + DetailText : "")}{(HasLabel ? ", " + server.Texts[$"Label_{Label}"] : "")}";
    public override string ToString() => AccessibleName;

    // What the account may do with it. The server has the last word.
    public bool CanDownload => server.IsOnline && !IsAway && server.May("wired.account.transfer.download_files") && (!IsManaged || entry.Readable);
    // What another server shares is changed there.
    private bool IsOurs => server.IsOnline && !IsFromElsewhere;
    public bool CanDelete => IsOurs && entry.Kind switch { "sync" => entry.Writable, "dropbox" => entry.Readable && entry.Writable, _ => server.May("wired.account.file.delete_files") };
    public bool CanRename => IsOurs && (IsManaged ? entry.Writable : server.May("wired.account.file.move_files"));
    public bool CanLook => server.IsOnline && !IsAway && server.May("wired.account.file.get_info") && (!IsManaged || entry.Readable);
    public bool CanLabel => IsOurs && (IsManaged ? entry.Writable : server.May("wired.account.file.set_label"));
    /// <summary>To put it elsewhere, or a link to it.</summary>
    internal bool CanLeave(bool isLink) => IsOurs && (IsManaged ? isLink ? entry.Readable : entry.Writable : server.May(isLink ? "wired.account.file.create_links" : "wired.account.file.move_files"));
    internal bool CanReceive(bool isLink) => IsOurs && IsFolder && (IsManaged ? entry.Writable : server.May(isLink ? "wired.account.file.create_links" : "wired.account.file.move_files"));
    internal bool CanUpload => IsOurs && (IsManaged ? entry.Writable : entry.Kind == "uploads" || server.May("wired.account.transfer.upload_anywhere"));
    internal bool CanCreate => IsOurs && (IsManaged ? entry.Writable : server.May("wired.account.file.create_directories"));
}

/// <summary>A folder of the way from the first to the one on screen.</summary>
public sealed record Crumb(string Name, string Path)
{
    public override string ToString() => Name;
}

public sealed record FileCard(string Name, IReadOnlyList<KeyValuePair<string, string>> Lines, FileDetails Details);

/// <summary>What can be changed of a file: what is said of it, and who may open it.</summary>
public sealed class FileDetails
{
    private readonly ServerModel server;
    private readonly FilesInfoEvent told;
    private bool IsManaged => told.Entry.Kind is "dropbox" or "sync";

    internal FileDetails(ServerModel server, FilesInfoEvent told) => (this.server, this.told) = (server, told);

    public string Path => told.Entry.Path;
    public string Comment => told.Comment;
    public uint Label => told.Label ?? 0;
    public string Kind => told.Entry.Kind;
    public Rights? Rights => told.Rights;
    public bool IsFolder => told.Entry.Kind != "file";
    // As on the servers: who may write in a folder that has its own rights may say what it is.
    private bool IsOurs => server.IsOnline && told.Entry.Origin is null;
    private bool May(string act) => IsOurs && (IsManaged ? told.Entry.Writable : server.May($"wired.account.file.set_{act}"));
    public bool CanComment => May("comment");
    public bool CanLabel => May("label");
    /// <summary>A synchronised folder is made on the Mac, with rules that are not shown here.</summary>
    public bool CanChangeKind => IsFolder && Kind != "sync" && Path != "/" && IsOurs && server.May("wired.account.file.set_type");
    public bool CanChangeRights => Kind == "dropbox" && IsOurs && server.May("wired.account.file.set_permissions");
    /// <summary>What closing it to some would do. Null when it is shared with nobody.</summary>
    public string? SharedWarning => CanChangeKind || CanChangeRights ? server.Files.SharedWarning(Path) : null;
    public bool CanChange => CanComment || CanLabel || CanChangeKind || CanChangeRights;

    /// <summary>Only what changed, one after the other, up to the first that is refused.</summary>
    public void Save(string comment, uint label, string kind, Rights? rights, Action<string?> then)
    {
        var left = new Queue<BridgeCommand>();
        if (CanComment && comment.Trim() != Comment.Trim()) left.Enqueue(new FilesCommentCommand(Path, comment.Trim()));
        if (CanLabel && label != Label) left.Enqueue(new FilesLabelCommand(Path, label));
        if (CanChangeKind && kind != Kind) left.Enqueue(new FilesKindCommand(Path, kind));
        if (rights is not null && rights != Rights && kind == "dropbox" && server.May("wired.account.file.set_permissions")) left.Enqueue(new FilesSetRightsCommand(Path, rights));
        void Next(string? problem)
        {
            if (problem is null && left.TryDequeue(out var command)) { server.Ask(command, Next); return; }
            if (problem is null) server.Files.ReloadSoon(Paths.Parent(Path));
            then(problem);
        }
        Next(null);
    }
}

public sealed class TransferModel : Observable
{
    private readonly ServerModel server;
    private readonly BridgeCommand asked;
    private TransferEvent told;

    internal TransferModel(ServerModel server, BridgeCommand asked, TransferEvent told)
    {
        (this.server, this.asked, this.told) = (server, asked, told);
        Pause = new(() => { isPaused = true; server.Ask(new TransferCancelCommand(this.told.Transfer)); }, () => !IsOver);
        // For good: what came is not kept, and nothing is left of it here.
        Cancel = new(() =>
        {
            isGivenUp = true;
            if (IsOver) server.Transfers.Remove(this); else server.Ask(new TransferCancelCommand(this.told.Transfer, true));
        }, () => !IsOver || IsPaused || HasFailed);
        Retry = new(() => server.Transfers.Again(this), () => CanRetry);
    }

    internal BridgeCommand Asked => asked;
    /// <summary>For something else than to be kept: a file dragged out of the window.</summary>
    internal bool IsPassing { get; init; }
    internal string State => told.State;

    /// <summary>As it was at the end of a former day: what was under way is paused.</summary>
    internal static TransferModel Restore(ServerModel server, KeptTransfer kept)
    {
        var isOver = kept.Told.State is "finished" or "failed";
        BridgeCommand command = kept.Told.Upload ? new TransferUploadCommand(kept.From, kept.To, kept.IsFolder ? true : null) : kept.IsFolder ? new TransferDownloadCommand(kept.From, kept.To, null, true, kept.Told.Origin) : new TransferDownloadCommand(kept.From, kept.To, kept.Told.Total, null, kept.Told.Origin);
        return new(server, command, kept.Told with { Transfer = 0, State = isOver ? kept.Told.State : "cancelled", Speed = 0, Position = 0 }) { isPaused = !isOver };
    }

    internal KeptTransfer? Kept => IsPassing || isGivenUp ? null : asked switch
    {
        TransferDownloadCommand download => new(download.Path, download.Folder, download.Whole == true, isPaused, told),
        TransferUploadCommand upload => new(upload.File, upload.Folder, upload.Whole == true, isPaused, told),
        _ => null,
    };
    internal ulong Id => told.Transfer;
    public string Name => told.Name;
    /// <summary>The one the file comes from, when it is another.</summary>
    public string ServerName => told.Origin is { } from ? server.Texts.Format("Transfer_From", from) : server.Name;
    internal ulong Done => told.Done;
    internal ulong Total => told.Total;
    internal double Speed => told.Speed;
    public bool IsUpload => told.Upload;
    public bool IsFolder => told.Files is not null;
    public string Glyph => IsFolder ? "\uE8B7" : told.Upload ? "\uE898" : "\uE896";
    public bool IsOver => told.State is "finished" or "failed" or "cancelled";
    public bool IsFinished => told.State == "finished";
    public bool HasFailed => told.State == "failed";
    public bool IsRunning => told.State == "running";
    /// <summary>Under way, and how far is not known yet.</summary>
    public bool IsUncertain => !IsOver && (!IsRunning || told.Total == 0);
    public double Percent => told.Total == 0 ? IsFinished ? 100 : 0 : Math.Min(100, 100.0 * told.Done / told.Total);
    /// <summary>An interrupted one goes on where it was.</summary>
    public bool CanRetry => told.State is "failed" or "cancelled" && server.IsOnline;
    /// <summary>By the user, who put it aside; or after it failed.</summary>
    public bool CanResume => IsPaused && CanRetry;
    public bool CanTryAgain => CanRetry && !IsPaused;
    /// <summary>What has come so far goes with it: worth a question.</summary>
    public bool HasMuch => !told.Upload && !IsFinished && told.Done > 1_000_000;
    public bool CanGiveUp => !IsOver || IsPaused || HasFailed;
    public void Forget() { if (IsOver) server.Transfers.Remove(this); }
    /// <summary>What was received, or what is sent: both are on this computer.</summary>
    public bool CanShowFile => told.Upload || IsFinished;
    public string LocalPath => told.LocalPath;
    /// <summary>Its place on the server. An upload has one once it is there.</summary>
    public bool CanShowOnServer => server.IsOnline && told.RemotePath.Length > 0 && (!told.Upload || IsFinished);
    public void ShowOnServer() { if (CanShowOnServer) server.ShowFile(told.RemotePath); }
    internal bool IsUploadRefused => told is { Upload: true, State: "failed", Reason: "file_exists" };
    private bool isPaused, isGivenUp;
    internal bool IsGivenUp => isGivenUp;
    /// <summary>By the user, who goes on with it when they wish.</summary>
    public bool IsPaused => isPaused && told.State == "cancelled";
    public Command Pause { get; }
    public Command Cancel { get; }
    public Command Retry { get; }

    public string Detail
    {
        get
        {
            var texts = server.Texts;
            var size = ServerModel.SizeText(told.Total);
            if (told is { State: "finished", Files: { } count })
            {
                return told.Skipped is > 0 and var skipped ? texts.Format(told.Upload ? "Transfer_WholeSentPart" : "Transfer_WholePart", told.FilesDone ?? 0, size, skipped)
                    : texts.Format(told.Upload ? "Transfer_WholeSent" : "Transfer_Whole", count, size);
            }
            if (told is { State: "connecting", Files: not null }) return texts[told.Upload ? "Transfer_Preparing" : "Transfer_Listing"];
            return told.State switch
            {
                "waiting" => texts["Transfer_Waiting"],
                "connecting" => texts["Transfer_Connecting"],
                "queued" => told.Origin is { } from ? texts.Format("Transfer_QueuedAway", from, told.Position) : texts.Format("Transfer_Queued", told.Position),
                // All has left this computer: a server that limits uploads has not read it all yet.
                "running" when told.Upload && told.Files is null && told.Total > 0 && told.Done >= told.Total => texts.Format("Transfer_Finishing", size),
                "running" when told.Speed > 1 => texts.Format("Transfer_Running", ServerModel.SizeText(told.Done), size, ServerModel.SizeText((ulong)told.Speed), Remaining()),
                "running" => texts.Format("Transfer_Started", ServerModel.SizeText(told.Done), size),
                "finished" => texts.Format(told.Upload ? "Transfer_Sent" : "Transfer_Received", size),
                "cancelled" => texts[IsPaused ? "Transfer_Paused" : "Transfer_Cancelled"],
                _ => server.Reason(told.Reason ?? "failed"),
            };
        }
    }

    private string Remaining()
    {
        var seconds = (told.Total - Math.Min(told.Done, told.Total)) / told.Speed;
        return seconds < 60 ? server.Texts["Transfer_LessThanAMinute"] : seconds < 5_400 ? server.Texts.Format("Transfer_Minutes", (int)Math.Ceiling(seconds / 60)) : server.Texts.Format("Transfer_Hours", (int)Math.Round(Math.Min(seconds, 1e9) / 3_600));
    }

    public string AccessibleName => $"{Name}, {Detail}";
    public override string ToString() => AccessibleName;

    internal void Update(TransferEvent now)
    {
        told = now;
        Changed(string.Empty);
        Pause.Refresh();
        Cancel.Refresh();
        Retry.Refresh();
    }

    internal void Refresh() => Update(told);
    /// <summary>The session was closed: the bridge ends it without a word.</summary>
    internal void Closed() { if (!IsOver) Update(told with { State = "cancelled", Speed = 0 }); }
}

/// <summary>What comes and goes with a server.</summary>
public sealed class TransfersModel : Observable
{
    private readonly ServerModel server;
    /// <summary>In the order they were asked: the bridge tells of a new transfer right after it accepted it.</summary>
    private readonly Queue<BridgeCommand> asked = [];

    internal TransfersModel(ServerModel server)
    {
        this.server = server;
        ClearFinished = new(() =>
        {
            // One that is paused waits for its owner: it is not over.
            foreach (var transfer in All.Where(transfer => transfer.IsOver && !transfer.IsPaused).ToList()) Drop(transfer);
            Tell();
        }, () => All.Any(transfer => transfer.IsOver && !transfer.IsPaused));
        foreach (var kept in server.History.Transfers(server.Saved.Id).Reverse())
        {
            var made = TransferModel.Restore(server, kept);
            All.Insert(0, made);
            server.App.Transfers.Added(made);
        }
        signature = Signature();
    }

    /// <summary>What is worth writing down again: which ones, and where each one is. Not how far, which changes all the time.</summary>
    private int signature;
    private int Signature() => All.Aggregate(17, (sum, transfer) => HashCode.Combine(sum, transfer.Asked, transfer.State, transfer.IsPaused));

    /// <summary>To be found again another day.</summary>
    internal void Keep()
    {
        signature = Signature();
        server.History.SaveTransfers(server.Saved.Id, [.. All.Select(transfer => transfer.Kept).OfType<KeptTransfer>().Take(200)]);
    }

    public ObservableCollection<TransferModel> All { get; } = [];
    public bool HasAny => All.Count > 0;
    public int Running => All.Count(transfer => !transfer.IsOver);
    public bool HasRunning => Running > 0;
    public Command ClearFinished { get; }

    internal void Download(string path, string folder, ulong size, bool isFolder, string? origin = null) => Start(isFolder ? new TransferDownloadCommand(path, folder, null, true, origin) : new TransferDownloadCommand(path, folder, size, null, origin));
    internal void Upload(string file, string folder, bool isFolder) => Start(new TransferUploadCommand(file, folder, isFolder ? true : null));

    /// <summary>Of what is dragged out of the program: who waits for it hears how it ended. Null: it did not begin.</summary>
    internal void Fetch(FileModel file, string folder, Action<TransferModel?> then)
    {
        var command = new TransferDownloadCommand(file.Path, folder, file.Entry.Size, null, file.Origin);
        ended[command] = then;
        Start(command);
    }

    private readonly Dictionary<BridgeCommand, Action<TransferModel?>> ended = new(ReferenceEqualityComparer.Instance);

    private void Start(BridgeCommand command)
    {
        asked.Enqueue(command);
        server.Ask(command, problem =>
        {
            if (problem is null) return;
            if (ended.Remove(command, out var then)) then(null);
            // Refused, it will not be told of.
            var others = asked.Where(other => !ReferenceEquals(other, command)).ToList();
            asked.Clear();
            foreach (var other in others) asked.Enqueue(other);
            server.Say(problem);
        });
    }

    private void Drop(TransferModel transfer) { All.Remove(transfer); server.App.Transfers.Removed(transfer); }
    internal void Remove(TransferModel transfer) { Drop(transfer); Tell(); }
    internal void Forget() { foreach (var transfer in All.ToList()) Drop(transfer); Tell(); }

    internal void Again(TransferModel transfer)
    {
        Drop(transfer);
        Start(transfer.Asked);
        Tell();
    }

    internal void Apply(TransferEvent e)
    {
        var known = All.FirstOrDefault(transfer => transfer.Id == e.Transfer);
        if (known is { IsGivenUp: true } && e.State == "cancelled") { Drop(known); Tell(); return; }
        var (made, former) = (known, known?.State);
        if (known is not null) known.Update(e);
        else if (asked.TryDequeue(out var command))
        {
            made = new TransferModel(server, command, e) { IsPassing = ended.ContainsKey(command) };
            All.Insert(0, made);
            server.App.Transfers.Added(made);
        }
        else return;
        if (e is { State: "finished", Upload: true }) server.Files.ReloadSoon(Paths.Parent(e.RemotePath));
        // Said where one looks: the list of the transfers may be closed.
        if (e is { State: "failed", Upload: true, Reason: "file_exists" }) server.Say(server.Texts.Format("File_Exists", e.Name));
        else if (e.State == "failed" && former != e.State) server.App.Note($"{e.Name} — {server.Reason(e.Reason ?? "failed")}", server);
        if (made is { IsPassing: false } && former != e.State) Happened(made, e);
        if (made is { IsOver: true } && ended.Remove(made.Asked, out var then)) then(made);
        Tell();
    }

    /// <summary>What the user stopped is no news to them.</summary>
    private void Happened(TransferModel transfer, TransferEvent e)
    {
        var what = e.State switch { "running" => Happening.TransferStarted, "finished" or "failed" => Happening.TransferDone, _ => (Happening?)null };
        if (what is not { } told) return;
        var title = server.Texts.Format(e.State switch { "running" => "Told_TransferStarted", "finished" => "Told_TransferDone", _ => "Told_TransferFailed" }, transfer.Name);
        server.Happened(told, "transfer", title, $"{transfer.Detail} — {server.Name}", $"{title}. {transfer.Detail}");
    }

    internal void Closed()
    {
        asked.Clear();
        foreach (var transfer in All) transfer.Closed();
        foreach (var then in ended.Values.ToList()) then(null);
        ended.Clear();
        Tell();
    }

    internal void Refresh() { foreach (var transfer in All.Where(transfer => transfer.IsOver)) transfer.Refresh(); }

    private void Tell()
    {
        if (Signature() != signature) Keep();
        foreach (var name in new[] { nameof(HasAny), nameof(Running), nameof(HasRunning) }) Changed(name);
        ClearFinished.Refresh();
        server.TransfersChanged();
        server.App.Transfers.Tell();
    }
}
