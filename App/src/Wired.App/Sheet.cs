using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Wired.Desktop;

/// <summary>What a window of its own shows.</summary>
internal interface ISheet
{
    string Title { get; }
    /// <summary>Something would be lost by closing now.</summary>
    bool HasChanges { get; }
    /// <summary>It is done, or given up.</summary>
    event Action? Done;
    /// <summary>The window is gone.</summary>
    void Gone();
    /// <summary>Escape is for it now, rather than for closing the window: a shortcut being typed.</summary>
    bool KeepsEscape => false;
}

/// <summary>
/// A window for what does not fit in a dialog: an account, the settings, a text to write. It can be resized, put beside
/// the main one, and it asks before it loses what was written. One for each thing: asked for again, it comes in front.
/// </summary>
internal sealed partial class Sheet : Window
{
    private static readonly Dictionary<string, Sheet> Open = [];
    private readonly ISheet sheet;
    private readonly Grid root;
    private bool isAsking;

    public static void Show<T>(string key, int width, int height, Func<T> make) where T : UserControl, ISheet
    {
        if (!Open.TryGetValue(key, out var there))
        {
            Trouble.Step($"window {key.Split(':')[0]}");
            var content = make();
            there = Open[key] = new(key, content, content, width, height);
        }
        if (there.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        there.Activate();
    }

    /// <summary>For the pictures of the screens.</summary>
    internal static UIElement? Shown(string key) => Open.GetValueOrDefault(key)?.root;
    internal static Window? WindowOf(string key) => Open.GetValueOrDefault(key);
    internal static T? Find<T>(string key) where T : class => Open.GetValueOrDefault(key)?.sheet as T;

    /// <summary>The main window closes. False when one of them holds something that is not saved: it comes in front.</summary>
    public static bool MayCloseAll()
    {
        if (Open.Values.FirstOrDefault(there => there.sheet.HasChanges) is not { } first) return true;
        first.Activate();
        first.Leave();
        return false;
    }

    public static void CloseAll() { foreach (var there in Open.Values.ToList()) there.Close(); }

    private Sheet(string key, UserControl content, ISheet sheet, int width, int height)
    {
        this.sheet = sheet;
        Title = sheet.Title;
        SystemBackdrop = new MicaBackdrop();
        ExtendsContentIntoTitleBar = true;
        var bar = new TitleBar { Title = sheet.Title, IconSource = Desk.TitleIcon };
        root = new Grid { RowDefinitions = { new() { Height = GridLength.Auto }, new() } };
        Grid.SetRow(content, 1);
        root.Children.Add(bar);
        root.Children.Add(content);
        Content = root;
        SetTitleBar(bar);
        Desk.Mark(AppWindow);

        var escape = new KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
        escape.Invoked += (_, e) => { if (sheet.KeepsEscape) return; e.Handled = true; Leave(); };
        root.KeyboardAccelerators.Add(escape);
        // The key is not worth a bubble over the whole window.
        root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;

        sheet.Done += Close;
        Activated += (_, change) => { if (change.WindowActivationState != WindowActivationState.Deactivated) Desk.Window = AppWindow.Id; };
        AppWindow.Closing += (_, closing) => { if (!sheet.HasChanges) return; closing.Cancel = true; Leave(); };
        Closed += (_, _) => { Open.Remove(key); if (Desk.Near is { } near) Desk.Window = near.Id; OneDialog.Gone(this); sheet.Gone(); };
        Place(width, height);
    }

    private async void Leave()
    {
        if (isAsking) return;
        if (!sheet.HasChanges) { Close(); return; }
        isAsking = true;
        try
        {
            var question = new Views.ConfirmDialog(Desk.Texts["Sheet_LeaveTitle"], Desk.Texts["Sheet_LeaveText"], Desk.Texts["Sheet_LeaveButton"]);
            if (await OneDialog.Ask(this, question, root, () => Hands.ComeForward(this)) == ContentDialogResult.Primary) Close();
        }
        finally { isAsking = false; }
    }

    /// <summary>In the middle of the main window, and never larger than the screen. The sizes are in points.</summary>
    private void Place(int width, int height)
    {
        var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        if (scale <= 0) scale = 1;
        var near = Desk.Near ?? AppWindow;
        var area = DisplayArea.GetFromWindowId(near.Id, DisplayAreaFallback.Nearest).WorkArea;
        var (wide, high) = (Math.Min((int)(width * scale), area.Width), Math.Min((int)(height * scale), area.Height));
        var (x, y) = (near.Position.X + (near.Size.Width - wide) / 2, near.Position.Y + (near.Size.Height - high) / 2);
        AppWindow.MoveAndResize(new(Math.Clamp(x, area.X, area.X + area.Width - wide), Math.Clamp(y, area.Y, area.Y + area.Height - high), wide, high));
        if (AppWindow.Presenter is OverlappedPresenter presenter) (presenter.PreferredMinimumWidth, presenter.PreferredMinimumHeight) = ((int)(360 * scale), (int)(320 * scale));
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);
}
