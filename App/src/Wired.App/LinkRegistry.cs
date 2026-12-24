using System.Runtime.InteropServices;
using Microsoft.Win32;
using Wired.ViewModels;

namespace Wired.Desktop;

/// <summary>In the part of the registry that belongs to this user: no right of an administrator, and nothing for the others.</summary>
internal sealed partial class LinkRegistry(string scheme = "wired") : ILinkRegistry
{
    private const string Title = "URL:Wired", Mark = "URL Protocol", Drawing = @"\DefaultIcon";
    private static readonly string[] Way = [@"\shell\open\command", @"\shell\open", @"\shell", ""];
    private string Place => $@"Software\Classes\{scheme}";

    public string? Command => Read(Registry.CurrentUser, $@"{Place}{Way[0]}");
    /// <summary>With what was put there for everyone on this computer.</summary>
    public string? Effective => Read(Registry.ClassesRoot, $@"{scheme}{Way[0]}");

    private static string? Read(RegistryKey root, string place)
    {
        try { using var key = root.OpenSubKey(place); return key?.GetValue(null) as string is { Length: > 0 } command ? command : null; }
        catch (Exception error) when (error is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }

    public bool Set(string? command)
    {
        try
        {
            if (command is null) TakeAway();
            else
            {
                using var root = Registry.CurrentUser.CreateSubKey(Place);
                // What another program wrote of itself stays, to be found again whole.
                if (root.GetValue(null) is null) root.SetValue(null, Title);
                if (root.GetValue(Mark) is null) root.SetValue(Mark, "");
                using var key = Registry.CurrentUser.CreateSubKey(Place + Way[0]);
                key.SetValue(null, command);
                Draw(command.EndsWith("--open \"%1\"", StringComparison.Ordinal) && command.Split('"') is [_, var program, ..] && IsOurs($"\"{program}\",0") ? $"\"{program}\",0" : null);
            }
            Told();
            return true;
        }
        catch (Exception error) when (error is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return false; }
    }

    private static bool IsOurs(string icon) => icon.EndsWith("\\Wired.exe\",0", StringComparison.OrdinalIgnoreCase);

    /// <summary>The icon of the addresses. That of another program stays.</summary>
    private void Draw(string? icon)
    {
        using (var key = Registry.CurrentUser.OpenSubKey(Place + Drawing)) if (key?.GetValue(null) is string there && !IsOurs(there)) return;
        if (icon is null) { Registry.CurrentUser.DeleteSubKey(Place + Drawing, throwOnMissingSubKey: false); return; }
        using var mine = Registry.CurrentUser.CreateSubKey(Place + Drawing);
        mine.SetValue(null, icon);
    }

    /// <summary>Only what Wired wrote, then the keys that hold nothing any more.</summary>
    private void TakeAway()
    {
        Draw(null);
        using (var key = Registry.CurrentUser.OpenSubKey(Place + Way[0], writable: true)) key?.DeleteValue("", throwOnMissingValue: false);
        using (var root = Registry.CurrentUser.OpenSubKey(Place, writable: true))
        {
            if (root?.GetValue(null) as string == Title)
            {
                root.DeleteValue("", throwOnMissingValue: false);
                root.DeleteValue(Mark, throwOnMissingValue: false);
            }
        }
        foreach (var part in Way)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(Place + part)) if (key is null) continue; else if (key.SubKeyCount > 0 || key.ValueCount > 0) return;
            Registry.CurrentUser.DeleteSubKey(Place + part, throwOnMissingSubKey: false);
        }
    }

    /// <summary>The programs that remember what opens what look again.</summary>
    private static void Told() => SHChangeNotify(0x08000000, 0, 0, 0);
    [LibraryImport("shell32.dll")] private static partial void SHChangeNotify(int what, uint how, nint first, nint second);
}
