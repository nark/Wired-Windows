using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Wired.ViewModels;

namespace Wired.Desktop;

/// <summary>What the installer and the updates need of this program. The names are those of Installer\Wired.iss.</summary>
internal static class Installed
{
    /// <summary>The trial of the updates has a name of its own everywhere: it neither replaces a real Wired nor opens its data.</summary>
#if UPDATE_TRIAL
    public const string Folder = "Wired Trial", Id = "fr.read-write.Wired.Trial";
#else
    public const string Folder = "Wired", Id = "fr.read-write.Wired";
#endif
    public static bool IsTrial => Folder != "Wired";
    private const string Place = $@"Software\Read-Write\{Folder}";
    /// <summary>The program that Windows starts at the end of the uninstallation, before the files go.</summary>
    public const string Leaving = "--leaving";
    /// <summary>The installer has put the former version back.</summary>
    public const string NotUpdated = "--not-updated";

    /// <summary>
    /// The folder the installer wrote down, and this one: a copy of it, or a zip extracted elsewhere, is not installed, even
    /// on a computer where another Wired is.
    /// </summary>
    public static bool IsHere { get; } = Look();

    private static bool Look()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Place);
            return key?.GetValue("InstalledIn") is string { Length: > 3 } folder && File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"))
                && string.Equals(Path.GetFullPath(folder).TrimEnd('\\'), Path.GetFullPath(AppContext.BaseDirectory).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is System.Security.SecurityException or UnauthorizedAccessException or IOException or ArgumentException or NotSupportedException) { return false; }
    }

    /// <summary>One name for Windows, wherever Wired runs from: the same notifications, the same button of the taskbar.</summary>
    public static void TakeName() { _ = SetCurrentProcessExplicitAppUserModelID(Id); if (!IsTrial) ForgetFormerNames(); }

    private const string Names = @"Software\Classes\AppUserModelId";

    private static void Forget(RegistryKey all, string name)
    {
        string? server;
        using (var key = all.OpenSubKey(name)) server = key?.GetValue("CustomActivator") as string;
        all.DeleteSubKeyTree(name, throwOnMissingSubKey: false);
        if (Guid.TryParse(server, out _)) Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\CLSID\{server}", throwOnMissingSubKey: false);
    }

    /// <summary>Until beta 28, Windows gave Wired a name of its own for each folder it ran from, and would go on showing them in its settings.</summary>
    private static void ForgetFormerNames()
    {
        try
        {
            using var all = Registry.CurrentUser.OpenSubKey(Names, writable: true);
            foreach (var place in all?.GetSubKeyNames().Where(name => name.EndsWith(".Wired.exe", StringComparison.OrdinalIgnoreCase)) ?? [])
            {
                string? name;
                using (var key = all!.OpenSubKey(place)) name = key?.GetValue("NotificationGUID") as string;
                if (Guid.TryParse(name, out _)) Forget(all, name);
                all.DeleteSubKeyTree(place, throwOnMissingSubKey: false);
            }
        }
        catch (Exception error) when (error is System.Security.SecurityException or UnauthorizedAccessException or IOException or ArgumentException) { }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string name);

    /// <summary>Gives back what Windows was told: the wired:// addresses and the notifications. The data stays.</summary>
    public static void Leave(string folder, LinkProgram? links)
    {
        var file = new PreferenceFile(Path.Combine(folder, "preferences.json"));
        var now = file.LoadPreferences();
        if (links is { IsOn: true } && links.TurnOff(now.FormerLinkProgram)) file.SavePreferences(now with { FormerLinkProgram = "", WereLinksAnswered = false });
#pragma warning disable CA1031 // Whatever Windows says, the uninstallation goes on.
        try { if (Microsoft.Windows.AppNotifications.AppNotificationManager.IsSupported()) Microsoft.Windows.AppNotifications.AppNotificationManager.Default.UnregisterAll(); } catch (Exception) { }
        // It leaves the name behind when no notification was ever shown.
        try { using var all = Registry.CurrentUser.OpenSubKey(Names, writable: true); if (all is not null) Forget(all, Id); } catch (Exception) { }
#pragma warning restore CA1031
    }
}

internal sealed class UpdateHost(Func<Task<bool>> mayClose, Action close) : IUpdateHost
{
    public bool IsInstalled => Installed.IsHere;
    public Task<bool> MayClose() => mayClose();
    public void Close() => close();
    public async void OpenPage(Uri page) => await Windows.System.Launcher.LaunchUriAsync(page);

    public bool Run(string installer)
    {
        try
        {
            // Not through the shell, which could open something else. The log stays beside the others.
            var start = new ProcessStartInfo(installer) { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() };
            foreach (var word in new[] { "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/CURRENTUSER", "/update=1", $"/LOG={Path.Combine(Trouble.Folder, "Update.log")}" }) start.ArgumentList.Add(word);
            using var started = Process.Start(start);
            return started is not null;
        }
        // An antivirus, or a rule of the computer, does not let it start.
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { Trouble.Step($"installer: {error.GetType().Name} {error.HResult:X}"); return false; }
    }
}
