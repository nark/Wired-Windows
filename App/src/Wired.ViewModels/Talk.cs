using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>A place where one writes and reads: a chat, or a conversation with one person.</summary>
public abstract class Talk : Observable, IComposer
{
    private string draft = "";
    private string? problem;
    private int unread;
    private bool isSending;

    protected Talk(ServerModel server)
    {
        Server = server;
        Transcript = new(server.Texts, server.Clock) { IsLookedAt = () => server.IsShowing(this), Hidden = HidesLines ? (user, nick, origin) => server.HiddenPeople.Find(nick, origin, user: user == 0 ? null : user) : null };
        Files = new(server.Texts, server.Thread);
        Files.PropertyChanged += (_, _) => { Send!.Refresh(); Changed(nameof(Notice)); };
        Send = new Command(SendDraft, () => CanWrite && (draft.Trim().Length > 0 || Files.HasAny) && !isSending && Files.IsSettled);
    }

    protected ServerModel Server { get; }
    public ServerModel On => Server;
    /// <summary>Several people write here, some of whom may be hidden.</summary>
    private bool HidesLines => this is ChatModel;
    private protected bool IsHiddenLine(Said said) => HidesLines && !said.IsOwn && Server.Hides(said.Nick, said.Author, user: said.Person == 0 ? null : said.Person);
    public Transcript Transcript { get; }
    public abstract string Title { get; }
    public abstract bool CanWrite { get; }
    /// <summary>In the field when nothing is typed: why one cannot write, when one cannot.</summary>
    public abstract string Placeholder { get; }
    public Command Send { get; }
    public DraftFiles Files { get; }
    /// <summary>Null where nobody is named: in a private message.</summary>
    public virtual NickCompletion? Completion => null;
    public virtual bool CanAttach => CanWrite && Server.May("wired.account.attachment.upload");
    public virtual string? AttachProblem => null;
    public virtual string? Notice => null;
    /// <summary>Files are on their way: the message leaves once the server has them.</summary>
    public bool IsSending { get => isSending; private set { if (Set(ref isSending, value)) Send.Refresh(); } }

    public void Attach(IEnumerable<string> paths) { if (CanAttach) Files.Add(paths, wrong => SendProblem = wrong); }

    /// <summary>What was typed stays there until the server took it.</summary>
    public string Draft { get => draft; set { if (Set(ref draft, value)) { Send.Refresh(); DraftChanged(); } } }
    public string? SendProblem { get => problem; protected set { if (Set(ref problem, value)) Changed(nameof(HasSendProblem)); } }
    public bool HasSendProblem => problem is not null;

    public int Unread { get => unread; internal set { if (Set(ref unread, value)) { Changed(nameof(HasUnread)); Changed(nameof(AccessibleName)); Server.UnreadChanged(); } } }
    public bool HasUnread => unread > 0;
    /// <summary>Among those that are not read, how many name the user.</summary>
    public int Mentions { get; private protected set { if (Set(ref field, value)) { Changed(nameof(HasMentions)); Changed(nameof(AccessibleName)); } } }
    public bool HasMentions => Mentions > 0;
    public virtual string AccessibleName => unread == 0 ? Title : Mentions > 0 ? Server.Texts.Format("Talk_AccessibleMentions", Title, unread, Mentions) : Server.Texts.Format("Talk_AccessibleUnread", Title, unread);

    protected virtual void DraftChanged() { }
    /// <summary>Sends, or says at once what is wrong. Null when it is on its way or done.</summary>
    protected abstract string? Post(string text, IReadOnlyList<string>? files, Action<string?> then);

    // What was sent from here, to say it again or to correct it.

    private readonly List<string> sent = [];
    private int recalled = -1;
    private string typed = "";

    /// <summary>Back to what was sent before, or forth to what was being typed. False when there is nothing that way.</summary>
    public bool Recall(bool isBack)
    {
        // Changed since, it is a new text: one starts from the last again.
        if (recalled >= 0 && draft != sent[recalled]) recalled = -1;
        if (isBack)
        {
            if (sent.Count == 0 || recalled == 0) return false;
            if (recalled < 0) (typed, recalled) = (draft, sent.Count);
            Draft = sent[--recalled];
            return true;
        }
        if (recalled < 0) return false;
        if (++recalled < sent.Count) { Draft = sent[recalled]; return true; }
        recalled = -1;
        Draft = typed;
        return true;
    }

    private void SendDraft()
    {
        if (draft.Trim() is { Length: > 0 } said && (sent.Count == 0 || sent[^1] != said)) { sent.Add(said); if (sent.Count > 100) sent.RemoveAt(0); }
        recalled = -1;
        var text = Server.ReplacesSmileys ? Smileys.Replace(draft.Trim(), Server.App.Preferences.Smileys) : draft.Trim();
        var files = Files.Take();
        SendProblem = null;
        Draft = "";
        IsSending = files.Count > 0;
        void Ended(string? wrong)
        {
            IsSending = false;
            if (wrong is null)
            {
                if (files.Count == 0) return;
                var store = Server.App.Attachments;
                Server.Thread.Aside(() => { foreach (var file in files) { store.KeepFile(file.Path); DraftFiles.Forget(file); } }, () => { });
                return;
            }
            Files.GiveBack(files);
            // Given back, before what was typed meanwhile: neither is lost.
            Draft = draft.Trim().Length == 0 ? text : $"{text}\n{draft}";
            SendProblem = wrong;
        }
        if (Post(text, DraftFiles.Paths(files), Ended) is { } atOnce) Ended(atOnce);
    }

    /// <summary>Something said by someone else, or by oneself, just now.</summary>
    protected void Hear(Said said)
    {
        // It waits, and nothing tells of it.
        if (IsHiddenLine(said)) { Transcript.Add(said, isNew: true); return; }
        var isSeen = said.IsOwn || Server.IsShowing(this);
        if (!isSeen && unread == 0) Transcript.MarkUnread();
        Transcript.Add(said, isNew: !isSeen);
        if (isSeen) return;
        if (said.IsMention) Mentions++;
        Unread++;
        if (IsForUser(said)) Announce(said);
    }

    /// <summary>Worth a notification, when it is not on screen.</summary>
    private protected virtual bool IsForUser(Said said) => true;
    private protected abstract string NoticeKey { get; }
    private protected virtual string NoticeTitle(Said said) => $"{said.Name} — {Server.Name}";
    private protected virtual void Announce(Said said) => Server.Notices.Add(Happening.Private, NoticeKey, NoticeTitle(said), TextOf(said));
    /// <summary>What it shares goes by its title.</summary>
    private protected string TextOf(Said said) => said.Text.Length > 0 ? SharedLink.ByTitle(said.Text, Server.Texts) : string.Join(", ", said.Attachments.Select(file => file.Name));

    internal virtual void Read()
    {
        Mentions = 0;
        Transcript.AllRead();
        Transcript.LookAgain();
        Unread = 0;
        Server.Notices.Remove(NoticeKey);
    }

    internal virtual void Refresh()
    {
        Changed(string.Empty);
        Send.Refresh();
    }
}

/// <summary>The commands of the other clients.</summary>
public sealed record ChatCommand(string Word, bool NeedsText, string? Privilege)
{
    public static IReadOnlyList<ChatCommand> All { get; } =
    [
        new("/me", true, null), new("/nick", true, null), new("/status", true, null), new("/topic", true, "wired.account.chat.set_topic"),
        new("/broadcast", true, "wired.account.message.broadcast"), new("/stats", false, null), new("/clear", false, null), new("/afk", false, null), new("/help", false, null),
    ];

    /// <summary>The command a line starts with, and what follows it. Null when it is not one.</summary>
    public static (ChatCommand Command, string Text)? Parse(string text)
    {
        var word = text.Split([' ', '\n', '\t'], 2);
        return All.FirstOrDefault(command => command.Word == word[0]) is { } command ? (command, word.Length > 1 ? word[1].Trim() : "") : null;
    }

    /// <summary>Those that start as what is written, and that the account may use. None once the first word is over: what follows is the user's own.</summary>
    public static IReadOnlyList<ChatCommand> Matching(string text, Func<string, bool> isAllowed)
    {
        if (!text.StartsWith('/') || text.Any(char.IsWhiteSpace)) return [];
        var found = All.Where(command => command.Word.StartsWith(text, StringComparison.OrdinalIgnoreCase) && (command.Privilege is null || isAllowed(command.Privilege))).ToList();
        // Written whole, one without a text has nothing left to suggest.
        return found is [{ NeedsText: false } only] && only.Word == text ? [] : found;
    }
}

/// <summary>A command as the list above the field shows it.</summary>
public sealed record CommandSuggestion(string Word, string Usage, string Completed)
{
    public override string ToString() => $"{Word}, {Usage}";
}

/// <summary>Tells the others that one is writing: at the first letter, then every four seconds as long as it goes on.</summary>
internal sealed class TypingTeller(TimeProvider clock, Action<bool> tell)
{
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(4);
    private DateTimeOffset? toldAt;

    public void Changed(string draft)
    {
        // A command is nobody's business.
        var isWriting = draft.Trim().Length > 0 && !draft.StartsWith('/');
        var now = clock.GetUtcNow();
        if (!isWriting) Stop();
        else if (toldAt is not { } last || now - last >= Pause)
        {
            toldAt = now;
            tell(true);
        }
    }

    public void Stop()
    {
        if (toldAt is null) return;
        toldAt = null;
        tell(false);
    }

    /// <summary>The connection went: the server knows nothing of it any more.</summary>
    public void Forget() => toldAt = null;
}
