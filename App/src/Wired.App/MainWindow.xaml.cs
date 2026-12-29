using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Windows.System.Power;
using Windows.Networking.Connectivity;
using Wired.Desktop.Views;
using Wired.ViewModels;

namespace Wired.Desktop;

public sealed partial class MainWindow : Window
{
    private readonly ITexts texts;
    /// <summary>The words of Windows on what is missing, for someone who could help.</summary>
    private string? detail;
    internal void Explain(string words) { detail = words; Bindings.Update(); }

    internal AppModel Model { get; }

    internal MainWindow(AppModel model, ITexts texts, bool isDemonstration)
    {
        (Model, this.texts) = (model, texts);
        InitializeComponent();
        Title = texts["AppName"];
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(Bar);
        Desk.Mark(AppWindow);
        Bar.IconSource = Desk.TitleIcon;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Standard;
        if (AppWindow.Presenter is OverlappedPresenter presenter) (presenter.PreferredMinimumWidth, presenter.PreferredMinimumHeight) = (520, 420);
        Problem.Visibility = Visibility.Collapsed;
        if (isDemonstration) Bar.Subtitle = texts["App_Demonstration"];
#if UPDATE_TRIAL
        (Title, Bar.Subtitle) = (Installed.Folder, Edition.Version);
#endif
        Desk.Texts = texts;
        Desk.ChosenDownloads = model.Preferences.DownloadFolder;
        (Desk.Window, Desk.Main, Desk.Near) = (AppWindow.Id, AppWindow, AppWindow);
        Hands = new(model, this, () => Desktop.Hands.ComeForward(this), Root, Problem, Shown, LookAtTransfers);
        Openings = new(model, Hands, Root, App.Links is { } links ? new(model, links) : null);
        Menus = new(model, Hands, Shown, this, Root, MenuStrip, Close, Move);
        // Search Everywhere shows what it found in the window of its server.
        var searching = new SearchActions(model)
        {
            ChatAbout = (server, item) => Openings.Of(server).ChatAbout(server, item),
            History = Hands.ShowHistory,
            DownloadFolder = () => Desk.Downloads,
        };
        Desk.SearchAsked += () => QuickSearchWindow.Toggle(model, searching);
        SystemShortcut.Start(model, WinRT.Interop.WindowNative.GetWindowHandle(this), () => QuickSearchWindow.Toggle(model, searching));
        Desk.Quit = Close;
        Desk.ServerAsked += link => model.Follow(link.OriginalString);
        Desk.SharedAsked += address => model.FollowShared(address);
        Desk.ErrorsAsked += Hands.ShowErrors;
        Desk.ShowTrackers = FindServers;
        Desk.TransfersAsked += Hands.ShowTransfers;
        Desk.ForwardAsked += Hands.ComeForward;
        Desk.PictureAsked += picture => Sheet.Show($"picture:{picture.GetHashCode()}", 1000, 760, () => new PictureView(picture));
        Desk.WebPictureAsked += picture => Sheet.Show($"web:{picture.Address}", 1000, 760, () => new PictureView(picture));
        Desk.HistoryAsked += chat => Openings.Of(model.Current).ShowHistory(chat);
        // From a notification, the window in front may not be this one: a window of their own then.
        model.TransfersAsked += () => { if (model.IsActive) LookAtTransfers(); else Hands.ShowTransfers(); };
        Places.Put(AppWindow, model.Preferences.Window);
        AppWindow.Closing += async (_, closing) =>
        {
            Openings.KeepPlaces();
            model.Leaving(Places.Of(AppWindow, model.Preferences.Window));
            // Something written in another window, and not saved.
            if (!Sheet.MayCloseAll()) { closing.Cancel = true; return; }
            if (model.TransfersUnderWay is 0 && Openings.Count is 0 || OneDialog.IsOpen) return;
            closing.Cancel = true;
            if (await Hands.Ask(LeaveQuestion()) == ContentDialogResult.Primary) Close();
        };

        Shown.Server = model.Selected;
        model.PropertyChanged += (_, change) => { if (change.PropertyName == nameof(AppModel.Selected)) Shown.Server = model.Selected; if (change.PropertyName == nameof(AppModel.CanConnect)) Bindings.Update(); };
        var here = DispatcherQueue;
        Trouble.Told += () => here.Later(TellTrouble, "telling of an error");
        if (Trouble.WasCut) here.Later(() => TellTrouble(texts["Trouble_Cut"]), "telling of an error");
        foreach (var server in model.Servers) Watch(server);
        model.Servers.CollectionChanged += (_, change) => { foreach (var added in change.NewItems?.OfType<ServerModel>() ?? []) Watch(added); };

        Activated += (_, change) =>
        {
            model.IsActive = change.WindowActivationState != WindowActivationState.Deactivated;
            if (model.IsActive) (Desk.Window, Desk.Near) = (AppWindow.Id, AppWindow);
        };
        var queue = DispatcherQueue;
        // Neither arrives on the thread of the window.
        static bool IsMetered() => NetworkInformation.GetInternetConnectionProfile()?.GetConnectionCost() is { NetworkCostType: NetworkCostType.Fixed or NetworkCostType.Variable };
        model.IsMetered = IsMetered();
        NetworkStatusChangedEventHandler network = _ =>
        {
            var isMetered = IsMetered();
            queue.Later(() => { model.IsMetered = isMetered; model.NetworkChanged(); }, "another network");
        };
        EventHandler<object> power = (_, _) =>
        {
            if (PowerManager.SystemSuspendStatus is SystemSuspendStatus.AutoResume or SystemSuspendStatus.ManualResume) queue.Later(model.NetworkChanged, "awake again");
        };
        NetworkInformation.NetworkStatusChanged += network;
        PowerManager.SystemSuspendStatusChanged += power;
        Closed += (_, _) =>
        {
            Menus.Gone();
            SystemShortcut.Stop();
            QuickSearchWindow.End();
            NetworkInformation.NetworkStatusChanged -= network;
            PowerManager.SystemSuspendStatusChanged -= power;
            Openings.CloseAll();
            OneDialog.Gone(this);
            Sheet.CloseAll();
        };
    }

    /// <summary>The colours of a server come from its banner, which only this side can draw.</summary>
    private static void Watch(ServerModel server)
    {
        // One that is moved in the list comes in it again.
        if (Watched.TryGetValue(server, out _)) return;
        Watched.Add(server, server);
        Follow(server);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ServerModel, object> Watched = [];

    private static void Follow(ServerModel server) => server.PropertyChanged += async (_, change) =>
    {
        if (change.PropertyName != nameof(ServerModel.Banner) || server.Banner is not { } banner) return;
        if (await Paint.PaletteOf(banner) is { } palette) server.Palette = palette;
    };

    private Hands Hands { get; }
    private Menus Menus { get; }
    /// <summary>The windows of the servers that were taken out of this one.</summary>
    internal Openings Openings { get; }

    /// <summary>The other windows close with this one, and what comes or goes is cut: said before.</summary>
    private ConfirmDialog LeaveQuestion()
    {
        var hasTransfers = Model.TransfersUnderWay > 0;
        if (Openings.Count == 0) return new(texts["Closing_Title"], texts["Closing_Text"], texts["Closing_Button"]);
        var windows = Openings.Count == 1 ? texts.Format("Closing_Window", Openings.Servers.First().Name) : texts.Format("Closing_Windows", string.Join(", ", Openings.Servers.Select(server => server.Name)));
        return new(texts["Closing_AllTitle"], hasTransfers ? $"{windows}\n\n{texts["Closing_Transfers"]} {texts["Closing_Text"]}" : windows, texts["Closing_AllButton"]);
    }

    /// <summary>For an update: the same questions as when the window is closed, before the installer starts.</summary>
    internal async Task<bool> MayClose()
    {
        Openings.KeepPlaces();
        Model.Leaving(Places.Of(AppWindow, Model.Preferences.Window));
        if (!Sheet.MayCloseAll() || OneDialog.IsOpen) return false;
        if (Model.TransfersUnderWay is 0) return true;
        Hands.ComeForward();
        return await Hands.Ask(LeaveQuestion()) == ContentDialogResult.Primary;
    }

    internal static void ShowUpdate(Updates updates) => Sheet.Show("update", 620, 620, () => new UpdateView(updates));
    internal void Follow(Updates updates) => updates.Offered += update => Hands.Tell(texts.Format("Update_Available", update.Name), texts["Update_See"], () => ShowUpdate(updates));
    internal void TellNotUpdated() => Hands.Tell(texts["Update_NotDone"], texts["Update_Folder"], () => Desk.OpenFolder(Trouble.Folder));

    private void TellTrouble() => TellTrouble(texts["Trouble_Text"]);
    private void TellTrouble(string text) => Hands.Tell(text, texts["Trouble_Folder"], () => Desk.OpenFolder(Trouble.Folder));

    internal ServerView ServerShown => Shown;
    internal void ShowTitleAlone() => Bar.Subtitle = "";

    /// <summary>One that has its own window is not shown here: the choice stays where it was. The arrows pass over it; a click, or Enter, brings its window.</summary>
    private void RailSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Rail.SelectedItem is not ServerModel server) return;
        if (server.IsApart) DispatcherQueue.Later(() => Rail.SelectedItem = Model.Selected, "the choice of a server"); else Model.Selected = server;
    }

    private void RailClicked(object sender, ItemClickEventArgs e) { if (e.ClickedItem is ServerModel { IsApart: true } server) Model.TakeApart(server); }
    private void ApartClicked(object sender, RoutedEventArgs e) => Model.TakeApart((ServerModel)((FrameworkElement)sender).Tag);
    private void BackClicked(object sender, RoutedEventArgs e)
    {
        var server = (ServerModel)((FrameworkElement)sender).Tag;
        Model.BringBack(server);
        Model.Selected = server;
    }

    private void Move(int by)
    {
        // Among those of this window.
        var here = Model.Servers.Where(server => !server.IsApart).ToList();
        if (here.Count > 0 && Model.Selected is { } selected) Model.Selected = here[(here.IndexOf(selected) + by + here.Count) % here.Count];
    }

    /// <summary>The list has moved it already: the new order is kept, and the one that was chosen stays so.</summary>
    private void RailMoved(ListViewBase sender, DragItemsCompletedEventArgs e) { Model.KeepOrder(); Rail.SelectedItem = Model.Selected; }

    /// <summary>One that is off is connected; one that is there comes back to its main chat.</summary>
    private void RailDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is not ServerModel server) return;
        if (server.Connect.CanExecute(null)) server.Connect.Execute(null); else if (server is { IsApart: false, Chats.Count: > 0 }) (server.SelectedChat, server.Section) = (server.Chats[0], Section.Chat);
    }

    private void PaneToggleRequested(TitleBar sender, object e) => Shown.TogglePane();
    private void PreferencesClicked(object sender, RoutedEventArgs e) => Hands.ShowPreferences();

    // Under its button for a glance; in a window of its own for who follows them.

    private void TransfersClicked(object sender, RoutedEventArgs e) => LookAtTransfers();

    private void LookAtTransfers()
    {
        var view = new TransfersView(Model.Transfers, isApart: false) { Width = 440, MinHeight = 140, MaxHeight = 460 };
        var presenter = new Style(typeof(FlyoutPresenter));
        foreach (var (property, value) in new (DependencyProperty, object)[] { (FrameworkElement.MaxWidthProperty, 480.0), (Control.PaddingProperty, new Thickness(0, 8, 0, 0)) }) presenter.Setters.Add(new Setter(property, value));
        var flyout = new Flyout { Content = view, Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.RightEdgeAlignedBottom, FlyoutPresenterStyle = presenter };
        view.Done += flyout.Hide;
        view.ApartAsked += Hands.ShowTransfers;
        flyout.ShowAt(TransfersButton);
    }

    private void AddClicked(object sender, RoutedEventArgs e) => Hands.Edit(Model.NewDraft());
    private void FindClicked(object sender, RoutedEventArgs e) => FindServers();
    private void FindServers() => Sheet.Show("tracker", 560, 640, () => new TrackerView(new TrackerBrowser(Model), Hands.Edit));

    private void UpClicked(object sender, RoutedEventArgs e) => Model.Move((ServerModel)((FrameworkElement)sender).Tag, -1);
    private void DownClicked(object sender, RoutedEventArgs e) => Model.Move((ServerModel)((FrameworkElement)sender).Tag, 1);
    private void EditClicked(object sender, RoutedEventArgs e) => Hands.Edit(Model.DraftOf((ServerModel)((FrameworkElement)sender).Tag));

    private string ObstacleText() => texts[Model.Obstacle == ViewModels.Obstacle.OtherVersion ? "Obstacle_OtherVersion" : "Obstacle_Missing"];
    private string ObstacleDetail() => detail is null ? "" : texts.Format("Obstacle_Detail", detail);

    /// <summary>The same program, with invented servers. This window has nothing more to say.</summary>
    private void DemonstrationClicked(object sender, RoutedEventArgs e)
    {
        if (Environment.ProcessPath is not { } path) return;
        using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path, "--demo") { UseShellExecute = false });
        Close();
    }

    private async void RemoveClicked(object sender, RoutedEventArgs e)
    {
        var server = (ServerModel)((FrameworkElement)sender).Tag;
        // Nothing of it was kept: there is nothing to lose.
        if (server.IsTemporary && !server.IsOnline) { Model.Remove(server); return; }
        if (await Hands.Ask(new RemoveDialog(texts.Format("Remove_Title", server.Name))) == ContentDialogResult.Primary) Model.Remove(server);
    }

    private void KeepClicked(object sender, RoutedEventArgs e) => Model.Keep((ServerModel)((FrameworkElement)sender).Tag);
    private void ForgetClicked(object sender, RoutedEventArgs e) => Hands.Forget((ServerModel)((FrameworkElement)sender).Tag);
}
