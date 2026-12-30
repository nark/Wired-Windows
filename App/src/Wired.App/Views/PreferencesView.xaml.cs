using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Views;

/// <summary>The settings, page by page. Each choice counts at once, as in those of Windows; a name, once it is written.</summary>
public sealed partial class PreferencesView : UserControl, ISheet
{
    private readonly AppModel model;
    private readonly WatchedTable watched;
    private readonly SmileyTable signs;
    private readonly LinkOffer? links;

    internal PreferencesView(AppModel model)
    {
        this.model = model;
        InitializeComponent();
        var now = model.Preferences;
        (Nick.Text, Status.Text) = (now.Nick, now.Status);
        (Notifies.IsOn, ShowsText.IsOn) = (now.Notifies, now.ShowsText);
        (WebPictures.IsOn, Smileys.IsOn, Keeps.IsOn) = (now.ShowsWebPictures, now.ReplacesSmileys, now.KeepsChats);
        (watched, signs) = (new(model), new(model));
        (WatchedRows.ItemsSource, SignRows.ItemsSource) = (watched.Read().Rows, signs.Read().Rows);
        links = App.Links is { } program ? new(model, program) : null;
        ShowLinks();
        (OpensLinks.IsOn, OpensLinks.IsEnabled) = (links is { IsOn: true }, links is not null);
        OpensLinks.Toggled += (_, _) => TakeLinks();
        if (App.Updates is { } updates)
        {
            (UpdateCard.Visibility, ChecksUpdates.IsOn, WantsBetas.IsOn) = (Visibility.Visible, updates.IsAutomatic, updates.WantsBetas);
            ChecksUpdates.Toggled += (_, _) => updates.IsAutomatic = ChecksUpdates.IsOn;
            WantsBetas.Toggled += (_, _) => updates.WantsBetas = WantsBetas.IsOn;
        }
        MakeEvents(now.Told);
        (Version.Text, Parts.Text) = (Desk.Texts.Format("Preferences_Version", Desk.Version), Desk.Texts.Format("Preferences_Parts", Environment.Version, System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture));
        Licences.Visibility = Paint.ShownIf(Directory.Exists(LicencesPath));
        foreach (var (keys, what) in OtherKeys) KeyRows.Children.Add(Row(Desk.Texts.Format("Keys_Press", keys), Desk.Texts[what]));
        keyboard = new(model.Shortcuts, KeyMenus, KeySearch, NoKeyFound, ResetKeys, this);
        ShowAnywhere();
        SearchAnywhere.Toggled += (_, _) =>
        {
            if (SearchAnywhere.IsOn == model.Preferences.SearchesFromAnywhere) return;
            model.Preferences = model.Preferences with { SearchesFromAnywhere = SearchAnywhere.IsOn };
            SystemShortcut.Refresh(isAsked: true);
        };
        SystemShortcut.Changed += ShowAnywhere;
        model.HidingChanged += ShowHidden;
        ShowHidden();
        Pages.SelectedItem = Pages.MenuItems[0];
        Show();
        foreach (var choice in new[] { Notifies, ShowsText, WebPictures, Smileys, Keeps }) choice.Toggled += (_, _) => Take();
        foreach (var field in new[] { Nick, Status }) field.LostFocus += (_, _) => TakeNames();
    }

    private void ShowHidden()
    {
        var groups = model.Hidden;
        HiddenGroups.ItemsSource = groups;
        HiddenAbout.Text = Desk.Texts[groups.Count == 0 ? "Hiding_Nobody" : "Hiding_AboutAll"];
    }

#pragma warning disable CA1822 // The code made from the XAML calls it on the view.
    private void ShowAgainClicked(object sender, RoutedEventArgs e) => ((HiddenRow)((FrameworkElement)sender).Tag).Show();
#pragma warning restore CA1822

    // What is told, and how: a row for each thing, a column for each way.

    private readonly List<(CheckBox Box, Happening What)> told = [], sounding = [], flashing = [], inChat = [];

    private void MakeEvents(Tidings now)
    {
        Events.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        void Put(FrameworkElement element, int row, int column) { Grid.SetRow(element, row); Grid.SetColumn(element, column); Events.Children.Add(element); }
        (List<(CheckBox Box, Happening What)> Boxes, IReadOnlyList<Happening> Chosen, string Title)[] ways = [(told, now.Notified, "Happening_WayNotice"), (sounding, now.Sounding!, "Happening_WaySound"), (flashing, now.Flashing, "Happening_WayFlash"), (inChat, now.InChat, "Happening_WayChat")];
        Events.RowDefinitions.Add(new() { Height = GridLength.Auto });
        for (var column = 0; column < ways.Length; column++)
        {
            Events.ColumnDefinitions.Add(new() { Width = new(78) });
            Put(new TextBlock { Text = Desk.Texts[ways[column].Title], Style = (Style)Application.Current.Resources["QuietText"], TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom }, 0, column + 1);
        }
        foreach (var what in Tidings.All)
        {
            var row = Events.RowDefinitions.Count;
            Events.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var name = Desk.Texts[$"Happening_{what}"];
            Put(new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }, row, 0);
            for (var column = 0; column < ways.Length; column++)
            {
                var (boxes, chosen, title) = ways[column];
                if (boxes == inChat && !Tidings.HasLine(what)) continue;
                var box = new CheckBox { IsChecked = chosen.Contains(what), MinWidth = 0, Padding = new(0), HorizontalAlignment = HorizontalAlignment.Center };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, $"{name}, {Desk.Texts[title]}");
                box.Click += (_, _) => { TakeEvents(); Show(); };
                boxes.Add((box, what));
                Put(box, row, column + 1);
            }
        }
    }

    private void TakeEvents()
    {
        static Happening[] Chosen(List<(CheckBox Box, Happening What)> boxes) => [.. boxes.Where(one => one.Box.IsChecked == true).Select(one => one.What)];
        model.Preferences = model.Preferences with { Tidings = new(Chosen(told), Chosen(flashing), Chosen(inChat), Chosen(sounding)) };
    }

    /// <summary>Those of the lists and of the fields, that are not in the menus and are not changed.</summary>
    private static readonly (string Keys, string What)[] OtherKeys =
    [
        ("Ctrl+↑, Ctrl+↓", "Keys_Recall"), ("@, Tab", "Keys_Complete"), ("R", "Keys_React"), ("←, →", "Keys_Fold"),
    ];

    private readonly KeyboardPage keyboard;

    /// <summary>Search Everywhere from any program: as it is, and why Windows refused it.</summary>
    private void ShowAnywhere()
    {
        SearchAnywhere.IsOn = model.Preferences.SearchesFromAnywhere;
        SearchAnywhereNote.Text = SystemShortcut.Note();
    }
    bool ISheet.KeepsEscape => keyboard.IsListening;

    private static Grid Row(string keys, string what)
    {
        var (left, right) = (new TextBlock { Text = keys, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], TextWrapping = TextWrapping.Wrap }, new TextBlock { Text = what, TextWrapping = TextWrapping.Wrap });
        Grid.SetColumn(right, 1);
        return new() { ColumnSpacing = 16, ColumnDefinitions = { new() { Width = new(170) }, new() { Width = new(1, GridUnitType.Star) } }, Children = { left, right } };
    }

    string ISheet.Title => Desk.Texts["Preferences_Title"];
    bool ISheet.HasChanges => false;
#pragma warning disable CS0067 // Its window is closed by the user alone.
    public event Action? Done;
#pragma warning restore CS0067
    /// <summary>Closed in the middle of a word: what was written counts.</summary>
    void ISheet.Gone() { TakeNames(); foreach (var word in words.ToList()) word.Commit(); keyboard.Gone(); SystemShortcut.Changed -= ShowAnywhere; model.HidingChanged -= ShowHidden; }

    private void PageChosen(NavigationView sender, NavigationViewSelectionChangedEventArgs e)
    {
        var chosen = (e.SelectedItem as NavigationViewItem)?.Tag as string;
        foreach (var page in new[] { You, Notices, Chats, Hidden, Downloads, Keyboard, About }) page.Visibility = Paint.ShownIf(page.Name == chosen);
        Scroller.ChangeView(null, 0, null, disableAnimation: true);
    }

    /// <summary>"Notices", "Keyboard", "About"...</summary>
    internal void ShowPage(string page) => Pages.SelectedItem = Pages.MenuItems.OfType<NavigationViewItem>().First(item => item.Tag as string == page);

    private static string LicencesPath => Path.Combine(AppContext.BaseDirectory, "licenses");
#pragma warning disable CA1822 // The code made from the XAML calls it on the view.
    private void CheckNowClicked(object sender, RoutedEventArgs e)
    {
        if (App.Updates is not { } updates) return;
        updates.Check.Execute(null);
        MainWindow.ShowUpdate(updates);
    }
    private void ErrorsClicked(object sender, RoutedEventArgs e) => Desk.ShowErrors();
    private void LogClicked(object sender, RoutedEventArgs e) => Desk.OpenFolder(Trouble.Folder);
    private void LicencesClicked(object sender, RoutedEventArgs e) => Desk.OpenFolder(LicencesPath);
#pragma warning restore CA1822

    private void Take()
    {
        model.Preferences = model.Preferences with
        {
            Notifies = Notifies.IsOn, ShowsText = ShowsText.IsOn,
            ShowsWebPictures = WebPictures.IsOn, ReplacesSmileys = Smileys.IsOn, KeepsChats = Keeps.IsOn,
        };
        Show();
    }

    private void TakeNames()
    {
        var (nick, status) = (Nick.Text.Trim(), Status.Text.Trim());
        if (nick == model.Preferences.Nick && status == model.Preferences.Status) return;
        model.Preferences = model.Preferences with { Nick = nick, Status = status };
        Show();
    }

    private void Show()
    {
        var now = model.Preferences;
        ShowsText.IsEnabled = now.Notifies;
        foreach (var (box, _) in told) box.IsEnabled = now.Notifies;
        // The sound is that of the notification.
        foreach (var (box, what) in sounding) box.IsEnabled = now.IsAllowed(what);
        Face.Portrait = new Portrait(now.Nick, now.Picture);
        NoPicture.IsEnabled = now.Picture is not null;
        Folder.Text = Desk.Downloads;
        UsualFolder.IsEnabled = now.DownloadFolder is not null;
    }

    // The words and the signs

    private object? made;
    private readonly HashSet<Controls.WordRow> words = [];
    private void WordRowLoaded(object sender, RoutedEventArgs e) { var row = (Controls.WordRow)sender; row.Removed += RemoveWatched; words.Add(row); if (made is not null && row.Row == made) { made = null; row.Begin(); } }
    private void WordRowUnloaded(object sender, RoutedEventArgs e) { var row = (Controls.WordRow)sender; row.Removed -= RemoveWatched; words.Remove(row); }
    private void RemoveWatched(WatchedRow row) { watched.Remove(row); AddWatched.Focus(FocusState.Programmatic); ShowTables(); }
    private void AddWatchedClicked(object sender, RoutedEventArgs e) { made = watched.Add(); ShowTables(); }

    private void SignRowLoaded(object sender, RoutedEventArgs e) { var row = (Controls.SignRow)sender; (row.Problem, row.Row) = (signs.Problem, row.Row); row.Removed += RemoveSign; if (made is not null && row.Row == made) { made = null; row.Begin(); } }
    private void SignRowUnloaded(object sender, RoutedEventArgs e) => ((Controls.SignRow)sender).Removed -= RemoveSign;
    private void RemoveSign(SmileyRow row) { signs.Remove(row); AddSign.Focus(FocusState.Programmatic); ShowTables(); }
    private void AddSignClicked(object sender, RoutedEventArgs e) { made = signs.Add(); ShowTables(); }
    private void UsualSignsClicked(object sender, RoutedEventArgs e) { signs.BackToUsual(); ShowTables(); }
    private void ShowTables() => (AddWatched.IsEnabled, AddSign.IsEnabled) = (watched.CanAdd, signs.CanAdd);

    /// <summary>Another program that opens them now is named before it loses them.</summary>
    private void ShowLinks() => (LinksNow.Text, LinksNow.Visibility) = links?.Other is { } other ? (Desk.Texts.Format("Preferences_LinksOther", other), Visibility.Visible) : ("", Visibility.Collapsed);

    /// <summary>What Windows opens with a wired:// address. What was there before is given back when it is turned off.</summary>
    private void TakeLinks()
    {
        if (links is null || OpensLinks.IsOn == links.IsOn) return;
        links.Answer(OpensLinks.IsOn);
        OpensLinks.IsOn = links.IsOn;
        ShowLinks();
    }

    private void ForgetChatsClicked(object sender, RoutedEventArgs e) { model.ForgetChats(); ((Button)sender).IsEnabled = false; }

    private async void PictureClicked(object sender, RoutedEventArgs e)
    {
        if (await Desk.PickPicture() is not { } path || await Paint.PortraitFrom(path) is not { } picture) return;
        model.Preferences = model.Preferences with { Picture = picture };
        Show();
    }

    private void NoPictureClicked(object sender, RoutedEventArgs e) { model.Preferences = model.Preferences with { Picture = null }; Show(); }
    private async void FolderClicked(object sender, RoutedEventArgs e) { if (await Desk.PickFolder() is { } folder) TakeFolder(folder); }
    private void UsualFolderClicked(object sender, RoutedEventArgs e) => TakeFolder(null);

    private void TakeFolder(string? folder)
    {
        model.Preferences = model.Preferences with { DownloadFolder = folder };
        Desk.ChosenDownloads = folder;
        Show();
    }
}
