using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Wired.ViewModels;

namespace Wired.Desktop.Views;

/// <summary>Where an address leads, before anything is done. Enter, and closing the window, do nothing.</summary>
public sealed partial class LinkDialog : ContentDialog
{
    internal LinkDialog(LinkRequest request, string folder)
    {
        InitializeComponent();
        (Title, PrimaryButtonText) = (request.Title, request.Button);
        if (request.CanAdd) SecondaryButtonText = Desk.Texts["Link_Add"];
        Dialogs.Fill(Lines, request.HasFile ? [.. request.Lines, new(Desk.Texts["Link_Folder"], folder)] : request.Lines);
        (Notes.Text, Notes.Visibility) = (request.Notes, Paint.Shown(request.Notes));
    }
}

/// <summary>What is known of something, line by line.</summary>
public sealed partial class LinesDialog : ContentDialog
{
    internal LinesDialog(string title, IReadOnlyList<KeyValuePair<string, string>> lines)
    {
        InitializeComponent();
        Title = title;
        Dialogs.Fill(Lines, lines);
    }
}

/// <summary>A tracker of the user: where it is, and with which account when it wants one.</summary>
public sealed partial class TrackerDialog : ContentDialog
{
    private readonly Func<ServerDraft, bool> save;
    internal ServerDraft Draft { get; }

    internal TrackerDialog(ServerDraft draft, Func<ServerDraft, bool> save)
    {
        (Draft, this.save) = (draft, save);
        InitializeComponent();
        Title = Desk.Texts[draft.IsNew ? "Tracker_NewTitle" : "Tracker_EditTitle"];
        if (!draft.IsNew) Password.PlaceholderText = Desk.Texts["Draft_PasswordKept"];
        IsPrimaryButtonEnabled = draft.IsValid;
        draft.PropertyChanged += (_, _) => { IsPrimaryButtonEnabled = draft.IsValid; Dialogs.Say(Problem, draft.Problem is { } key ? Desk.Texts[key] : null); };
    }

    private void PasswordChanged(object sender, RoutedEventArgs e) => Draft.Password = Password.Password;
    private void SaveClicked(ContentDialog sender, ContentDialogButtonClickEventArgs e) => e.Cancel = !save(Draft);
}

/// <summary>What did not work, to be read again.</summary>
public sealed partial class ErrorsView : UserControl, ISheet
{
    internal ErrorLog Errors { get; }

    internal ErrorsView(ErrorLog errors)
    {
        Errors = errors;
        InitializeComponent();
        Search.Text = errors.Search;
        Show();
        errors.PropertyChanged += Changed;
    }

    string ISheet.Title => Desk.Texts["Errors_Title"];
    bool ISheet.HasChanges => false;
#pragma warning disable CS0067 // Its window is closed by the user alone.
    public event Action? Done;
#pragma warning restore CS0067
    void ISheet.Gone() { Errors.PropertyChanged -= Changed; Errors.Search = ""; }

    private void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName == nameof(ErrorLog.HasAny)) Show(); }
    private void Show() => Clear.IsEnabled = Errors.HasAny;
    private void SearchChanged(object sender, TextChangedEventArgs e) => Errors.Search = Search.Text;
    private void ClearClicked(object sender, RoutedEventArgs e) => Errors.Clear();
#pragma warning disable CA1822 // The code made from the XAML calls it on the view.
    private void MenuOpening(object? sender, object e)
    {
        var menu = (MenuFlyout)sender!;
        menu.Items.Clear();
        if (menu.Target.DataContext is not ErrorLine line) return;
        var copy = new MenuFlyoutItem { Text = Desk.Texts["LineMenu_Copy"] };
        copy.Click += (_, _) => Desk.Copy(line.ToString());
        menu.Items.Add(copy);
    }
#pragma warning restore CA1822
}

/// <summary>The trackers of the user and the servers they know, as a tree. Two clicks connect; adding is another button.</summary>
public sealed partial class TrackerView : UserControl, ISheet
{
    private readonly Action<ServerDraft> add;
    internal TrackerBrowser Browser { get; }
    private FoundRow? Chosen => Tree.SelectedItem as FoundRow;

    internal TrackerView(TrackerBrowser browser, Action<ServerDraft> add)
    {
        (Browser, this.add) = (browser, add);
        InitializeComponent();
        ShowButtons();
        Loaded += (_, _) => Browser.Look();
    }

    string ISheet.Title => Desk.Texts["Tracker_Title"];
    bool ISheet.HasChanges => false;
    public event Action? Done;
    void ISheet.Gone() { Browser.Dispose(); OneDialog.Gone(this); }

    private void ShowButtons() => Save.IsEnabled = Go.IsEnabled = Chosen?.Server?.Address is not null;
    private void RowChosen(object sender, SelectionChangedEventArgs e) => ShowButtons();
    private void SearchChanged(object sender, TextChangedEventArgs e) => Browser.Search = Search.Text;
    private void ReloadClicked(object sender, RoutedEventArgs e) => Browser.LookAgain();
    private void CancelClicked(object sender, RoutedEventArgs e) => Done?.Invoke();
    private void AddClicked(object sender, RoutedEventArgs e) => Add(Chosen);
    private void GoClicked(object sender, RoutedEventArgs e) => Connect(Chosen);
    private void NewClicked(object sender, RoutedEventArgs e) => _ = Ask(new TrackerDialog(TrackerBrowser.NewTracker(), Browser.Keep));
    private void UnfoldClicked(object sender, RoutedEventArgs e) { if (((FrameworkElement)sender).Tag is FoundRow row) Browser.Fold(row, !row.IsUnfolded); }

    private void Add(FoundRow? row) { if (row?.Server is { } server && Browser.DraftOf(server) is { } draft) add(draft); }
    private void Connect(FoundRow? row)
    {
        if (row?.Server is not { } server || !Browser.Connect(server)) return;
        Done?.Invoke();
    }

    private void Act(FoundRow row) { if (row.CanUnfold) Browser.Fold(row, !row.IsUnfolded); else Connect(row); }
    private void RowDoubleTapped(object sender, DoubleTappedRoutedEventArgs e) { if ((e.OriginalSource as FrameworkElement)?.DataContext is FoundRow row) Act(row); }

    private void TreeKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (Chosen is not { } row) return;
        switch (e.Key)
        {
            case Windows.System.VirtualKey.Enter: Act(row); break;
            case Windows.System.VirtualKey.Right when row is { CanUnfold: true, IsUnfolded: false }: Browser.Fold(row, true); break;
            case Windows.System.VirtualKey.Left when row is { CanUnfold: true, IsUnfolded: true }: Browser.Fold(row, false); break;
            // To what holds it, as in the Explorer.
            case Windows.System.VirtualKey.Left when row.Level > 0: if (Browser.Rows.Take(Browser.Rows.IndexOf(row)).LastOrDefault(above => above.Level < row.Level) is { } holder) { Tree.SelectedItem = holder; Tree.ScrollIntoView(holder); (Tree.ContainerFromItem(holder) as ListViewItem)?.Focus(FocusState.Keyboard); } break;
            case Windows.System.VirtualKey.F5: Browser.LookAgain(); break;
            case Windows.System.VirtualKey.Delete when row.IsTracker: Remove(row); break;
            default: return;
        }
        e.Handled = true;
    }

    private async void Remove(FoundRow row)
    {
        if (await Ask(new ConfirmDialog(Desk.Texts.Format("Tracker_RemoveTitle", row.Title), Desk.Texts["Tracker_RemoveText"], Desk.Texts["Tracker_RemoveButton"])) == ContentDialogResult.Primary) Browser.Remove(row);
    }

    private async void Forget(FoundRow row)
    {
        if (await Ask(new ForgetDialog(Desk.Texts.Format("Forget_Title", row.Title))) == ContentDialogResult.Primary) Browser.ForgetIdentity(row);
    }

    private void MenuOpening(object? sender, object e)
    {
        var menu = (MenuFlyout)sender!;
        menu.Items.Clear();
        if (menu.Target.DataContext is not FoundRow row) return;
        void Item(string key, bool isShown, Action action)
        {
            if (!isShown) return;
            var item = new MenuFlyoutItem { Text = Desk.Texts[key] };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        var hasPlace = row.Server?.Address is not null;
        Item("TrackerMenu_Connect", hasPlace, () => Connect(row));
        Item("TrackerMenu_About", row.IsServer, () => _ = Ask(new LinesDialog(row.Title, row.Server!.Lines)));
        Item("TrackerMenu_Add", hasPlace, () => Add(row));
        Item("TrackerMenu_Keep", hasPlace && row.Server!.IsTracker, () => Browser.KeepTracker(row.Server!));
        Item("LineMenu_Copy", hasPlace, () => Desk.Copy(row.Place));
        Item("TrackerMenu_Reload", row.IsTracker, () => Browser.LookAgain(row));
        Item("TrackerMenu_Edit", row.IsTracker, () => _ = Ask(new TrackerDialog(TrackerBrowser.DraftOf(row), Browser.Keep)));
        Item("TrackerMenu_Forget", row.IsTracker, () => Forget(row));
        Item("TrackerMenu_Remove", row.IsTracker, () => Remove(row));
    }

    private Task<ContentDialogResult> Ask(ContentDialog dialog) => OneDialog.Ask(this, dialog, this, () => Desk.ShowTrackers());
}
