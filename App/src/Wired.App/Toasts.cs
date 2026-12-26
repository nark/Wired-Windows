using System.Security.Cryptography;
using System.Text;
using Microsoft.UI.Dispatching;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using Wired.ViewModels;

namespace Wired.Desktop;

/// <summary>Shows the notices as notifications of Windows, which decides with the user whether they come up at all.</summary>
internal sealed class Toasts : IDisposable
{
    private const string Group = "wired";
    private readonly DispatcherQueue queue = DispatcherQueue.GetForCurrentThread();
    private readonly bool isDemonstration;
    private AppNotificationManager? manager;

    public Toasts(AppModel model, bool isDemonstration)
    {
        this.isDemonstration = isDemonstration;
        Try(() =>
        {
            // Not for a program started as administrator, among others.
            if (!AppNotificationManager.IsSupported()) return;
            var found = AppNotificationManager.Default;
            // Before Register, or a click would start a second Wired.
            found.NotificationInvoked += (_, clicked) =>
            {
                if (!clicked.Arguments.TryGetValue("open", out var key)) return;
                queue.Later(() =>
                {
                    if (!model.Open(key)) Desk.ComeForward();
                }, "a notification that was clicked");
            };
            // With the name and the drawing: Windows would otherwise look for them in the program, and keep what it found the first time.
            found.Register("Wired", new Uri(Path.Combine(AppContext.BaseDirectory, "Wired.png")));
            manager = found;
        });
        model.Notices.Raised += notice => Try(() => Show(notice));
        model.Notices.Withdrawn += key => Try(() => _ = manager?.RemoveByTagAndGroupAsync(Tag(key), Group));
    }

    private void Show(Notice notice)
    {
        if (manager is null) return;
        var builder = new AppNotificationBuilder().AddArgument("open", notice.Target).AddText(notice.Title);
        if (notice.Place.Length > 0) builder.AddText(notice.Place);
        builder.AddText(notice.Text);
        if (!notice.HasSound) builder.MuteAudio();
        var made = builder.BuildNotification();
        (made.Tag, made.Group, made.SuppressDisplay, made.ExpiresOnReboot) = (Tag(notice.Key), Group, notice.IsQuiet, true);
        manager.Show(made);
    }

    /// <summary>Windows takes 64 characters at most.</summary>
    private static string Tag(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..32];

    /// <summary>What was said does not stay on the screen of a program that is closed. The demonstration leaves nothing at all.</summary>
    public void Dispose() => Try(() =>
    {
        if (manager is null) return;
        _ = manager.RemoveAllAsync();
        if (isDemonstration) manager.UnregisterAll(); else manager.Unregister();
        manager = null;
    });

    private static void Try(Action action)
    {
#pragma warning disable CA1031 // A notification that does not show must not end the program. The numbers beside the servers say it too.
        try { action(); } catch (Exception error) { Trouble.Step($"notification: {error.GetType().Name}"); }
#pragma warning restore CA1031
    }
}
