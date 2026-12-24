using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wired.ViewModels;

/// <summary>A server the user keeps. The password is elsewhere: see ISecretStore.</summary>
public sealed record SavedServer(Guid Id, string Name, string Host, uint Port, string Login, string Nick, string Status, bool ConnectsAtStart, bool Reconnects)
{
    [JsonIgnore] public string SecretName => $"server:{Id:N}";
}

public interface IServerStore
{
    IReadOnlyList<SavedServer> Load();
    void Save(IReadOnlyList<SavedServer> servers);
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(IReadOnlyList<SavedServer>))]
[JsonSerializable(typeof(List<SavedServer>))]
internal sealed partial class StoresJson : JsonSerializerContext;

public sealed class ServerFile(string path) : IServerStore
{
    public IReadOnlyList<SavedServer> Load()
    {
        if (!File.Exists(path)) return [];
        try
        {
            // What an earlier version did not write, or a later one names otherwise, must not be missed in the middle of a page.
            return [.. (JsonSerializer.Deserialize(File.ReadAllBytes(path), StoresJson.Default.ListSavedServer) ?? []).Where(server => server is { Host.Length: > 0 })
                .Select(server => server with { Name = server.Name ?? server.Host, Login = server.Login is { Length: > 0 } login ? login : "guest", Nick = server.Nick ?? "", Status = server.Status ?? "" })];
        }
        catch (JsonException)
        {
            // Put aside rather than lost: the next save would write over it.
            File.Move(path, $"{path}.damaged-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}");
            return [];
        }
    }

    public void Save(IReadOnlyList<SavedServer> servers)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".new";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(servers, StoresJson.Default.IReadOnlyListSavedServer));
        File.Move(temporary, path, overwrite: true);
    }
}

/// <summary>What the user types about a server, and what is wrong with it.</summary>
public sealed class ServerDraft : Observable
{
    private readonly Guid id;
    private string name = "", address = "", login = "", password = "", nick = "", status = "";
    private bool connectsAtStart, reconnects = true;

    public ServerDraft(SavedServer? server = null, string usualNick = "")
    {
        id = server?.Id ?? Guid.NewGuid();
        IsNew = server is null;
        UsualNick = usualNick;
        if (server is null) return;
        (name, login, nick, status, connectsAtStart, reconnects) = (server.Name, server.Login == "guest" ? "" : server.Login, server.Nick, server.Status, server.ConnectsAtStart, server.Reconnects);
        address = server.Port == DefaultPort ? server.Host : $"{server.Host}:{server.Port}";
    }

    public const uint DefaultPort = 4871;
    public bool IsNew { get; }
    public Guid Id => id;
    /// <summary>The one of the settings, used when this server has none of its own. Empty the first time.</summary>
    public string UsualNick { get; }
    public string Name { get => name; set => Set(ref name, value); }
    public string Address { get => address; set { if (Set(ref address, value)) { Changed(nameof(IsValid)); Changed(nameof(Problem)); } } }
    public string Login { get => login; set => Set(ref login, value); }
    /// <summary>Empty and untouched for a server already saved: the one kept stays.</summary>
    public string Password { get => password; set { IsPasswordTouched = true; Set(ref password, value); } }
    public bool IsPasswordTouched { get; private set; }
    public string Nick { get => nick; set => Set(ref nick, value); }
    public string Status { get => status; set => Set(ref status, value); }
    public bool ConnectsAtStart { get => connectsAtStart; set => Set(ref connectsAtStart, value); }
    public bool Reconnects { get => reconnects; set => Set(ref reconnects, value); }

    public bool IsValid => Parse(address) is not null;
    /// <summary>The key of a text, or null.</summary>
    public string? Problem => address.Trim().Length == 0 || IsValid ? null : "Draft_InvalidAddress";

    /// <summary>"example.org", "example.org:4872" or "wired://example.org/".</summary>
    public static (string Host, uint Port)? Parse(string text)
    {
        var rest = text.Trim();
        if (rest.StartsWith("wired://", StringComparison.OrdinalIgnoreCase)) rest = rest["wired://".Length..].TrimEnd('/');
        var port = DefaultPort;
        if (rest.LastIndexOf(':') is >= 0 and var colon)
        {
            if (!uint.TryParse(rest[(colon + 1)..], System.Globalization.NumberStyles.None, null, out port) || port is 0 or > 65_535) return null;
            rest = rest[..colon];
        }
        var isHost = rest.Length is > 0 and <= 253 && rest.All(letter => char.IsLetterOrDigit(letter) || letter is '.' or '-' or '_');
#pragma warning disable CA1308 // The names of hosts are written so.
        return isHost ? (rest.ToLowerInvariant(), port) : null;
#pragma warning restore CA1308
    }

    public SavedServer? Server => Parse(address) is not { } found ? null
        : new(id, name.Trim().Length > 0 ? name.Trim() : found.Host, found.Host, found.Port, login.Trim().Length > 0 ? login.Trim() : "guest", nick.Trim(), status.Trim(), connectsAtStart, reconnects);
}
