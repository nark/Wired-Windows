using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>The folders other servers share: each server has its own at the top of the files. They are read and downloaded, and nothing is changed there.</summary>
public sealed partial class FilesModel
{
    /// <summary>The linked servers that do not answer.</summary>
    private readonly HashSet<string> away = [];
    private (string Path, Action<ShareDraft?, string?> Then)? sharesAsked;
    private (string Path, Action<Rights?> Then)? rightsAsked;

    /// <summary>The linked server that shares that folder. Null for those of this one.</summary>
    internal string? OriginOf(string path) => path == "/" ? null : Paths.Way(path).Skip(1).Select(step => known.GetValueOrDefault(step)?.Origin).FirstOrDefault(origin => origin is not null);
    internal bool IsAway(string origin) => away.Contains(origin);
    /// <summary>As it is shown, the first folder in the language of the user when it is that of another server.</summary>
    internal string ShownName(string path) => known.GetValueOrDefault(path) is { } entry ? FileModel.NameOf(entry) : Paths.Name(path);
    internal string ShownPath(string path) => OriginOf(path) is null ? path : string.Concat(Paths.Way(path).Skip(1).Select(step => "/" + ShownName(step)));

    private string? Origin => IsSearching ? null : OriginOf(Path);
    private IReadOnlyList<string> Readers => IsSearching || Path == "/" ? [] : known.GetValueOrDefault(Path)?.SharedWith ?? [];
    /// <summary>Above the files: where the folder comes from, or that its server does not answer; for one of this server, who else reads it. Null for most.</summary>
    public string? SourceText => Origin is { } from ? server.Texts.Format(IsAway(from) ? "Linked_Away" : "Linked_SharedBy", from)
        : Readers.Count > 0 ? server.Texts.Format("Linked_AlsoRead", server.Boards.Named(Readers)) : null;
    /// <summary>All of it: the line is cut when there is no room.</summary>
    public string? SourceTip => Readers.Count > 1 ? string.Join(", ", Readers) : SourceText;
    public bool HasSource => SourceText is not null;
    internal const string LinkGlyph = "\uE71B", ReadersGlyph = "\uE716";
    public string SourceGlyph => Origin is null ? ReadersGlyph : LinkGlyph;

    /// <summary>The folder that holds it is not read by the same servers.</summary>
    internal bool IsWhereSharingStarts(FileEntry entry) => Paths.Parent(entry.Path) is var parent
        && (parent == "/" || known.GetValueOrDefault(parent) is { } holder && !AreSame(entry.SharedWith, holder.SharedWith));
    internal static bool AreSame(IReadOnlyList<string>? some, IReadOnlyList<string>? others) => (some ?? []).ToHashSet().SetEquals(others ?? []);

    /// <summary>What a list says of where it comes from, before it is shown.</summary>
    private void Learn(FilesEvent e)
    {
        foreach (var entry in e.Entries) if (entry.Origin is { } from) SetAway(from, entry.Available == false);
        // One came straight here: the folder itself is in no list that was read.
        if (e.Path == "/" || e.Entries.Count == 0 || shown.ContainsKey(Paths.Parent(e.Path))) return;
        // Its files say who reads it. With folders only, one of them may be all that is shared.
        var told = known.GetValueOrDefault(e.Path);
        var readers = e.Entries.Any(entry => entry.Kind == "file") ? e.Entries.FirstOrDefault(entry => entry is { Kind: "file", SharedWith: not null })?.SharedWith
            : told is not null ? told.SharedWith : e.Entries.All(entry => entry.SharedWith is not null) ? e.Entries[0].SharedWith : null;
        known[e.Path] = (told ?? new(e.Path, Paths.Name(e.Path), "folder", 0, 0, true, true)) with { Origin = e.Entries[0].Origin, SharedWith = readers };
    }

    private void SetAway(string origin, bool isAway)
    {
        if (!(isAway ? away.Add(origin) : away.Remove(origin))) return;
        foreach (var file in shown.Values.SelectMany(folder => folder.Entries).Where(file => file.Origin == origin)) file.Refresh();
        Tell();
    }

    /// <summary>That server is back, or gone: what it holds is not announced, and is asked for again.</summary>
    private void ReadAgain(string branch)
    {
        foreach (var folder in OnScreen().Where(folder => Paths.IsIn(folder.Path, branch)).ToList()) folder.ReloadSoon(evenFailed: true);
    }

    /// <summary>The folder of another server was given another name here: who was in it is in it still.</summary>
    private bool Renamed(FolderModel top, string gone)
    {
        if (top.Path != "/" || known.GetValueOrDefault(gone)?.Origin is not { } origin || top.Entries.FirstOrDefault(file => file.Origin == origin) is not { } now) return false;
        Path = now.Path + Path[gone.Length..];
        Arrange();
        Tell();
        Look();
        return true;
    }

    /// <summary>The board that has the name and the rights of all a server shares: the same for its boards, its chats and its folders.</summary>
    public BoardModel? BranchOf(FileModel file) => !file.IsShareRoot ? null
        : server.Boards.SharedBoard(file.Path[1..]) ?? new(server, new Board(file.Path[1..], true, false, file.Origin, !file.IsAway));

    // Sharing one of this server

    public bool CanShare(FileModel file) => file is { IsFolder: true, IsFromElsewhere: false, Path: not "/" } && server.Administration.Links is { IsAllowed: true, HasAny: true };

    /// <summary>With whom it is shared is asked first, then who may read it here.</summary>
    public void Share(FileModel file, Action<ShareDraft?, string?> then)
    {
        sharesAsked = (file.Path, (draft, problem) => then(draft, problem));
        server.Ask(new FolderSharesCommand(file.Path), problem =>
        {
            if (sharesAsked is not { } asked || asked.Path != file.Path) return;
            sharesAsked = null;
            asked.Then(null, problem ?? server.Reason("invalid_answer"));
        });
    }

    internal void Apply(FolderSharesEvent e)
    {
        if (sharesAsked is not { } asked || asked.Path != e.Path) return;
        sharesAsked = null;
        var folder = FolderAt(e.Path);
        if (folder.Kind is not ("dropbox" or "sync")) { asked.Then(new(server, folder, e.Links, isPrivate: false), null); return; }
        rightsAsked = (e.Path, rights =>
        {
            // People put files in it without seeing them: another server must not show them. What was shared can still be stopped.
            if (e.Links.Count == 0 && rights is { EveryoneRead: false, EveryoneWrite: true } or { GroupRead: false, GroupWrite: true, Group.Length: > 0 }) asked.Then(null, server.Texts["Linked_NoDropBox"]);
            else asked.Then(new(server, folder, e.Links, isPrivate: rights is { EveryoneRead: false }), null);
        });
        server.Ask(new FilesDetailsCommand(e.Path), problem => { if (problem is not null) RightsRead(e.Path, null); });
    }

    private bool RightsRead(string path, Rights? rights)
    {
        if (rightsAsked is not { } asked || asked.Path != path) return false;
        rightsAsked = null;
        asked.Then(rights);
        return true;
    }

    /// <summary>In the window of its rights: closed to some, a shared folder is no longer shared. Null when it is not.</summary>
    internal string? SharedWarning(string path) => server.Administration.Links.All.Any(link => link.SharedFolders.Contains(path)) ? server.Texts["Linked_FolderWarning"] : null;
}
