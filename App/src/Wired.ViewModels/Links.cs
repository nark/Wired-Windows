using System.IO.Pipes;
using System.Text;
using System.Text.RegularExpressions;

namespace Wired.ViewModels;

/// <summary>A wired:// address, reduced to what may be followed: a server, and a file on it. An account, a password or anything else it holds is left out.</summary>
/// <param name="Host">Empty: the server that is on screen.</param>
/// <param name="Path">Null: only the server.</param>
/// <param name="HadMore">It held an account, or something after "?": not used, and said.</param>
public sealed partial record WiredLink(string Host, uint Port, string? Path, bool HadMore)
{
    public const int Longest = 4_096;

    // What moves the cursor or turns the reading round: a path could then show as another.
    [GeneratedRegex(@"[\p{Cc}\p{Zl}\p{Zp}‎‏؜‪-‮⁦-⁩]", RegexOptions.None, 100)] private static partial Regex Disguise();

    /// <summary>Null for what is not such an address, or is not written as one should be.</summary>
    public static WiredLink? Parse(string text)
    {
        if (text.Length > Longest || InvitationLink.Is(text) || !text.StartsWith("wired://", StringComparison.OrdinalIgnoreCase) || !Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Port == 0) return null;
        var (host, port) = ("", ServerDraft.DefaultPort);
        if (uri.Host.Length > 0)
        {
            // In the letters of the network: a name written in look-alike letters cannot pass for another.
            string plain;
            try { plain = uri.IdnHost; } catch (UriFormatException) { return null; }
            if (ServerDraft.Parse(uri.Port > 0 ? $"{plain}:{uri.Port}" : plain) is not { } place) return null;
            (host, port) = place;
        }
        string path;
        try { path = Uri.UnescapeDataString(uri.AbsolutePath); } catch (UriFormatException) { return null; }
        if (Disguise().IsMatch(path) || path.Split('/').Any(part => part is "." or "..")) return null;
        path = "/" + string.Join('/', path.Split('/', StringSplitOptions.RemoveEmptyEntries));
        if (host.Length == 0 && path == "/") return null;
        return new(host, port, path == "/" ? null : path, uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0);
    }

    public string Place => Port == ServerDraft.DefaultPort ? Host : $"{Host}:{Port}";
}

/// <summary>Someone, or something, asks to open an address. Nothing is done before the user has seen where it leads and accepted.</summary>
public sealed class LinkRequest
{
    private readonly AppModel app;
    private readonly WiredLink link;
    private readonly ServerModel? known;

    internal LinkRequest(AppModel app, WiredLink link, ServerModel? known)
    {
        (this.app, this.link, this.known) = (app, link, known);
        var texts = app.Texts;
        var lines = new List<KeyValuePair<string, string>>
        {
            new(texts["Link_Server"], link.Host.Length == 0 ? known!.Address : link.Place),
            new(texts["Link_Known"], known is null ? texts["Link_Stranger"] : known.Name),
        };
        if (known is not { IsOnline: true }) lines.Add(new(texts["Link_Account"], known is null || known.Saved.Login == "guest" ? texts["Link_Visitor"] : texts.Format("Link_Yours", known.Saved.Login)));
        if (link.Path is { } path) lines.Add(new(texts["Link_File"], path));
        Lines = lines;
        Title = texts[link.Path is null ? "Link_TitleServer" : "Link_TitleFile"];
        Button = texts[known is { IsOnline: true } ? "Link_Fetch" : link.Path is null ? "Link_Connect" : "Link_ConnectFetch"];
        Notes = string.Join(' ', new[] { known is null ? texts["Link_Beware"] : "", link.HadMore ? texts["Link_More"] : "" }.Where(note => note.Length > 0));
    }

    /// <summary>When it is one of those that are there. Its window asks the question.</summary>
    public ServerModel? Server => known;
    public string Title { get; }
    /// <summary>Where it leads, line by line.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Lines { get; }
    public bool HasFile => link.Path is not null;
    public string Button { get; }
    public string Notes { get; }
    /// <summary>One that is not known can also be added, with an account.</summary>
    public bool CanAdd => known is null;

    /// <param name="folder">Where the file goes.</param>
    public void Accept(string folder)
    {
        app.Answered(this);
        // It may have been added, or removed, while the question was on screen.
        var server = known is not null && app.Servers.Contains(known) ? known : app.Find(link.Host, link.Port) ?? app.ConnectOnce(app.VisitorAt(link.Host, link.Port), null);
        if (server is null) return;
        app.Bring(server);
        if (link.Path is { } path) server.FetchFrom(path, folder);
        if (!server.IsOnline && server.Connect.CanExecute(null)) server.Connect.Execute(null);
    }

    public void Refuse() => app.Answered(this);

    /// <summary>To be filled in and added. Only the address: a link must not fill in an account.</summary>
    public ServerDraft Add()
    {
        app.Answered(this);
        var draft = app.NewDraft();
        draft.Address = link.Place;
        return draft;
    }
}

/// <summary>What Windows opens with a wired:// address, for this user alone.</summary>
public interface ILinkRegistry
{
    /// <summary>The command, or null when there is none.</summary>
    string? Command { get; }
    /// <summary>The one that counts in the end: that of the user, or else that of the computer.</summary>
    string? Effective { get; }
    /// <summary>Null takes everything away. False when Windows refused.</summary>
    bool Set(string? command);
}

/// <summary>Makes Wired the program of the wired:// addresses, and gives back what was there before when the user changes their mind.</summary>
/// <param name="more">For the wired3:// addresses: what is shared in the chats, and the invitations of the servers. Taken with the others, unless another program has them.</param>
public sealed class LinkProgram(ILinkRegistry registry, string program, ILinkRegistry? more = null)
{
    /// <summary>The address comes after a word of ours: whatever it holds, it is never read as an option.</summary>
    public const string Word = "--open";
    public string Command => $"\"{program}\" {Word} \"%1\"";
    public bool IsOn => registry.Command == Command;

    /// <summary>The name of the other program that opens them now. Null: none does, or Wired.</summary>
    public string? Other
    {
        get
        {
            if (registry.Effective is not { } command || IsOurs(command)) return null;
            var file = command.TrimStart() is ['"', .. var quoted] ? quoted.Split('"')[0] : command.Trim().Split(' ')[0];
            return file.Split('\\', '/')[^1] is { Length: > 0 } name ? name : command;
        }
    }

    /// <returns>What to keep of the former program, to give it back; null when it could not be done.</returns>
    public string? TurnOn(string former)
    {
        var there = registry.Command;
        if (there == Command) { TakeMore(); return former; }
        if (!registry.Set(Command)) return null;
        TakeMore();
        // Ours, from another folder, is nothing to come back to.
        return there is null || IsOurs(there) ? former : there;
    }

    public bool TurnOff(string former)
    {
        if (more?.Command is { } theirs && IsOurs(theirs)) more.Set(null);
        return registry.Command is not { } there || !IsOurs(there) || registry.Set(former.Length > 0 ? former : null);
    }

    private void TakeMore() { if (more is not null && more.Command != Command && (more.Effective is not { } there || IsOurs(there))) more.Set(Command); }

    /// <summary>At the start: the folder of Wired may have been moved. Another program chosen since is left alone.</summary>
    public void Refresh()
    {
        if (registry.Command is { } there && there != Command && IsOurs(there)) registry.Set(Command);
        // Accepted for the wired:// addresses by a version that did not know the others.
        if (IsOn) TakeMore();
    }

    private static bool IsOurs(string command) => command.EndsWith($"Wired.exe\" {Word} \"%1\"", StringComparison.OrdinalIgnoreCase);

    /// <summary>The address Windows gave, or null. A command line of any other shape is not one: quotes in an address could have made several words of it.</summary>
    public static string? AddressIn(IReadOnlyList<string> arguments) => arguments is [Word, { Length: <= WiredLink.Longest } address] && IsKnown(address) ? address : null;
    /// <summary>A server, something shared on one, or an invitation. Anything else is not for Wired.</summary>
    internal static bool IsKnown(string address) => address.Length <= WiredLink.Longest && (WiredLink.Parse(address) is not null || InvitationLink.Is(address) || address.StartsWith("wired3:", StringComparison.OrdinalIgnoreCase) && SharedLink.Parse(address) is not null);
    public static bool IsAsked(IReadOnlyList<string> arguments) => arguments is [Word, ..];
}

/// <summary>Asks once whether Wired opens the addresses of Windows, then does as the user says. Without a yes, nothing is written.</summary>
public sealed class LinkOffer(AppModel app, LinkProgram program)
{
    public bool IsOn => program.IsOn;
    public string? Other => program.Other;

    /// <summary>Whether to ask. Turned on already, it is an answer.</summary>
    public bool IsDue
    {
        get
        {
            if (app.Preferences.WereLinksAnswered) return false;
            if (!program.IsOn) return true;
            app.Preferences = app.Preferences with { WereLinksAnswered = true };
            return false;
        }
    }

    /// <summary>False when Windows refused: nothing is changed, and it is said.</summary>
    public bool Answer(bool isYes)
    {
        var now = app.Preferences with { WereLinksAnswered = true };
        var isDone = true;
        if (isYes && !program.IsOn) { if (program.TurnOn(now.FormerLinkProgram) is { } former) now = now with { FormerLinkProgram = former }; else isDone = false; }
        else if (!isYes && program.IsOn) { if (program.TurnOff(now.FormerLinkProgram)) now = now with { FormerLinkProgram = "" }; else isDone = false; }
        app.Preferences = now;
        if (!isDone) app.Tell(app.Texts["Links_Refused"]);
        return isDone;
    }
}

/// <summary>
/// Between two Wired of the same user: the one Windows starts for an address gives it to the one that is there. Only one
/// address goes through, and only between programs of this user.
/// </summary>
public sealed class LinkDoor(string name) : IDisposable
{
    private readonly CancellationTokenSource over = new();

    /// <summary>False when another one listens already.</summary>
    /// <param name="heard">On another thread.</param>
    /// <param name="isAddress">False when the visit itself is what matters: nothing of what is said is then given.</param>
    public bool Listen(Action<string> heard, bool isAddress = true)
    {
        if (Open() is not { } first) return false;
        _ = Task.Run(() => Serve(first, heard, isAddress));
        return true;
    }

    private NamedPipeServerStream? Open()
    {
        try { return new(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    private async Task Serve(NamedPipeServerStream? pipe, Action<string> heard, bool isAddress)
    {
        var end = over.Token;
        // Another one for each visitor: one who left before being let in leaves the pipe of no use.
        for (; pipe is not null; pipe = end.IsCancellationRequested ? null : Open())
        {
            using var mine = pipe;
            try
            {
                await mine.WaitForConnectionAsync(end).ConfigureAwait(false);
                // Someone who comes and says nothing must not hold the door.
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(end);
                limit.CancelAfter(TimeSpan.FromSeconds(3));
                var (buffer, count) = (new byte[WiredLink.Longest * 4 + 1], 0);
                while (count < buffer.Length && await mine.ReadAsync(buffer.AsMemory(count), limit.Token).ConfigureAwait(false) is > 0 and var read) count += read;
                if (!isAddress) heard("");
                else if (count < buffer.Length && Encoding.UTF8.GetString(buffer, 0, count) is var address && LinkProgram.IsKnown(address)) heard(address);
            }
            catch (Exception error) when (error is IOException or OperationCanceledException) { }
        }
    }

    /// <summary>True when the one that is there took it.</summary>
    /// <param name="found">Given the pipe once it is open, before the address: the program may let the other come in front.</param>
    public bool Give(string address, Action<NamedPipeClientStream>? found = null)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(2_000);
            found?.Invoke(pipe);
            pipe.Write(Encoding.UTF8.GetBytes(address));
            // Gone before it is read, it would be lost.
            if (OperatingSystem.IsWindows()) pipe.WaitForPipeDrain();
            return true;
        }
        catch (Exception error) when (error is IOException or TimeoutException or UnauthorizedAccessException) { return false; }
    }

    public void Dispose() { over.Cancel(); over.Dispose(); }
}

/// <summary>Whether another Wired of the same session is there already. Given back by Windows when the program ends, however it ends.</summary>
public sealed class SinglePresence : IDisposable
{
    private readonly Mutex? sign;
    public bool IsFirst { get; }

    public SinglePresence(string name)
    {
        try { sign = new(initiallyOwned: false, $@"Local\{name.Replace('\\', '.')}", out var isFirst); IsFirst = isFirst; }
        // Held by a program of another kind, or of other rights: this one starts all the same.
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException) { IsFirst = true; }
    }

    public void Dispose() => sign?.Dispose();
}
