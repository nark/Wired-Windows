using System.Collections.ObjectModel;

namespace Wired.ViewModels;

/// <summary>A directory where the server makes itself known, in fields. The server keeps it as one address: wired://login:password@host:port/category.</summary>
public sealed class RegistrationDraft : Observable
{
    private readonly string told;
    private bool isTouched;
    private string host = "", port = "", login = "", password = "", category = "";

    public RegistrationDraft(string told)
    {
        this.told = told;
        var rest = told.Trim();
        if (rest.IndexOf("://", StringComparison.Ordinal) is >= 0 and var scheme) rest = rest[(scheme + 3)..];
        if (rest.IndexOf('/', StringComparison.Ordinal) is >= 0 and var slash) (category, rest) = (Uri.UnescapeDataString(rest[(slash + 1)..].Trim('/')), rest[..slash]);
        if (rest.LastIndexOf('@') is >= 0 and var at)
        {
            var who = rest[..at].Split(':', 2);
            (login, password, rest) = (Uri.UnescapeDataString(who[0]), who.Length > 1 ? Uri.UnescapeDataString(who[1]) : "", rest[(at + 1)..]);
        }
        if (rest.LastIndexOf(':') is >= 0 and var colon) (port, rest) = (rest[(colon + 1)..], rest[..colon]);
        host = rest;
        HasPassword = password.Length > 0;
    }

    private void Put(ref string field, string value, string name)
    {
        if (!Set(ref field, value, name)) return;
        isTouched = true;
        foreach (var told in new[] { nameof(ProblemKey), nameof(Address) }) Changed(told);
    }

    public string Host { get => host; set => Put(ref host, value, nameof(Host)); }
    public string Port { get => port; set => Put(ref port, value, nameof(Port)); }
    public string Login { get => login; set => Put(ref login, value, nameof(Login)); }
    /// <summary>Written only: the one the server has is not shown again.</summary>
    public string Password { set => Put(ref password, value, nameof(Password)); }
    public bool HasPassword { get; }
    public string Category { get => category; set => Put(ref category, value, nameof(Category)); }

    private (string Host, uint Port)? Place => ServerDraft.Parse(port.Trim().Length > 0 ? $"{host.Trim()}:{port.Trim()}" : host.Trim());
    /// <summary>One left empty is not a mistake: it is not saved.</summary>
    internal bool IsEmpty => new[] { host, port, login, password, category }.All(part => part.Trim().Length == 0);
    /// <summary>The key of a text, or null.</summary>
    public string? ProblemKey => IsEmpty || !isTouched && told.Length > 0 || Place is not null ? null : ServerDraft.Parse(host) is null ? "Draft_InvalidAddress" : "Settings_TrackerPort";

    private string Written(string secret)
    {
        if (Place is not { } place) return "";
        var who = login.Trim().Length == 0 && password.Length == 0 ? "" : $"{Uri.EscapeDataString(login.Trim().Length > 0 ? login.Trim() : "guest")}{(password.Length > 0 ? ":" + secret : "")}@";
        return $"wired://{who}{place.Host}{(place.Port == ServerDraft.DefaultPort ? "" : $":{place.Port}")}/{string.Join('/', category.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Uri.EscapeDataString))}";
    }

    /// <summary>As the server will use it, without the password.</summary>
    public string Address => Written("•••");
    /// <summary>One that was not touched goes back as it came.</summary>
    internal string Saved => isTouched ? Written(Uri.EscapeDataString(password)) : told;
}

/// <summary>Those of a server, being changed.</summary>
public sealed class RegistrationList : ObservableCollection<RegistrationDraft>
{
    internal RegistrationList(IEnumerable<string> told) { foreach (var one in told) Add(new(one)); }
    public void AddOne(string address = "") => Add(new(address));
    internal IReadOnlyList<string> Saved => [.. this.Where(one => !one.IsEmpty).Select(one => one.Saved)];
    internal string? ProblemKey => this.Select(one => one.ProblemKey).FirstOrDefault(problem => problem is not null);
}
