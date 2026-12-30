using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Wired.ViewModels;

/// <summary>
/// A link to something on a Wired server, as people share it in a chat or a private message: a thread of the boards, a post in it,
/// a file or a folder. The rule is that of every Wired client: WiredLink of WiredSwift, case by case in the tests (links.json).
/// <list type="bullet">
/// <item>A thread: <c>wired3:///?board=Restoration&amp;thread=&lt;UUID&gt;&amp;post=&lt;UUID&gt;</c>, the post being optional.</item>
/// <item>A file or a folder: <c>wired3:///Archives/a.pdf</c>.</item>
/// <item>Without a server it is on the server where it was said. With one, it can be shared outside Wired.</item>
/// </list>
/// Nothing of the thing itself travels with it: each reader asks the server, with their own rights.
/// </summary>
/// <param name="Server">"host" or "host:port"; null for the server the link was said on.</param>
/// <param name="Board">Without a slash at the start: "Old Macs/Classic".</param>
/// <param name="Thread">Null for a file or a folder.</param>
public sealed partial record SharedLink(string? Server, string? Board, string? Thread, string? Post, string? Path)
{
    public const int Longest = 4_096;
    private const string Dash = "—";

    public bool IsThread => Thread is not null;

    public static SharedLink ToThread(string? board, string thread, string? post, string? server = null) =>
        new(Clean(server), Clean(board?.Trim('/')), thread.ToUpperInvariant(), post?.ToUpperInvariant(), null);

    public static SharedLink ToFile(string path, string? server = null) => new(Clean(server), null, null, null, path.StartsWith('/') ? path : "/" + path);

    private static string? Clean(string? text) => text?.Trim() is { Length: > 0 } kept ? kept : null;

    /// <summary>The same link without its server: as it is said on that server.</summary>
    public SharedLink OnItsServer => this with { Server = null };

    /// <summary>The link, ready to be said.</summary>
    public override string ToString()
    {
        var start = "wired3://" + Server;
        if (Thread is null) return start + Encoded(Path ?? "/");
        var query = new List<string>();
        if (Board is not null) query.Add("board=" + Encoded(Board));
        query.Add("thread=" + Thread);
        if (Post is not null) query.Add("post=" + Post);
        return start + "/?" + string.Join('&', query);
    }

    /// <summary>Null for what is not such a link, or one that carries an account.</summary>
    public static SharedLink? Parse(string text)
    {
        text = text.Trim();
        if (text.Length is 0 or > Longest || text.IndexOf(':', StringComparison.Ordinal) is not (> 0 and var colon)) return null;
        var scheme = text[..colon].ToLowerInvariant();
        if (scheme is not ("wired3" or "wired")) return null;
        var rest = text[(colon + 1)..];
        // What an address may not hold as it is.
        if (rest.Any(letter => char.IsWhiteSpace(letter) || char.IsControl(letter)) || !IsEscapedWell(rest)) return null;
        if (rest.IndexOf('#', StringComparison.Ordinal) is >= 0 and var hash) rest = rest[..hash];
        var authority = "";
        if (rest.StartsWith("//", StringComparison.Ordinal))
        {
            var end = rest.IndexOfAny(['/', '?'], 2);
            (authority, rest) = end < 0 ? (rest[2..], "") : (rest[2..end], rest[end..]);
        }
        if (authority.Contains('@', StringComparison.Ordinal)) return null;
        if (Place(authority) is not { } server) return null;
        var (path, query) = rest.IndexOf('?', StringComparison.Ordinal) is >= 0 and var mark ? (rest[..mark], rest[(mark + 1)..]) : (rest, "");

        if (Value(query, "thread") is { } thread)
        {
            if (!IsIdentifier(thread)) return null;
            var post = Value(query, "post");
            if (post is not null && !IsIdentifier(post)) return null;
            var board = Value(query, "board")?.Trim('/') is { Length: > 0 } named ? named : null;
            return new(server.Length > 0 ? server : null, board, thread.ToUpperInvariant(), post?.ToUpperInvariant(), null);
        }
        if (Decoded(path) is not { } plain) return null;
        plain = plain.Trim();
        if (!plain.StartsWith('/')) plain = "/" + plain;
        if (plain == "/" || plain.Any(letter => char.GetUnicodeCategory(letter) is UnicodeCategory.Control or UnicodeCategory.Format)) return null;
        return new(server.Length > 0 ? server : null, null, null, null, plain);
    }

    /// <summary>"host" or "host:port"; empty for none; null when it is not written as it should be.</summary>
    private static string? Place(string authority)
    {
        if (authority.Length == 0) return "";
        var (host, port) = (authority, "");
        if (authority.StartsWith('['))
        {
            if (authority.IndexOf(']', StringComparison.Ordinal) is not (> 0 and var close)) return null;
            (host, port) = (authority[..(close + 1)], authority[(close + 1)..]);
            if (port.Length > 0 && !port.StartsWith(':')) return null;
            port = port.TrimStart(':');
        }
        else if (authority.LastIndexOf(':') is >= 0 and var colon) (host, port) = (authority[..colon], authority[(colon + 1)..]);
        if (port.Length > 0 && (!port.All(char.IsAsciiDigit) || port.Length > 5)) return null;
        if (host.Length == 0) return port.Length > 0 ? null : "";
        return port.Length > 0 ? $"{host}:{int.Parse(port, CultureInfo.InvariantCulture)}" : host;
    }

    private static bool IsEscapedWell(string text)
    {
        for (var at = text.IndexOf('%', StringComparison.Ordinal); at >= 0; at = text.IndexOf('%', at + 1))
            if (at + 2 >= text.Length || !char.IsAsciiHexDigit(text[at + 1]) || !char.IsAsciiHexDigit(text[at + 2])) return false;
        return true;
    }

    /// <summary>Null when the bytes are not those of a text.</summary>
    private static string? Decoded(string text)
    {
        if (!text.Contains('%', StringComparison.Ordinal)) return text;
        var bytes = new List<byte>();
        for (var at = 0; at < text.Length;)
        {
            if (text[at] == '%') { bytes.Add(byte.Parse(text.AsSpan(at + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)); at += 3; continue; }
            var end = text.IndexOf('%', at);
            if (end < 0) end = text.Length;
            bytes.AddRange(Encoding.UTF8.GetBytes(text[at..end]));
            at = end;
        }
        try { return new UTF8Encoding(false, true).GetString([.. bytes]); }
        catch (DecoderFallbackException) { return null; }
    }

    private static string? Value(string query, string name)
    {
        foreach (var item in query.Split('&'))
        {
            var equal = item.IndexOf('=', StringComparison.Ordinal);
            var key = Decoded(equal < 0 ? item : item[..equal]);
            if (key is null || !key.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            return equal < 0 ? null : Decoded(item[(equal + 1)..])?.Trim() is { Length: > 0 } value ? value : null;
        }
        return null;
    }

    private static bool IsIdentifier(string value) => Guid.TryParseExact(value, "D", out _);

    private static string Encoded(string value)
    {
        var made = new StringBuilder();
        foreach (var part in Encoding.UTF8.GetBytes(value))
        {
            var letter = (char)part;
            if (char.IsAsciiLetterOrDigit(letter) || letter is '-' or '.' or '_' or '~' or '/') made.Append(letter);
            else made.Append(CultureInfo.InvariantCulture, $"%{part:X2}");
        }
        return made.ToString();
    }

    // In a message

    /// <summary>The line said in a chat to talk about something: its title, a dash and the link. Older clients show it as it is.</summary>
    public static string Line(string? title, SharedLink link)
    {
        var plain = TrimSpaces(string.Join(' ', (title ?? "").Split(['\n', '\r', '\u0085', '\u2028', '\u2029', '\v', '\f'])));
        return plain.Length == 0 ? link.ToString() : $"{plain} {Dash} {link}";
    }

    /// <summary>
    /// A message cut into its text and what it shares, in order. A shared thing is a line that is only a link, or a title, a dash
    /// and a link. A link inside a sentence stays text.
    /// </summary>
    public static IReadOnlyList<SharedPiece> Pieces(string message)
    {
        if (!message.Contains("wired", StringComparison.Ordinal)) return [new(message, null, null)];
        var pieces = new List<SharedPiece>();
        var text = new List<string>();
        void Flush()
        {
            var joined = string.Join('\n', text).Trim('\n', '\r', '\u0085', '\u2028', '\u2029', '\v', '\f');
            if (TrimSpaces(joined).Length > 0) pieces.Add(new(joined, null, null));
            text.Clear();
        }
        foreach (var line in message.Split('\n'))
        {
            if (SharedLine(line) is { } shared) { Flush(); pieces.Add(shared); }
            else text.Add(line);
        }
        Flush();
        return pieces.Count == 0 ? [new(message, null, null)] : pieces;
    }

    private static SharedPiece? SharedLine(string line)
    {
        line = TrimSpaces(line);
        // The link is the whole line, or what follows the last dash: a link has no space, while a title may hold "wired" anywhere.
        var split = line.LastIndexOf($" {Dash} ", StringComparison.Ordinal);
        var address = split < 0 ? line : line[(split + 3)..];
        if (address.Any(char.IsWhiteSpace) || Parse(address) is not { } link) return null;
        if (split < 0) return new(null, null, link);
        var title = TrimSpaces(line[..split]);
        return new(null, title.Length > 0 ? title : null, link);
    }

    private static string TrimSpaces(string text)
    {
        static bool IsSpace(char letter) => letter == '\t' || char.GetUnicodeCategory(letter) == UnicodeCategory.SpaceSeparator;
        var (start, end) = (0, text.Length);
        while (start < end && IsSpace(text[start])) start++;
        while (end > start && IsSpace(text[end - 1])) end--;
        return text[start..end];
    }

    /// <summary>The message cut into its words and what it shares on the server it was said on; null when it shares nothing.</summary>
    public static IReadOnlyList<SharedPiece>? SharedIn(string message)
    {
        if (!message.Contains("wired", StringComparison.OrdinalIgnoreCase)) return null;
        // A link to another server stays as it was said.
        var pieces = Pieces(message).Select(piece => piece.Link is { Server: not null } elsewhere ? new SharedPiece(Line(piece.Title, elsewhere), null, null) : piece).ToList();
        return pieces.Any(piece => piece.Link is not null) ? pieces : null;
    }

    /// <summary>The message as a list or a notification shows it: what it shares by its title, not its address.</summary>
    public static string ByTitle(string message, ITexts texts) => SharedIn(message) is not { } pieces ? message
        : string.Join(' ', pieces.Select(piece => piece.Link is not { } link ? piece.Text : piece.Title ?? (link.Path is { } path ? NameOf(path) : texts["Card_Thread"])));

    internal static string NameOf(string path) => path.TrimEnd('/') is { Length: > 0 } kept ? kept[(kept.LastIndexOf('/') + 1)..] : path;

    [GeneratedRegex(@"\[([^\]]+)\]\(attachment://[^)]*\)", RegexOptions.None, 100)] private static partial Regex Attached();

    /// <summary>The start of a post, in plain words, for a card.</summary>
    public static string Excerpt(string text, int limit = 180)
    {
        try { text = Attached().Replace(text, "$1"); } catch (RegexMatchTimeoutException) { }
        text = string.Join(' ', text.Split(['\n', '\r', '\u0085', '\u2028', '\u2029', '\v', '\f']).Select(TrimSpaces).Where(line => line.Length > 0 && !line.StartsWith('>')));
        foreach (var mark in new[] { "**", "__", "~~", "`" }) text = text.Replace(mark, "", StringComparison.Ordinal);
        var letters = new StringInfo(text);
        return letters.LengthInTextElements <= limit ? text : TrimSpaces(letters.SubstringByTextElements(0, limit)) + "…";
    }
}

/// <summary>A piece of a message: its words, or something it shares.</summary>
public sealed record SharedPiece(string? Text, string? Title, SharedLink? Link);

public enum SharedKind { Thread, Post, File, Folder }

/// <summary>What the user asked to talk about in a chat.</summary>
/// <param name="Link">Without its server.</param>
/// <param name="Author">Who wrote it: the first one asked to a new private chat, or written to.</param>
public sealed record SharedItem(SharedKind Kind, string Title, SharedLink Link, string? Author = null)
{
    /// <summary>The line said in the chat.</summary>
    public string Line => SharedLink.Line(Title, Link);

    public static SharedItem Of(ThreadModel thread) => new(SharedKind.Thread, thread.Summary.Subject, SharedLink.ToThread(thread.Summary.Board, thread.Id, null), thread.IsFromAfar ? null : thread.Nick);

    /// <summary>The first post is the thread.</summary>
    public static SharedItem Of(PostModel post) => post.HasSubject ? Of(post.Thread)
        : new(SharedKind.Post, post.Thread.Summary.Subject, SharedLink.ToThread(post.Thread.Summary.Board, post.Thread.Id, post.Id), post.IsFromAfar ? null : post.Nick);

    public static SharedItem Of(FileModel file) => new(file.IsFolder ? SharedKind.Folder : SharedKind.File, file.Name, SharedLink.ToFile(file.Path));
}
