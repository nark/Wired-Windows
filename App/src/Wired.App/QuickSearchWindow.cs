using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Wired.ViewModels;

namespace Wired.Desktop;

/// <summary>
/// Search Everywhere: a window without a frame nor a title, on glass, over the others, that searches every connected server at
/// once. Made the first time it is asked for, then hidden and shown again; gone as soon as it loses the keyboard. Where it
/// was and how large are remembered.
/// </summary>
internal sealed partial class QuickSearchWindow : Window
{
    private const int Wide = 780, High = 460, PreviewWidth = 260;
    private readonly AppModel model;
    private readonly SearchPanelModel panel;
    private readonly SearchActions actions;
    private readonly ITexts texts = Desk.Texts;
    private readonly Grid root = new();
    private readonly TextBox field = new();
    private readonly ProgressRing progress = new() { IsActive = true, Width = 18, Height = 18, Visibility = Visibility.Collapsed };
    private readonly DropDownButton serverFilter = new() { Visibility = Visibility.Collapsed };
    private readonly StackPanel sections = new() { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new(14, 0, 14, 6) };
    private readonly Border line = new() { Height = 1 };
    private readonly Grid body = new() { ColumnDefinitions = { new() { Width = new(1, GridUnitType.Star) }, new() { Width = GridLength.Auto }, new() { Width = GridLength.Auto } } };
    private readonly ScrollViewer list = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly StackPanel rows = new() { Margin = new(8, 4, 8, 8) };
    private readonly Border divider = new() { Width = 1 };
    private readonly ScrollViewer preview = new() { Width = PreviewWidth, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly TextBlock hint = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new(24), MaxWidth = 440 };
    private readonly StackPanel footer = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 4, Margin = new(12, 2, 12, 8) };
    private readonly Dictionary<string, Border> shown = [];
    private bool isShown, isComposing, isHiding, isEnding;
    private long openedAt;
    private string? announced;
    private int previewTurn;

    private QuickSearchWindow(AppModel model, SearchActions actions)
    {
        (this.model, this.actions) = (model, actions);
        panel = LiveSearchProvider.Panel(model);
        (panel.Close, panel.Act) = (Hide, actions.Open);
        var engine = panel.Engine;
        actions.Words = () => panel.Engine.AnsweredQuery?.Text ?? panel.Engine.Text;
        Title = texts["Search_Title"];
        Glass();
        Make();
        engine.Updated += () => Trouble.Guard(Show, "the results of a search");
        panel.PropertyChanged += PanelChanged;
        Activated += (_, change) =>
        {
            if (change.WindowActivationState != WindowActivationState.Deactivated) { Desk.Window = AppWindow.Id; return; }
            if (!isShown) return;
            // The menu it was asked from gives the keyboard back to its window as it closes: that is not the user going elsewhere.
            if (Environment.TickCount64 - openedAt < 600) DispatcherQueue.Later(Activate, "the search coming back in front");
            // As the Start menu: gone when something else is clicked.
            else Hide();
        };
        AppWindow.Closing += (_, closing) => { if (isEnding) return; closing.Cancel = true; Hide(); };
        Show();
    }

    private static QuickSearchWindow? one;

    /// <summary>Shown, or put away when it is.</summary>
    public static void Toggle(AppModel model, SearchActions actions)
    {
        if (!model.CanConnect) return;
        one ??= new(model, actions);
        if (one.isShown) one.Hide();
        // Once the menu it may come from is closed.
        else one.DispatcherQueue.Later(one.Open, "the search", Microsoft.UI.Dispatching.DispatcherQueuePriority.Low);
    }

    /// <summary>The program ends.</summary>
    public static void End()
    {
        if (one is null) return;
        (one.isShown, one.isEnding) = (false, true);
        one.Close();
        one = null;
    }

    // The glass, the frame and the place

    private void Glass()
    {
        // Acrylic as the Start menu; Windows draws a plain ground instead when its effects of transparency are off.
        SystemBackdrop = DesktopAcrylicController.IsSupported() ? new DesktopAcrylicBackdrop() : new MicaBackdrop { Kind = MicaKind.BaseAlt };
        ExtendsContentIntoTitleBar = true;
        var presenter = OverlappedPresenter.Create();
        (presenter.IsAlwaysOnTop, presenter.IsMinimizable, presenter.IsMaximizable, presenter.IsResizable) = (true, false, false, true);
        presenter.SetBorderAndTitleBar(true, false);
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;
        Desk.Mark(AppWindow);
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var round = 2; // DWMWCP_ROUND
        _ = DwmSetWindowAttribute(handle, 33, ref round, sizeof(int));
        var scale = Scale;
        (presenter.PreferredMinimumWidth, presenter.PreferredMinimumHeight) = ((int)(600 * scale), (int)(280 * scale));
    }

    private double Scale => GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0 is var scale && scale > 0 ? scale : 1;

    /// <summary>Where the user left it; the first time, in the upper third of the screen of the window in front.</summary>
    private void Place()
    {
        if (model.Preferences.SearchPlace is { } former) { Places.Put(AppWindow, former with { IsMaximized = false }); return; }
        var near = Desk.Near ?? Desk.Main;
        var area = near is null ? DisplayArea.Primary.WorkArea : DisplayArea.GetFromWindowId(near.Id, DisplayAreaFallback.Nearest).WorkArea;
        var (wide, high) = (Math.Min((int)(Wide * Scale), area.Width), Math.Min((int)(High * Scale), area.Height));
        AppWindow.MoveAndResize(new(area.X + (area.Width - wide) / 2, area.Y + Math.Max(area.Height / 4 - high / 4, 0), wide, high));
    }

    private void KeepPlace()
    {
        if (AppWindow.Presenter is not OverlappedPresenter) return;
        WindowPlace now = new(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height, false);
        if (now != model.Preferences.SearchPlace) model.Preferences = model.Preferences with { SearchPlace = now };
    }

    private void Open()
    {
        if (isShown) return;
        Place();
        (isShown, openedAt) = (true, Environment.TickCount64);
        panel.WasShown();
        field.Text = panel.Engine.Text;
        field.SelectAll();
        AppWindow.Show();
        Activate();
        // The field takes the keyboard each time, once the window has it.
        DispatcherQueue.Later(() => field.Focus(FocusState.Programmatic), "the field of the search");
    }

    private void Hide()
    {
        if (!isShown || isHiding) return;
        isHiding = true;
        try
        {
            isShown = false;
            KeepPlace();
            AppWindow.Hide();
        }
        finally { isHiding = false; }
    }

    // What is in it

    private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    private void Make()
    {
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });

        // Its glass can be taken to move it, as a title bar.
        var handle = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        var head = new Grid { Margin = new(18, 14, 14, 10), ColumnSpacing = 12, ColumnDefinitions = { new() { Width = GridLength.Auto }, new() { Width = new(1, GridUnitType.Star) }, new() { Width = GridLength.Auto }, new() { Width = GridLength.Auto } } };
        var glass = new FontIcon { Glyph = "\uE721", FontSize = 22, Foreground = Brush("TextFillColorSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAccessibilityView(glass, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        handle.Children.Add(glass);
        head.Children.Add(handle);
        field.FontSize = 22;
        field.FontWeight = FontWeights.SemiLight;
        field.PlaceholderText = texts["Search_Placeholder"];
        field.BorderThickness = new(0);
        field.Padding = new(0, 2, 0, 2);
        field.VerticalAlignment = VerticalAlignment.Center;
        // No box: the field is the glass itself.
        foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused", "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused" })
            field.Resources[key] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        field.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
        AutomationProperties.SetName(field, texts["Search_Title"]);
        field.TextChanged += (_, _) => { if (panel.Engine.Text != field.Text) panel.Engine.Text = field.Text; };
        field.TextCompositionStarted += (_, _) => isComposing = true;
        field.TextCompositionEnded += (_, _) => isComposing = false;
        Grid.SetColumn(field, 1);
        head.Children.Add(field);
        Grid.SetColumn(progress, 2);
        progress.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(progress, texts["Search_Looking"]);
        head.Children.Add(progress);
        Grid.SetColumn(serverFilter, 3);
        serverFilter.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        serverFilter.BorderThickness = new(0);
        serverFilter.Foreground = Brush("TextFillColorSecondaryBrush");
        serverFilter.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(serverFilter, texts["Search_ServerFilter"]);
        head.Children.Add(serverFilter);
        root.Children.Add(head);
        SetTitleBar(handle);

        Grid.SetRow(sections, 1);
        root.Children.Add(sections);
        line.Background = Brush("DividerStrokeColorDefaultBrush");
        Grid.SetRow(line, 2);
        root.Children.Add(line);

        list.Content = rows;
        body.Children.Add(list);
        divider.Background = Brush("DividerStrokeColorDefaultBrush");
        Grid.SetColumn(divider, 1);
        body.Children.Add(divider);
        Grid.SetColumn(preview, 2);
        body.Children.Add(preview);
        hint.Foreground = Brush("TextFillColorSecondaryBrush");
        Grid.SetColumnSpan(hint, 3);
        body.Children.Add(hint);
        Grid.SetRow(body, 3);
        root.Children.Add(body);
        Grid.SetRow(footer, 4);
        root.Children.Add(footer);

        root.PreviewKeyDown += KeyPressed;
        // The usual keys of the window do not reach the menus of another.
        root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        Content = root;
    }

    // The keys

    private static bool IsDown(VirtualKey key) => Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void KeyPressed(object sender, KeyRoutedEventArgs e)
    {
        // A word being composed (Japanese, Chinese…) takes its keys first.
        if (isComposing) return;
        var (control, shift) = (IsDown(VirtualKey.Control), IsDown(VirtualKey.Shift));
        switch (e.Key)
        {
            case VirtualKey.Down or VirtualKey.Up:
                var step = e.Key == VirtualKey.Down ? 1 : -1;
                if (control) panel.JumpSection(step); else panel.Move(step);
                break;
            case VirtualKey.Tab when !IsShowingRecents:
                panel.JumpSection(shift ? -1 : 1);
                break;
            case VirtualKey.Enter:
                panel.Activate(secondary: control);
                break;
            case VirtualKey.Escape:
                panel.Escape();
                break;
            case >= VirtualKey.Number0 and <= VirtualKey.Number6 when control && !IsDown(VirtualKey.Menu):
                panel.ToggleSection(e.Key == VirtualKey.Number0 ? null : SearchSections.All[e.Key - VirtualKey.Number1]);
                break;
            case >= VirtualKey.NumberPad0 and <= VirtualKey.NumberPad6 when control:
                panel.ToggleSection(e.Key == VirtualKey.NumberPad0 ? null : SearchSections.All[e.Key - VirtualKey.NumberPad1]);
                break;
            default:
                return;
        }
        e.Handled = true;
        // A recent search chosen, or the field emptied.
        if (isShown && field.Text != panel.Engine.Text) { field.Text = panel.Engine.Text; field.SelectionStart = field.Text.Length; }
    }

    private bool IsShowingRecents => panel.IsShowingRecents;

    private void PanelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(SearchPanelModel.SelectedRow): Trouble.Guard(Choose, "the line chosen in a search"); break;
            case nameof(SearchPanelModel.SelectedRecent) or nameof(SearchPanelModel.Recents): Trouble.Guard(Show, "the recent searches"); break;
        }
    }

    // What is shown

    private SearchQuery Query => panel.Engine.AnsweredQuery ?? panel.Engine.Query;
    /// <summary>Several servers searched: each result says which.</summary>
    private bool NamesServers => panel.Engine.Servers.Count > 1 && panel.Engine.OnlyServer is null;

    private void Show()
    {
        var engine = panel.Engine;
        progress.Visibility = Paint.ShownIf(engine.Results.IsWaitingForAny && engine.Query.IsSearchable);
        ShowServers();
        rows.Children.Clear();
        shown.Clear();
        if (panel.IsShowingRecents) { ShowRecents(); return; }
        sections.Visibility = Paint.ShownIf(engine.Query.IsSearchable);
        if (!engine.Query.IsSearchable) { Hint(texts["Search_TypeMore"]); return; }
        ShowSections();
        var layout = panel.Layout;
        foreach (var (section, lines) in layout.Groups)
        {
            if (engine.OnlySection is null) rows.Children.Add(Heading(section.Title(texts)));
            foreach (var row in lines) rows.Children.Add(shown[row.Id] = row.Result is { } result ? Row(result) : ShowAll(row));
        }
        Hint(layout.Groups.Count == 0 && !engine.Results.IsWaitingForAny ? texts["Search_NoResults"] : null);
        Choose();
    }

    private void Hint(string? text)
    {
        hint.Text = text ?? "";
        hint.Visibility = Paint.ShownIf(text is not null);
        list.Visibility = Paint.ShownIf(text is null || panel.IsShowingRecents);
        if (text is not null) (divider.Visibility, preview.Visibility, footer.Visibility) = (Visibility.Collapsed, Visibility.Collapsed, Visibility.Collapsed);
    }

    private void ShowServers()
    {
        var servers = panel.Engine.Servers;
        serverFilter.Visibility = Paint.ShownIf(servers.Count > 1 && !panel.IsShowingRecents);
        if (servers.Count <= 1) return;
        serverFilter.Content = servers.FirstOrDefault(server => server.Id == panel.Engine.OnlyServer)?.Name ?? texts["Search_AllServers"];
        var menu = new MenuFlyout();
        void Item(string name, Guid? id)
        {
            var item = new MenuFlyoutItem { Text = name };
            item.Click += (_, _) => { panel.Engine.OnlyServer = id; panel.SelectedId = null; };
            menu.Items.Add(item);
        }
        Item(texts["Search_AllServers"], null);
        menu.Items.Add(new MenuFlyoutSeparator());
        foreach (var server in servers) Item(server.Name, server.Id);
        serverFilter.Flyout = menu;
    }

    /// <summary>The sections as a line of words, with what each found.</summary>
    private void ShowSections()
    {
        sections.Children.Clear();
        var (engine, only) = (panel.Engine, panel.Engine.OnlySection);
        var all = SearchSections.All.Sum(section => engine.Results.Results(section, engine.OnlyServer).Count);
        sections.Children.Add(Word(null, texts["Search_All"], all, waiting: false, key: 0));
        foreach (var section in SearchSections.All)
            sections.Children.Add(Word(section, section.Title(texts), engine.Results.Results(section, engine.OnlyServer).Count, engine.Results.IsWaiting(section), (int)section + 1));

        UIElement Word(SearchSection? section, string title, int count, bool waiting, int key)
        {
            var isOn = only == section;
            var words = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            var name = new TextBlock { Text = title, FontWeight = isOn ? FontWeights.SemiBold : FontWeights.Normal };
            name.Foreground = Brush(isOn ? "AccentTextFillColorPrimaryBrush" : count == 0 && section is not null && !waiting ? "TextFillColorTertiaryBrush" : "TextFillColorSecondaryBrush");
            words.Children.Add(name);
            if (waiting) words.Children.Add(new ProgressRing { IsActive = true, Width = 12, Height = 12, VerticalAlignment = VerticalAlignment.Center });
            else if (section is not null && count > 0) words.Children.Add(new TextBlock { Text = $"{count}", Foreground = Brush("TextFillColorTertiaryBrush") });
            var button = new Button { Content = words, Padding = new(6, 2, 6, 3), MinWidth = 0, MinHeight = 0, BorderThickness = new(0), Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
            button.Click += (_, _) => { panel.ShowSection(section); field.Focus(FocusState.Programmatic); };
            ToolTipService.SetToolTip(button, $"Ctrl+{key}");
            AutomationProperties.SetName(button, $"{title}, {count}");
            return button;
        }
    }

    private static TextBlock Heading(string title)
    {
        var heading = new TextBlock { Text = title, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"], FontWeight = FontWeights.SemiBold, Foreground = Brush("TextFillColorSecondaryBrush"), Margin = new(10, 10, 0, 3) };
        AutomationProperties.SetHeadingLevel(heading, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        return heading;
    }

    /// <summary>The words found, set off as everywhere in Wired.</summary>
    private static void Fill(TextBlock block, string text, SearchQuery? query)
    {
        block.Inlines.Clear();
        foreach (var piece in SearchMatcher.Pieces(text, query))
        {
            var run = new Run { Text = piece.Text };
            if (piece.IsFound) (run.FontWeight, run.Foreground) = (FontWeights.Bold, Brush("AccentTextFillColorPrimaryBrush"));
            block.Inlines.Add(run);
        }
    }

    private static string Glyph(SearchTarget target) => target switch
    {
        ServerTarget { Server.IsOnline: true } => "\uE774",
        ServerTarget => "\uE734",
        PersonTarget => "\uE77B",
        ChatTarget { Chat.IsPrivate: true } => "\uE72E",
        ChatTarget => "\uE8BD",
        ChatLineTarget => "\uE8F2",
        MessageTarget => "\uE715",
        PostTarget { Hit.Post: null } => "\uE8A5",
        PostTarget => "\uE97A",
        FileTarget { IsFolder: true } => "\uE8B7",
        _ => "\uE7C3",
    };

    private static FontIcon Icon(SearchTarget target, double size) => new() { Glyph = Glyph(target), FontSize = size, Foreground = Brush("TextFillColorSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center };

    private static string When(DateTimeOffset time) => time.ToLocalTime().ToString("M", System.Globalization.CultureInfo.CurrentCulture) + " " + time.ToLocalTime().ToString("t", System.Globalization.CultureInfo.CurrentCulture);

    /// <summary>A result: what was found, and one short line of who and where.</summary>
    private Border Row(SearchResult result)
    {
        var said = result.Target is ChatLineTarget or MessageTarget { Message: not null };
        var title = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
        Fill(title, said ? result.Excerpt ?? result.Title : result.Title, Query);
        List<string> parts = said ? [result.Title, result.Subtitle] : [result.Subtitle];
        if (NamesServers && result.Section != SearchSection.Servers && !parts.Contains(result.ServerName)) parts.Add(result.ServerName);
        if (result.Date is { } date) parts.Add(When(date));
        var detail = string.Join(" · ", parts.Where(part => part.Length > 0).Distinct());
        var words = new StackPanel { Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(title);
        if (detail.Length > 0) words.Children.Add(new TextBlock { Text = detail, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"], Foreground = Brush("TextFillColorSecondaryBrush"), TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap });
        var grid = new Grid { ColumnSpacing = 10, ColumnDefinitions = { new() { Width = new(24) }, new() { Width = new(1, GridUnitType.Star) } } };
        grid.Children.Add(Icon(result.Target, 15));
        Grid.SetColumn(words, 1);
        grid.Children.Add(words);
        var row = Line(grid, () => panel.Open(result), () => panel.SelectedId = new SearchRow(result.Section, result).Id);
        AutomationProperties.SetName(row, $"{title.Text}, {detail}");
        AutomationProperties.SetHelpText(row, actions.PrimaryTitle(result.Target));
        return row;
    }

    private Border ShowAll(SearchRow row)
    {
        var text = new TextBlock { Text = texts.Format("Search_ShowAll", row.Count), Foreground = Brush("AccentTextFillColorPrimaryBrush") };
        var line = Line(text, () => panel.ShowSection(row.Section), () => panel.ShowSection(row.Section));
        AutomationProperties.SetName(line, text.Text);
        return line;
    }

    /// <summary>A line of the list, without a frame: its ground says it is chosen.</summary>
    private Border Line(UIElement content, Action open, Action choose)
    {
        var line = new Border { Child = content, Padding = new(10, 5, 10, 5), CornerRadius = new(6), Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), IsTabStop = false };
        line.Tapped += (_, _) => { choose(); field.Focus(FocusState.Programmatic); };
        line.DoubleTapped += (_, _) => open();
        return line;
    }

    /// <summary>The chosen line comes into view, with its preview and what Enter does.</summary>
    private void Choose()
    {
        if (panel.IsShowingRecents) return;
        var chosen = panel.SelectedRow;
        foreach (var (id, line) in shown) line.Background = id == chosen?.Id ? Brush("SubtleFillColorSecondaryBrush") : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        if (chosen is not null && shown.TryGetValue(chosen.Id, out var there))
        {
            there.StartBringIntoView(new() { AnimationDesired = false, VerticalAlignmentRatio = 0.5 });
            // The keyboard stays in the field: who listens hears the line chosen.
            if (chosen.Id != announced && AutomationProperties.GetName(there) is { Length: > 0 } name)
                Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.FromElement(field)?.RaiseNotificationEvent(Microsoft.UI.Xaml.Automation.Peers.AutomationNotificationKind.ItemAdded, Microsoft.UI.Xaml.Automation.Peers.AutomationNotificationProcessing.MostRecent, name, "search-choice");
            announced = chosen.Id;
        }
        ShowPreview(chosen?.Result);
        ShowFooter(chosen?.Result);
    }

    private void ShowFooter(SearchResult? result)
    {
        footer.Children.Clear();
        footer.Visibility = Paint.ShownIf(result is not null);
        if (result is null) return;
        if (actions.SecondaryTitle(result.Target) is { } secondary) footer.Children.Add(KeyButton($"Ctrl+{texts["Keys_Enter"]}", secondary, () => panel.Open(result, secondary: true)));
        footer.Children.Add(KeyButton(texts["Keys_Enter"], actions.PrimaryTitle(result.Target), () => panel.Open(result)));
    }

    private static Button KeyButton(string key, string text, Action act)
    {
        var words = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        words.Children.Add(new TextBlock { Text = text, Foreground = Brush("TextFillColorSecondaryBrush") });
        words.Children.Add(new TextBlock { Text = key, Foreground = Brush("TextFillColorTertiaryBrush") });
        var button = new Button { Content = words, Padding = new(8, 3, 8, 4), MinHeight = 0, BorderThickness = new(0), Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), FontSize = 12 };
        button.Click += (_, _) => act();
        AutomationProperties.SetName(button, $"{text}, {key}");
        return button;
    }

    private void ShowPreview(SearchResult? result)
    {
        var turn = ++previewTurn;
        divider.Visibility = preview.Visibility = Paint.ShownIf(result is not null);
        if (result is null) { preview.Content = null; return; }
        actions.Preview(result, about => { if (turn == previewTurn) Trouble.Guard(() => preview.Content = Preview(result, about), "the preview of a result"); });
    }

    private StackPanel Preview(SearchResult result, SearchPreview about)
    {
        var query = Query;
        var stack = new StackPanel { Spacing = 12, Padding = new(16) };
        var head = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Stretch };
        var icon = Icon(result.Target, 30);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        head.Children.Add(icon);
        var title = new TextBlock { Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis, IsTextSelectionEnabled = true };
        Fill(title, about.Title, query);
        head.Children.Add(title);
        head.Children.Add(new TextBlock { Text = about.Place, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"], Foreground = Brush("TextFillColorSecondaryBrush"), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap });
        stack.Children.Add(head);
        if (about.Facts.Count > 0)
        {
            var facts = new Grid { ColumnSpacing = 8, RowSpacing = 4, ColumnDefinitions = { new() { Width = GridLength.Auto }, new() { Width = new(1, GridUnitType.Star) } } };
            foreach (var (name, value) in about.Facts)
            {
                var at = facts.RowDefinitions.Count;
                facts.RowDefinitions.Add(new() { Height = GridLength.Auto });
                var label = new TextBlock { Text = name, Foreground = Brush("TextFillColorSecondaryBrush"), HorizontalAlignment = HorizontalAlignment.Right, FontSize = 13 };
                var text = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, FontSize = 13 };
                Fill(text, value, query);
                Grid.SetRow(label, at);
                Grid.SetRow(text, at);
                Grid.SetColumn(text, 1);
                facts.Children.Add(label);
                facts.Children.Add(text);
            }
            stack.Children.Add(facts);
        }
        foreach (var said in about.Lines)
        {
            var one = new StackPanel { Spacing = 1, Opacity = said.IsFound || about.Lines.Count == 1 ? 1 : 0.5 };
            one.Children.Add(new TextBlock { Text = said.When.Length > 0 ? $"{said.Nick} · {said.When}" : said.Nick, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"], FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13, IsTextSelectionEnabled = said.IsFound, MaxLines = said.IsFound ? 0 : 2, TextTrimming = TextTrimming.CharacterEllipsis };
            Fill(text, said.Text, said.IsFound ? query : null);
            one.Children.Add(text);
            stack.Children.Add(one);
        }
        if (about.Note is { Length: > 0 } note) stack.Children.Add(new TextBlock { Text = note, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"], Foreground = Brush("TextFillColorSecondaryBrush"), TextWrapping = TextWrapping.Wrap });
        return stack;
    }

    // The recent searches, when nothing is typed

    private void ShowRecents()
    {
        sections.Visibility = Visibility.Collapsed;
        (divider.Visibility, preview.Visibility, footer.Visibility) = (Visibility.Collapsed, Visibility.Collapsed, Visibility.Collapsed);
        if (panel.Recents.Count == 0) { Hint(texts["Search_Empty"]); return; }
        Hint(null);
        var top = new Grid { Margin = new(10, 6, 4, 2), ColumnDefinitions = { new() { Width = new(1, GridUnitType.Star) }, new() { Width = GridLength.Auto } } };
        var heading = Heading(texts["Search_Recent"]);
        heading.Margin = new(0, 4, 0, 0);
        top.Children.Add(heading);
        var clear = new Button { Content = texts["Search_Clear"], Padding = new(8, 2, 8, 3), MinHeight = 0, BorderThickness = new(0), Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Foreground = Brush("TextFillColorSecondaryBrush"), FontSize = 12 };
        clear.Click += (_, _) => { panel.ClearRecents(); field.Focus(FocusState.Programmatic); };
        Grid.SetColumn(clear, 1);
        top.Children.Add(clear);
        rows.Children.Add(top);
        for (var index = 0; index < panel.Recents.Count; index++)
        {
            var text = panel.Recents[index];
            var words = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            words.Children.Add(new FontIcon { Glyph = "\uE81C", FontSize = 14, Foreground = Brush("TextFillColorSecondaryBrush") });
            words.Children.Add(new TextBlock { Text = text });
            var line = Line(words, () => Use(text), () => Use(text));
            if (panel.SelectedRecent == index) { line.Background = Brush("SubtleFillColorSecondaryBrush"); line.StartBringIntoView(); }
            AutomationProperties.SetName(line, text);
            rows.Children.Add(line);
        }

        void Use(string text) { panel.UseRecent(text); field.Text = text; field.SelectionStart = text.Length; }
    }

    [LibraryImport("dwmapi.dll")] private static partial int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    [LibraryImport("user32.dll")] private static partial uint GetDpiForWindow(nint window);
}
