using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Wired.Desktop.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Views;

public sealed partial class FilesView : UserControl
{
    private readonly FileActs acts;
    private readonly Spring spring = new();
    private readonly DispatcherQueueTimer writing;
    private ServerModel? server;
    private bool isNarrow, isBringing;

    internal event Action<FilesModel, FileModel>? NameAsked;
    /// <summary>A new folder, in that one.</summary>
    internal event Action<FilesModel, string>? FolderAsked;
    internal event Action<FilesModel, IReadOnlyList<FileModel>>? DeleteAsked;
    internal event Action<FilesModel, FileModel>? CardAsked;
    internal event Action<FilesModel, FileModel>? PreviewAsked;
    internal event Action<FilesModel, FileModel>? ShareAsked;
    /// <summary>The name and the rights of all another server shares, by its board.</summary>
    internal event Action<BoardModel, string>? BranchAsked;
    /// <summary>To talk about a file or a folder in a chat.</summary>
    internal event Action<ServerModel, SharedItem>? ChatAboutAsked;
    internal ITexts? Texts { get; set; }

    public FilesView()
    {
        InitializeComponent();
        acts = new(this, List, Mark, item => (item as FileRow)?.File, () => Files is { IsSearching: false } files ? files.FolderAt(files.Path) : null, chosen => Files?.Choose(chosen), () => Files is { ShowsList: true } files ? files.Selection : []);
        writing = DispatcherQueue.CreateTimer();
        (writing.Interval, writing.IsRepeating) = (TimeSpan.FromSeconds(0.5), false);
        writing.Tick += (_, _) => Trouble.Guard(() => { if (Search.Text.Trim().Length > 2) Files?.Find(Search.Text); }, "a search being typed");
        ShowHeads();
    }

    internal FilesModel? Files => server?.Files;
    internal TransfersCenter? Center => server?.AllTransfers;
    internal ServerModel? Server
    {
        get => server;
        set
        {
            if (server == value) return;
            if (server is { Files: var former }) { former.PropertyChanged -= FilesChanged; former.Columns.CollectionChanged -= ColumnsChanged; former.RowsFilled -= RowsFilled; former.Revealed -= Revealed; }
            server = value;
            if (server is { Files: var now }) { now.PropertyChanged += FilesChanged; now.Columns.CollectionChanged += ColumnsChanged; now.RowsFilled += RowsFilled; now.Revealed += Revealed; }
            Search.Text = Files?.Search ?? "";
            wasSearching = Files?.IsSearching == true;
            Bindings.Update();
            ShowColumns();
            ShowHeads();
            ShowScope();
            acts.ShowChosen();
        }
    }

    // Searching

    internal void FocusSearch() { if (Files is { CanSearch: true }) Search.Focus(FocusState.Keyboard); }

    private void SearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs e) { writing.Stop(); Files?.Find(e.QueryText); }

    /// <summary>Emptied, by its cross too, it gives the folder back. From three letters on, it looks while one writes.</summary>
    private void SearchChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs e)
    {
        writing.Stop();
        if (sender.Text.Length == 0) { if (Files is { IsSearching: true }) Files.Find(""); }
        else if (e.Reason == AutoSuggestionBoxTextChangeReason.UserInput) writing.Start();
    }

    /// <summary>In a narrow window the way to the folder comes first.</summary>
    private void GroundSizeChanged(object sender, SizeChangedEventArgs e)
    {
        isNarrow = e.NewSize.Width < 700;
        Search.Width = isNarrow ? 110 : 224;
        SendWord.Visibility = UpButton.Visibility = AgainButton.Visibility = Paint.HiddenIf(isNarrow);
        Aside.Visibility = Paint.HiddenIf(e.NewSize.Width < 760);
        KindHead.Visibility = TimeHead.Visibility = Paint.HiddenIf(isNarrow);
        Fit(Heads);
        for (var at = 0; at < List.Items.Count; at++) if ((List.ContainerFromIndex(at) as ListViewItem)?.ContentTemplateRoot is Grid row) Fit(row);
        BringIntoView();
    }

    /// <summary>The kind and the date leave their room to the name.</summary>
    private void Fit(Grid row) { foreach (var at in new[] { 1, 2 }) row.ColumnDefinitions[at].Width = new(isNarrow ? 0 : 130); }
    private void RowMade(ListViewBase sender, ContainerContentChangingEventArgs e)
    {
        if (e.ItemContainer.ContentTemplateRoot is Grid row) Fit(row);
        if (e.Item is FileRow line) AutomationProperties.SetName(e.ItemContainer, line.ToString());
    }

    private bool wasSearching, isScoping;

    private void ScopeChosen(SelectorBar sender, SelectorBarSelectionChangedEventArgs e) { if (!isScoping && Files is { HasSearchFolder: true } files) files.SearchesFolderOnly = sender.SelectedItem == InFolder; }
    private void ShowScope()
    {
        isScoping = true;
        Scope.SelectedItem = Files is { SearchesFolderOnly: true } ? InFolder : Everywhere;
        ToolTipService.SetToolTip(InFolder, Files?.SearchFolder);
        isScoping = false;
    }

    /// <summary>The search ended by itself, by going to a folder. What is only half written stays.</summary>
    private void FilesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(FilesModel.Selection) or "") foreach (var column in Shown) column.ShowChosen();
        if (e.PropertyName is nameof(FilesModel.Order) or nameof(FilesModel.IsOrderReversed) or nameof(FilesModel.Layout) or "") ShowHeads();
        if (e.PropertyName is nameof(FilesModel.SearchesFolderOnly) or nameof(FilesModel.HasSearchFolder) or "") ShowScope();
        if (e.PropertyName is not (nameof(FilesModel.IsSearching) or "")) return;
        var isSearching = Files is { IsSearching: true };
        if (wasSearching && !isSearching) Search.Text = "";
        wasSearching = isSearching;
    }

    private void RowsFilled() => acts.ShowChosen();

    // The columns

    internal event Action<FileColumn>? ColumnGone;
    private IEnumerable<FileColumn> Shown => Side.Children.OfType<FileColumn>();
    private ListView? used;

    /// <summary>This list has the keyboard.</summary>
    internal void Used(ListView list) { if (used == list) return; used = list; BringIntoView(); }

    private void ColumnsChanged(object? sender, NotifyCollectionChangedEventArgs e) => ShowColumns();

    /// <summary>Those that stay are not made again: neither their place nor the keyboard moves.</summary>
    private void ShowColumns()
    {
        IReadOnlyList<FolderModel> wanted = Files is { } files ? [.. files.Columns] : [];
        var same = 0;
        while (same < Side.Children.Count && same < wanted.Count && ((FileColumn)Side.Children[same]).Folder == wanted[same]) same++;
        while (Side.Children.Count > same)
        {
            var gone = (FileColumn)Side.Children[^1];
            Side.Children.RemoveAt(Side.Children.Count - 1);
            if (used == gone.Rows) used = null;
            ColumnGone?.Invoke(gone);
        }
        foreach (var folder in wanted.Skip(same)) Side.Children.Add(new FileColumn(folder, this));
        foreach (var column in Shown) column.ShowChosen();
        BringIntoView();
    }

    internal void ColumnSized() => BringIntoView();

    /// <summary>The column in use, with what it opened. Once they are laid out: one that was just added has no place yet.</summary>
    private void BringIntoView()
    {
        if (isBringing || Files is not { ShowsColumns: true }) return;
        isBringing = true;
        DispatcherQueue.Later(() =>
        {
            isBringing = false;
            List<FileColumn> columns = [.. Shown];
            if (columns.Count == 0 || Sideways.ViewportWidth <= 0) return;
            var at = columns.FindIndex(column => column.Rows == used);
            // Nobody has the keyboard, when a folder was opened from elsewhere: the one with the last thing chosen.
            if (at < 0) at = Math.Max(0, columns.FindLastIndex(column => column.Folder.ChosenFiles.Count > 0));
            var left = columns.Take(at).Sum(column => column.Width);
            var right = left + columns[at].Width;
            var target = ColumnsSight.Offset(Sideways.HorizontalOffset, Sideways.ViewportWidth, columns.Sum(column => column.Width), left, right, at + 1 < columns.Count ? right + columns[at + 1].Width : right);
            if (Math.Abs(target - Sideways.HorizontalOffset) > 0.5) Sideways.ChangeView(target, null, null);
        }, "the column in use", DispatcherQueuePriority.Low);
    }

    /// <summary>The arrows to the sides: from column to column, or folding and unfolding in the list. False when there is nowhere to go.</summary>
    internal bool Step(ListView list, int by)
    {
        if (Files is not { } files) return false;
        if (list == List)
        {
            if (List.SelectedItems is not [FileRow { CanUnfold: true } row]) return false;
            files.Unfold(row, by > 0);
            return true;
        }
        List<FileColumn> columns = [.. Shown];
        var at = columns.FindIndex(column => column.Rows == list);
        if (at < 0 || at + by < 0 || at + by >= columns.Count) return true;
        // To the left, the folder is what is chosen again, and what it holds stays in sight.
        if (by < 0) { files.Choose(columns[at].Folder, []); columns[at].ShowChosen(); }
        var next = columns[at + by];
        if (by > 0 && next.Rows.SelectedItems.Count == 0 && next.Rows.Items.Count > 0) next.Rows.SelectedIndex = 0;
        used = next.Rows;
        if (next.Rows.SelectedItem is { } item && next.Rows.ContainerFromItem(item) is ListViewItem container) container.Focus(FocusState.Keyboard); else next.Rows.Focus(FocusState.Keyboard);
        BringIntoView();
        return true;
    }

    private void Revealed(FolderModel folder, FileModel file) => DispatcherQueue.Later(() =>
    {
        if (Files is not { } files) return;
        if (files.ShowsList) { if (files.Rows.FirstOrDefault(row => row.File == file) is { } line) { acts.ShowChosen(); acts.Show(line); } return; }
        if (Shown.FirstOrDefault(column => column.Folder == folder) is not { } column) return;
        used = column.Rows;
        column.Rows.UpdateLayout();
        column.ShowChosen();
        column.Rows.ScrollIntoView(file);
        column.Rows.Focus(FocusState.Programmatic);
        BringIntoView();
    }, "a file brought into view", DispatcherQueuePriority.Low);

    // The list

    private void ShowHeads()
    {
        var isColumns = Files?.Layout != FilesLayout.List;
        LayoutIcon.Glyph = isColumns ? "" : "";
        var other = Desk.Texts[isColumns ? "Files_AsList" : "Files_AsColumns"];
        ToolTipService.SetToolTip(LayoutButton, other);
        AutomationProperties.SetName(LayoutButton, other);
        foreach (var (head, order) in new[] { (NameHead, FileOrder.Name), (KindHead, FileOrder.Kind), (TimeHead, FileOrder.Time), (SizeHead, FileOrder.Size) })
        {
            var isSorted = Files is { ShowsList: true, Layout: FilesLayout.List } files && files.Order == order;
            var word = Desk.Texts[$"FileOrder_{order}"];
            head.Content = isSorted ? $"{word} {(Files!.IsOrderReversed ? "↓" : "↑")}" : word;
            AutomationProperties.SetName(head, isSorted ? Desk.Texts.Format(Files!.IsOrderReversed ? "FileOrder_Down" : "FileOrder_Up", word) : word);
        }
    }

    private void LayoutClicked(object sender, RoutedEventArgs e) { if (Files is { } files) files.Layout = files.Layout == FilesLayout.Columns ? FilesLayout.List : FilesLayout.Columns; }
    private void NameHeadClicked(object sender, RoutedEventArgs e) => Files?.SortBy(FileOrder.Name);
    private void KindHeadClicked(object sender, RoutedEventArgs e) => Files?.SortBy(FileOrder.Kind);
    private void TimeHeadClicked(object sender, RoutedEventArgs e) => Files?.SortBy(FileOrder.Time);
    private void SizeHeadClicked(object sender, RoutedEventArgs e) => Files?.SortBy(FileOrder.Size);
    private void UnfoldClicked(object sender, RoutedEventArgs e) { if (((FrameworkElement)sender).Tag is FileRow row) Files?.Unfold(row, !row.IsUnfolded); }

    // The bar

    private void BackClicked(object sender, RoutedEventArgs e) => Files?.GoBack();
    private void ForwardClicked(object sender, RoutedEventArgs e) => Files?.GoForward();
    private void UpClicked(object sender, RoutedEventArgs e) => Files?.GoUp();
    private void ReloadClicked(object sender, RoutedEventArgs e) => Files?.Reload();
    private void CrumbClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs e) { if (e.Item is Crumb crumb) Files?.Go(crumb.Path); }
    private void NewClicked(object sender, RoutedEventArgs e) { if (Files is { } files) FolderAsked?.Invoke(files, files.Path); }
    private void ChatClicked(object sender, RoutedEventArgs e) { if (server is { } here && Files?.Shown is { } one) ChatAboutAsked?.Invoke(here, SharedItem.Of(one)); }
#pragma warning disable CA1822 // The code made from the XAML calls it on the view.
    private void TransfersClicked(object sender, RoutedEventArgs e) => Desk.ShowTransfers();
#pragma warning restore CA1822

    private void SendClicked(object sender, RoutedEventArgs e) => SendFiles();
    /// <summary>Files chosen in Windows, into the folder shown.</summary>
    internal async void SendFiles() => await Send(Desk.PickFiles, Files?.Path);
    private async void SendFolderClicked(object sender, RoutedEventArgs e) => await Send(PickFolder, Files?.Path);
    private static async Task<IReadOnlyList<string>> PickFolder() => await Desk.PickFolder() is { } folder ? [folder] : [];

    /// <summary>In the folder one meant, whatever is on screen when the window of Windows closes.</summary>
    private async Task Send(Func<Task<IReadOnlyList<string>>> pick, string? place)
    {
        if (Files is not { } files || place is null) return;
        var chosen = await pick();
        files.Upload(chosen, files.FolderAt(place));
    }

    private void AsidePreviewClicked(object sender, RoutedEventArgs e) { if (Files?.Shown is { } file) Preview(file); }
    private void AsideDownloadClicked(object sender, RoutedEventArgs e) { if (Files?.Shown is { } file) Fetch([file]); }
    private void AsideAboutClicked(object sender, RoutedEventArgs e) { if (Files?.Shown is { } file) Look(file); }

    // What one does with the files, from the lists

    /// <summary>A folder opens; a file is fetched.</summary>
    internal void Open(FileModel file) { if (file.IsFolder) Files?.Open(file); else Fetch([file]); }
    internal void Fetch(IReadOnlyList<FileModel> files) => Files?.Download(files, Desk.Downloads);
    internal void Look(FileModel file) { if (Files is { } files) CardAsked?.Invoke(files, file); }
    internal void Preview(FileModel file) { if (Files is { } files) PreviewAsked?.Invoke(files, file); }
    internal void Rename(FileModel file) { if (Files is { } files) NameAsked?.Invoke(files, file); }
    internal void Delete(IReadOnlyList<FileModel> chosen) { if (Files is { } files) DeleteAsked?.Invoke(files, chosen); }
    internal void Refused(string? problem) { if (problem is not null) server?.Say(problem); }

    /// <param name="chosen">Nothing: the menu of the folder itself.</param>
    /// <param name="place">Where a new folder would go, and what is sent.</param>
    internal MenuFlyout Menu(IReadOnlyList<FileModel> chosen, FileModel? place)
    {
        var menu = new MenuFlyout();
        if (Files is not { } files || Texts is not { } texts) return menu;
        var isApart = false;
        void Add(MenuFlyoutItemBase item)
        {
            if (isApart && menu.Items.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
            isApart = false;
            menu.Items.Add(item);
        }
        void Item(string key, bool isPossible, Action action)
        {
            if (!isPossible) return;
            var item = new MenuFlyoutItem { Text = texts[key] };
            item.Click += (_, _) => action();
            Add(item);
        }
        var one = chosen is [var only] ? only : null;
        if (one is not null && server is { } here)
        {
            var shared = SharedItem.Of(one);
            Item("Chat_ActionMenu", here.IsOnline, () => ChatAboutAsked?.Invoke(here, shared));
            Item("Chat_CopyLink", true, () => Desk.Copy(here.LinkTo(shared.Link)));
            isApart = true;
        }
        Item("FileMenu_Open", one is { IsFolder: true }, () => files.Open(one!));
        Item("FileMenu_Download", chosen.Any(file => file.CanDownload), () => Fetch(chosen));
        Item("FileMenu_Preview", one is { CanPreview: true }, () => Preview(one!));
        Item("FileMenu_Place", files.IsSearching && one is not null, () => files.ShowPlace(one!));
        isApart = true;
        // On a file, neither: one would not know where it goes.
        if (place is not null && (chosen.Count == 0 || one == place))
        {
            Item(one is null ? "FileMenu_New" : "FileMenu_NewIn", files.CanCreateIn(place), () => FolderAsked?.Invoke(files, place.Path));
            Item(one is null ? "FileMenu_Send" : "FileMenu_SendIn", files.CanUploadTo(place), async () => await Send(Desk.PickFiles, place.Path));
            isApart = true;
        }
        if (chosen.Any(file => file.CanLabel))
        {
            var labels = new MenuFlyoutSubItem { Text = texts["FileMenu_Label"] };
            foreach (var label in Enumerable.Range(0, 8).Select(number => (uint)number))
            {
                var item = new RadioMenuFlyoutItem { Text = texts[$"Label_{label}"], GroupName = "label", IsChecked = chosen.All(file => file.Label == label) };
                if (label > 0) item.Icon = new FontIcon { Glyph = "", FontSize = 12, Foreground = Filing.Mark(label) };
                item.Click += (_, _) => files.Label(chosen, label, Refused);
                labels.Items.Add(item);
            }
            Add(labels);
        }
        if (one is not null && files.BranchOf(one) is { } branch && server?.Boards is { } boards)
        {
            Item("BoardMenu_Rename", boards.CanRenameBoard(branch), () => BranchAsked?.Invoke(branch, "rename"));
            Item("BoardMenu_Rights", boards.CanSeeRightsOf(branch), () => BranchAsked?.Invoke(branch, "rights"));
            Item("BoardMenu_Hide", boards.CanDeleteBoard(branch), () => BranchAsked?.Invoke(branch, "delete"));
        }
        Item("BoardMenu_Share", one is not null && files.CanShare(one), () => ShareAsked?.Invoke(files, one!));
        Item("FileMenu_Rename", one is { CanRename: true }, () => Rename(one!));
        Item("FileMenu_Delete", chosen.Count > 0 && chosen.All(file => file.CanDelete), () => Delete(chosen));
        isApart = true;
        Item("FileMenu_About", one is { CanLook: true }, () => Look(one!));
        Item("FileMenu_Reload", chosen.Count == 0, files.Reload);
        return menu;
    }

    // What the mouse holds, over the way to the folder and over the edges

    /// <summary>A folder opens under the mouse that waits: beside, or in the list.</summary>
    internal void OpenByWaiting(FileModel folder)
    {
        if (Files is not { } files) return;
        if (files.ShowsList && files.Rows.FirstOrDefault(row => row.File == folder) is { } row) files.Unfold(row, isUnfolded: true); else files.Open(folder);
    }

    /// <summary>Held near the side, the columns come.</summary>
    internal void Near(DragEventArgs e)
    {
        if (Files is not { ShowsColumns: true }) return;
        var at = e.GetPosition(Sideways).X;
        var by = at < 40 ? -40 : at > Sideways.ActualWidth - 40 ? 40 : 0;
        if (by != 0) Sideways.ChangeView(Sideways.HorizontalOffset + by, null, null, disableAnimation: true);
    }

    private void CrumbOver(object sender, DragEventArgs e)
    {
        var place = (Grid)sender;
        if (Files is not { } files || place.Tag is not Crumb crumb) return;
        var isPossible = Dragging.Weigh(e, files, files.FolderAt(crumb.Path));
        place.Background = isPossible ? (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentFillColorTertiaryBrush"] : new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        spring.Over(crumb.Path, () => files.Go(crumb.Path));
    }

    private void CrumbLeft(object sender, DragEventArgs e)
    {
        ((Grid)sender).Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        spring.Leave();
    }

    private void CrumbDropped(object sender, DragEventArgs e)
    {
        CrumbLeft(sender, e);
        if (Files is { } files && ((Grid)sender).Tag is Crumb crumb) Dragging.Drop(e, files, files.FolderAt(crumb.Path), Refused);
    }
}
