using Wired.Bridge;

namespace Wired.ViewModels.Demo;

/// <summary>The invented servers linked to that of the demonstration, and the boards one of them shares.</summary>
public sealed partial class DemoBridge
{
    /// <summary>The servers are of the version that can be linked, and one is linked to others.</summary>
    public bool HasLinks { get; init; }

    /// <summary>What an invitation says, by its code. The one of the demonstration is always the same.</summary>
    public Dictionary<string, InvitationAnswer> Invitations { get; } = new()
    {
        [DemoCode] = new("Harbour Tapes", "harbour.example", Fingerprint("5c1e"), Fingerprint("90ab")),
    };
    public const string DemoCode = "WIRED1DEMO7KQ2MX4TRH9ZC3PWN8LVJ5YB6GFD2SKA7QXE4MTR9HWZC3PN8VLJ5";

    public InvitationAnswer Read(InvitationQuestion question)
    {
        var plain = string.Concat(question.Text.Where(letter => !char.IsWhiteSpace(letter)));
        return Invitations.FirstOrDefault(known => plain.EndsWith(known.Key, StringComparison.OrdinalIgnoreCase)).Value ?? new();
    }

    private sealed class Links
    {
        public List<LinkedServer> All { get; } = [];
        public List<ServerInvitation> Waiting { get; } = [];
        public int Made { get; set; }
    }

    private const string Workshop = "The Workshop";
    private static string Branch => $"Shared by {Workshop}";

    private void MakeLinks(Session session)
    {
        if (!HasLinks || !session.Configuration.Host.StartsWith("garden", StringComparison.Ordinal) || session.Links.All.Count > 0) return;
        session.Links.All.AddRange(
        [
            new("1D000000-0000-4000-8000-000000000001", Workshop, "workshop.example", Fingerprint("77d0"), Fingerprint("41fe"), "connected", true, 3, Ago(300), [T("Jardin", "Garden")], ["Tools", "News"]),
            new("1D000000-0000-4000-8000-000000000002", "Night Radio", "radio.example", Fingerprint("a2b4"), Fingerprint("c8d6"), "connected", false, 2, Ago(3), null, ["Playlists", "Studio"]),
            new("1D000000-0000-4000-8000-000000000003", "Old Library", "library.example:4875", Fingerprint("e1f3"), Fingerprint("0957"), "unreachable", true, 0, Ago(900)),
        ]);
        session.Links.Waiting.Add(new("1E000000-0000-4000-8000-000000000001", "garden.example", Ago(1), Now + 23 * 3_600_000));
        ShareBoards(session);
    }

    // The chat of the other server, and one of here that is read there

    private const uint Bench = 0x4000_0001;
    private static readonly Person[] Away = [new(0x4000_0101, "Marta", "Sharpening chisels", false, 0, null, Workshop), new(0x4000_0102, "Jonas", "", true, 0, null, Workshop)];

    private const string Drawings = "/Shared by The Workshop";

    /// <summary>The folder of the other server, at the top of the files.</summary>
    private static void ShareFolders(Dictionary<string, List<FileEntry>> all)
    {
        FileEntry Made(string path, string kind, ulong size, uint items, long? time) => new(path, Paths.Name(path), kind, size, items, true, false, time, null, Workshop, true);
        all["/"].Add(Made(Drawings, "folder", 0, 1, null));
        all[Drawings] = [Made($"{Drawings}/Plans", "folder", 0, 3, null)];
        all[$"{Drawings}/Plans"] = [Made($"{Drawings}/Plans/Lathes", "folder", 0, 1, null), Made($"{Drawings}/Plans/Bench vice.pdf", "file", 2_400_000, 0, null), Made($"{Drawings}/Plans/Oak table.pdf", "file", 5_100_000, 0, null)];
        all[$"{Drawings}/Plans/Lathes"] = [Made($"{Drawings}/Plans/Lathes/Headstock.pdf", "file", 12_400_000, 0, null)];
    }

    private void HideFolders(Session session)
    {
        if (!session.Folders.TryGetValue("/", out var top)) return;
        top.RemoveAll(file => file.Origin == Workshop);
        Tell(session.Id, new FilesChangedEvent("/"));
    }

    private void ShareChats(Session session)
    {
        if (!HasLinks || !session.Configuration.Host.StartsWith("garden", StringComparison.Ordinal)) return;
        session.Chats.RemoveAll(chat => chat.Origin == Workshop);
        session.Chats.Add(new(Bench, "Workbench", false, false, false, null, null, Workshop, true, true));
    }

    private void ShareBoards(Session session)
    {
        foreach (var path in new[] { Branch, $"{Branch}/News", $"{Branch}/Tools", $"{Branch}/Tools/Lathes" }) { session.Boards.Add(new(path, true, path.StartsWith($"{Branch}/Tools", StringComparison.Ordinal), Workshop, true)); session.Threads[path] = []; }
        void Add(string board, string subject, string nick, double hours, string text, params (string Nick, double Hours, string Text)[] replies)
        {
            AddThread(session, $"{Branch}/{board}", subject, nick, hours, false, text, replies);
            var thread = session.Threads[$"{Branch}/{board}"][^1];
            session.Threads[$"{Branch}/{board}"][^1] = thread with { Author = Workshop };
            session.Posts[thread.Id] = [.. session.Posts[thread.Id].Select(post => post with { Author = Workshop })];
        }
        Add("Tools", "Sharpening a plane iron", "Paul", 50, "Start flat, finish on the **strop**. Ten minutes are enough.\n\n📎 angles.pdf", ("Inès", 40, "Thank you, I did it the other way round for years."), ("Paul", 5, "So did I."));
        Add("Tools", "Which vice for a small bench?", "Inès", 90, "It has to hold a door upright.");
        Add("Tools/Lathes", "Noise at low speed", "Marc", 30, "Mine hums under 300 turns. The belt?");
        Add("News", "Open day on the 12th", "Paul", 12, "Everyone is welcome, from two o'clock.");
        session.Reactions[$"{session.Threads[$"{Branch}/Tools"][0].Id}/"] = new() { ["1"] = "👍", ["2"] = "👍" };
    }

    private static List<string>? ReadersOf(Session session, Board board)
    {
        if (board.Origin is not null) return null;
        List<string> names = [.. session.Links.All.Where(one => (one.SharedBoards ?? []).Any(path => board.Path == path || board.Path.StartsWith(path + "/", StringComparison.Ordinal))).Select(one => one.Name).Order(StringComparer.CurrentCultureIgnoreCase)];
        return names.Count > 0 ? names : null;
    }

    private void TellLinks(Session session) => Tell(session.Id, new LinksEvent([.. session.Links.All], [.. session.Links.Waiting]));

    private void Change(Session session, string link, Func<LinkedServer, LinkedServer> change)
    {
        if (session.Links.All.FindIndex(one => one.Id == link) is >= 0 and var at) session.Links.All[at] = change(session.Links.All[at]);
        Tell(session.Id, new LinksChangedEvent());
    }

    /// <summary>Who reads it is said of the folder and of all it holds.</summary>
    private static void ReadFolder(Session session, string path)
    {
        string[] names = [.. session.Links.All.Where(one => one.SharedFolders?.Contains(path) == true).Select(one => one.Name)];
        foreach (var files in session.Folders.Values)
            for (var at = 0; at < files.Count; at++)
                if (Paths.IsIn(files[at].Path, path)) files[at] = files[at] with { SharedWith = names.Length > 0 ? names : null };
    }

    private static bool ReadsChat(Session session, LinkedServer link, uint chat) => session.Chats.Find(one => one.Id == chat) is { } it && link.SharedChats?.Contains(it.Name) == true;

    private string? AnswerLinks(Session session, BridgeCommand command)
    {
        var (id, links) = (session.Id, session.Links);
        switch (command)
        {
            case LinksListCommand: TellLinks(session); break;
            case LinksInviteCommand c:
                var made = new ServerInvitation($"1E000000-0000-4000-8000-0000000001{++links.Made:00}", c.Address, Now, Now + 24 * 3_600_000);
                links.Waiting.Add(made);
                Tell(id, new LinksInvitedEvent(made, DemoCode, $"wired3://{c.Address}/?invite={DemoCode}"));
                break;
            case LinksCancelCommand c: if (links.Waiting.RemoveAll(one => one.Id == c.Invitation) == 0) return "invitation_invalid"; break;
            case LinksAcceptCommand c when Read(new(c.Code)) is { Name: { } name } said:
                links.All.Add(new($"1D000000-0000-4000-8000-0000000001{++links.Made:00}", name, said.Address!, said.Fingerprint!, said.PostQuantumFingerprint!, "connected", true, 0, Now));
                Tell(id, new LinksChangedEvent());
                break;
            case LinksAcceptCommand: return "invitation_invalid";
            case LinksShowCommand c:
                if (links.All.Exists(one => one.Id == c.Link && one.Name == Workshop) && !session.Boards.Exists(board => board.Origin == Workshop)) { ShareBoards(session); TellBoards(session); ShareChats(session); TellChats(session); }
                if (session.Folders.TryGetValue("/", out var top) && !top.Exists(file => file.Origin == Workshop)) { ShareFolders(session.Folders); Tell(id, new FilesChangedEvent("/")); }
                Change(session, c.Link, one => one with { Shown = true });
                break;
            case LinksHideCommand c:
                if (links.All.Find(one => one.Id == c.Link) is not { } hiding) return "link_not_found";
                session.Boards.RemoveAll(board => board.Origin == hiding.Name);
                session.Chats.RemoveAll(chat => chat.Origin == hiding.Name);
                HideFolders(session);
                TellBoards(session);
                TellChats(session);
                Change(session, c.Link, one => one with { Shown = false });
                break;
            case FolderSharesCommand c: Tell(id, new FolderSharesEvent(c.Path, [.. links.All.Where(one => one.SharedFolders?.Contains(c.Path) == true).Select(one => one.Id)])); break;
            case FolderShareCommand c:
                for (var at = 0; at < links.All.Count; at++)
                {
                    var one = links.All[at];
                    IEnumerable<string> kept = (one.SharedFolders ?? []).Where(path => path != c.Path);
                    links.All[at] = one with { SharedFolders = [.. c.Links.Contains(one.Id) ? kept.Append(c.Path) : kept] };
                }
                ReadFolder(session, c.Path);
                Tell(id, new FilesChangedEvent(Paths.Parent(c.Path)));
                Tell(id, new LinksChangedEvent());
                break;
            case ChatSharesCommand c: Tell(id, new ChatSharesEvent(c.Chat, [.. links.All.Where(one => ReadsChat(session, one, c.Chat)).Select(one => one.Id)], true)); break;
            case ChatShareCommand c when session.Chats.Find(chat => chat.Id == c.Chat) is { } said:
                for (var at = 0; at < links.All.Count; at++)
                {
                    var one = links.All[at];
                    IEnumerable<string> kept = (one.SharedChats ?? []).Where(name => name != said.Name);
                    links.All[at] = one with { SharedChats = [.. c.Links.Contains(one.Id) ? kept.Append(said.Name) : kept] };
                }
                SetChat(session, c.Chat, chat => chat with { SharedWith = [.. links.All.Where(one => ReadsChat(session, one, c.Chat)).Select(one => one.Name)] });
                Tell(id, new LinksChangedEvent());
                break;
            case LinksUnlinkCommand c:
                if (links.All.Find(one => one.Id == c.Link) is not { } gone) return "link_not_found";
                links.All.Remove(gone);
                session.Boards.RemoveAll(board => board.Origin == gone.Name);
                session.Chats.RemoveAll(chat => chat.Origin == gone.Name);
                HideFolders(session);
                TellBoards(session);
                TellChats(session);
                Tell(id, new LinksChangedEvent());
                break;
            case BoardSharesCommand c: Tell(id, new BoardSharesEvent(c.Path, [.. links.All.Where(one => one.SharedBoards?.Contains(c.Path) == true).Select(one => one.Id)], true)); break;
            case BoardShareCommand c:
                for (var at = 0; at < links.All.Count; at++)
                {
                    var one = links.All[at];
                    IEnumerable<string> kept = (one.SharedBoards ?? []).Where(path => path != c.Path);
                    links.All[at] = one with { SharedBoards = [.. c.Links.Contains(one.Id) ? kept.Append(c.Path) : kept] };
                }
                TellBoards(session);
                Tell(id, new LinksChangedEvent());
                break;
            case BoardDeleteCommand c when c.Path == Branch && links.All.Find(one => one.Name == Workshop) is { } hidden: HideFolders(session); session.Chats.RemoveAll(chat => chat.Origin == Workshop); TellChats(session); Change(session, hidden.Id, one => one with { Shown = false }); break;
        }
        return null;
    }
}
