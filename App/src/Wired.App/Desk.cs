using System.Diagnostics;
using Microsoft.UI;
using Microsoft.Windows.Storage.Pickers;
using Wired.ViewModels;

namespace Wired.Desktop;

/// <summary>What the small controls ask of the window and of Windows.</summary>
internal static class Desk
{
    /// <summary>The one in front: the windows of the system that choose a file belong to it.</summary>
    public static WindowId Window { get; set; }
    public static Microsoft.UI.Windowing.AppWindow? Main { get; set; }
    /// <summary>The window of servers the user was in last: another one opens beside it.</summary>
    public static Microsoft.UI.Windowing.AppWindow? Near { get; set; }
    public static ITexts Texts { get; set; } = new Texts();
    /// <summary>A wired:// address was clicked in Wired itself.</summary>
    public static event Action<Uri>? ServerAsked;
    /// <summary>A thread, a post, a file or a folder of a server, from a link in a message.</summary>
    public static event Action<string>? SharedAsked;

    public static async Task Follow(Uri link)
    {
        // What is shared on a server is shown in Wired, never handed to another program.
        if (link.Scheme == "wired3") SharedAsked?.Invoke(link.OriginalString);
        else if (link.Scheme == "wired") ServerAsked?.Invoke(link); else await Windows.System.Launcher.LaunchUriAsync(link);
    }

    public static void Copy(string text)
    {
        var copied = new Windows.ApplicationModel.DataTransfer.DataPackage();
        copied.SetText(text);
        Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(copied);
    }
    /// <summary>Something secret: it stays out of the history of the clipboard, and does not go to the other devices of the user.</summary>
    public static void CopySecret(string text)
    {
        var copied = new Windows.ApplicationModel.DataTransfer.DataPackage();
        copied.SetText(text);
        Windows.ApplicationModel.DataTransfer.Clipboard.SetContentWithOptions(copied, new() { IsAllowedInHistory = false, IsRoamable = false });
    }
    /// <summary>What was kept of a chat, day by day.</summary>
    public static event Action<ChatModel>? HistoryAsked;
    public static void ShowHistory(ChatModel chat) => HistoryAsked?.Invoke(chat);
    /// <summary>How wide the user made a list. Null: as it was made.</summary>
    public static Func<string, double?> WidthOf { get; set; } = _ => null;
    public static Action<string, double?> KeepWidth { get; set; } = (_, _) => { };
    /// <summary>The window of the transfers.</summary>
    public static event Action? TransfersAsked;
    public static void ShowTransfers() => TransfersAsked?.Invoke();
    /// <summary>The window of the directories, which may be behind.</summary>
    public static Action ShowTrackers { get; set; } = () => { };
    /// <summary>The window of what did not work.</summary>
    public static event Action? ErrorsAsked;
    public static void ShowErrors() => ErrorsAsked?.Invoke();
    /// <summary>Closes the main window, and the program with it, with the same questions.</summary>
    public static Action Quit { get; set; } = () => { };
    /// <summary>Shows a picture large.</summary>
    public static event Action<AttachmentModel>? PictureAsked;
    public static void Show(AttachmentModel picture) => PictureAsked?.Invoke(picture);
    public static event Action<WebPicture>? WebPictureAsked;
    public static void Show(WebPicture picture) => WebPictureAsked?.Invoke(picture);

    /// <summary>Where the user has told Windows to put what comes from the network.</summary>
    public static string UsualDownloads { get; } = Windows.Storage.UserDataPaths.GetDefault().Downloads;
    public static string? ChosenDownloads { get; set; }
    /// <summary>The folder of the settings, unless it is gone: a disk that was unplugged.</summary>
    public static string Downloads => ChosenDownloads is { } chosen && Directory.Exists(chosen) ? chosen : UsualDownloads;

    /// <summary>In the Explorer, chosen and not opened: what comes from the network is opened by the user, knowingly.</summary>
    public static void ShowInFolder(string path)
    {
        if (path.Contains('"', StringComparison.Ordinal)) return;
        // Moved or deleted since: the folder it was in.
        if (!Path.Exists(path)) { if (Path.GetDirectoryName(path) is { Length: > 0 } folder) OpenFolder(folder); return; }
        using var _ = Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false });
    }

    /// <summary>The panel of Search Everywhere, shown or put away.</summary>
    public static event Action? SearchAsked;
    public static void ShowSearch() => SearchAsked?.Invoke();

    /// <summary>The main window, whatever was over it.</summary>
    public static event Action? ForwardAsked;
    public static void ComeForward() => ForwardAsked?.Invoke();

    public static void OpenFolder(string path)
    {
        if (!Directory.Exists(path) || path.Contains('"', StringComparison.Ordinal)) return;
        using var _ = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = false });
    }

    public static string Version => Edition.Version;

    /// <summary>The icon of a window: its title, the taskbar, Alt+Tab. Windows does not take that of the program by itself.</summary>
    public static void Mark(Microsoft.UI.Windowing.AppWindow window)
    {
        if (Path.Combine(AppContext.BaseDirectory, "Wired.ico") is var icon && File.Exists(icon)) window.SetIcon(icon);
    }

    /// <summary>In the title bar that Wired draws.</summary>
    public static Microsoft.UI.Xaml.Controls.IconSource TitleIcon => new Microsoft.UI.Xaml.Controls.ImageIconSource { ImageSource = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new("ms-appx:///Wired.png")) { DecodePixelWidth = 32 } };

    /// <summary>Where to put a file, and under which name. Windows asks before one that is there is replaced.</summary>
    public static async Task<string?> PickNewFile(string name)
    {
        var ending = System.IO.Path.GetExtension(name);
        var picker = new FileSavePicker(Window) { SuggestedFileName = name, SuggestedStartLocation = PickerLocationId.Downloads };
        if (ending.Length > 1) picker.FileTypeChoices.Add(ending[1..].ToUpperInvariant(), [ending]); else picker.FileTypeChoices.Add("*", ["."]);
        return (await picker.PickSaveFileAsync())?.Path;
    }

    public static async Task<string?> PickFolder() => (await new FolderPicker(Window).PickSingleFolderAsync())?.Path;

    public static async Task<string?> PickPicture()
    {
        var picker = new FileOpenPicker(Window) { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
        foreach (var ending in new[] { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".heic", ".tif", ".tiff" }) picker.FileTypeFilter.Add(ending);
        return (await picker.PickSingleFileAsync())?.Path;
    }

    public static async Task<IReadOnlyList<string>> PickFiles()
    {
        var picker = new FileOpenPicker(Window);
        picker.FileTypeFilter.Add("*");
        return [.. (await picker.PickMultipleFilesAsync()).Select(file => file.Path)];
    }
}
