using System.Reflection;

namespace Wired.ViewModels;

/// <summary>
/// Which Wired this is, from what Directory.Build.props writes in the program: "3.0-beta.28+55.1a2b3c4", for the version,
/// the build number (0 until it is known) and the commit.
/// </summary>
/// <param name="Version">As it is told to servers: "3.0-beta.28".</param>
public sealed record ReleaseName(string Version, string Build, string Commit)
{
    public static ReleaseName Of(Assembly assembly) => Read(assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "");

    public static ReleaseName Read(string written)
    {
        var (version, rest) = Cut(written, '+');
        var (build, commit) = Cut(rest, '.');
        return new(version.Length > 0 ? version : "?", build.Length > 0 ? build : "0", commit);
    }

    /// <summary>For people: "3.0 beta 28".</summary>
    public string Shown => Version.Replace("-beta.", " beta ", StringComparison.Ordinal);

    /// <summary>With what tells two builds apart: "3.0 beta 28 (55, 1a2b3c4)".</summary>
    public string Whole => string.Join(", ", new[] { Build == "0" ? "" : Build, Commit }.Where(part => part.Length > 0)) is { Length: > 0 } detail ? $"{Shown} ({detail})" : Shown;

    private static (string Before, string After) Cut(string text, char sign) => text.IndexOf(sign, StringComparison.Ordinal) is >= 0 and var at ? (text[..at], text[(at + 1)..]) : (text, "");
}
