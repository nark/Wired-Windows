using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Wired.ViewModels;

namespace Wired.Desktop.Controls;

public sealed partial class LineTemplates : DataTemplateSelector
{
    public DataTemplate? Their { get; set; }
    public DataTemplate? Own { get; set; }
    public DataTemplate? Action { get; set; }
    public DataTemplate? Notice { get; set; }
    public DataTemplate? Day { get; set; }
    public DataTemplate? Unread { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => item is not Line line ? null : line.Kind switch
    {
        LineKind.Message => line.IsOwn ? Own : Their,
        LineKind.Action => Action,
        LineKind.Day => Day,
        LineKind.Unread => Unread,
        _ => Notice,
    };

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}

/// <summary>What comes after the first words of a message that shares something: a card, or words.</summary>
public sealed partial class PartTemplates : DataTemplateSelector
{
    public DataTemplate? Card { get; set; }
    public DataTemplate? Words { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => item is SharedCard ? Card : Words;
    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}

/// <summary>The outline of a bubble: round, but tighter where it touches the one before or after it.</summary>
public static class Bubble
{
    private const double Round = 16, Joined = 5;
    public static CornerRadius Their(bool joinsAbove, bool joinsBelow) => new(joinsAbove ? Joined : Round, Round, Round, joinsBelow ? Joined : Round);
    public static CornerRadius Own(bool joinsAbove, bool joinsBelow) => new(Round, joinsAbove ? Joined : Round, joinsBelow ? Joined : Round, Round);
    public static Thickness Gap(bool joinsAbove) => new(0, joinsAbove ? 2 : 10, 0, 0);
    public static Visibility MayReact(ReactionsModel? reactions) => Paint.ShownIf(reactions is not null);
    public static Visibility HasBubble(bool hasText, bool isLargeEmoji) => hasText && !isLargeEmoji ? Visibility.Visible : Visibility.Collapsed;
}

/// <summary>What was said, with the last at the foot. When the view follows the end is decided by <see cref="EndFollower"/>.</summary>
public sealed partial class TranscriptView : UserControl
{
    private readonly EndFollower follower = new();
    private Transcript? transcript;
    private ServerPalette? palette;
    private ScrollViewer? scroller;
    private long touchedUntil;
    private bool isHeld;

    public TranscriptView()
    {
        InitializeComponent();
        List.Loaded += (_, _) => Attach();
        List.LayoutUpdated += (_, _) => Follow();
        ActualThemeChanged += (_, _) => Colour();
    }

    public ServerPalette? Palette { get => palette; set { palette = value; Colour(); } }

    private void Colour()
    {
        if (palette is null) return;
        ((SolidColorBrush)Resources["OwnFill"]).Color = Paint.Own(palette);
        ((SolidColorBrush)Resources["OwnInk"]).Color = Paint.OwnInk;
    }

    public Transcript? Transcript
    {
        get => transcript;
        set
        {
            if (transcript == value) return;
            var former = transcript;
            if (former is not null) { former.Added -= Added; former.WantedChanged -= GoToWanted; former.MentionsChanged -= MentionsChanged; }
            transcript = value;
            // The wheel was for the former one: what the list does now, it does by itself.
            (touchedUntil, isHeld) = (0, false);
            if (transcript is not null) { transcript.Added += Added; transcript.WantedChanged += GoToWanted; transcript.MentionsChanged += MentionsChanged; }
            follower.GoToEnd();
            ShowMentions();
            List.ItemsSource = transcript?.Lines;
            // Out of the list first: it goes back to its last page without being drawn again.
            former?.Rest();
            Follow();
            GoToWanted();
        }
    }

    /// <summary>One that was found: in view, and asked for again until the rows around it are measured.</summary>
    private void GoToWanted()
    {
        if (transcript is not { Wanted: { } wanted } shown) return;
        follower.ReadBack();
        void Go(int tries)
        {
            if (transcript != shown || shown.Wanted != wanted) return;
            if (tries == 6) { shown.Wanted = null; if (List.ContainerFromItem(wanted) is ListViewItem row) row.Focus(FocusState.Programmatic); return; }
            List.ScrollIntoView(wanted, ScrollIntoViewAlignment.Leading);
            DispatcherQueue.Later(() => Go(tries + 1), "a message that was found", Microsoft.UI.Dispatching.DispatcherQueuePriority.Low);
        }
        Go(0);
    }

    // The messages that name the user, until they have been in view

    private void NextMentionClicked(object sender, RoutedEventArgs e) => transcript?.GoToMention();
    private void MentionsChanged() { ShowMentions(); See(); }

    private void ShowMentions()
    {
        var count = transcript?.MentionsToSee.Count ?? 0;
        NextMention.Visibility = Paint.ShownIf(count > 0);
        MentionCount.Text = $"@ {count}";
        AutomationProperties.SetName(NextMention, Desk.Texts.Format("Transcript_MentionCount", count));
    }

    /// <summary>Those that are in view now. Seldom any: nothing is looked for then.</summary>
    private void See()
    {
        if (transcript is not { MentionsToSee.Count: > 0 } shown || List.ItemsPanelRoot is not ItemsStackPanel { FirstVisibleIndex: >= 0 and var first, LastVisibleIndex: var last }) return;
        foreach (var line in shown.MentionsToSee.ToList()) if (shown.Lines.IndexOf(line) is var at && at >= first && at <= last) shown.Seen(line);
    }

    // What was said before. It comes by itself when one goes up; the button is for who goes there by the keyboard, or sees it first.

    private bool isLoading;
    private void OlderClicked(object sender, RoutedEventArgs e) => LoadOlder();

    private void LoadOlder()
    {
        if (isLoading || transcript is not { CanLoadOlder: true } shown) return;
        isLoading = true;
        // Not from here: the list may be telling that it has just measured its rows.
        DispatcherQueue.Later(() =>
        {
            if (transcript != shown) { isLoading = false; return; }
            var anchor = Anchor();
            shown.LoadOlder();
            DispatcherQueue.Later(() =>
            {
                isLoading = false;
                if (transcript != shown) return;
                // The panel keeps what is under the eyes. Checked, now that the new lines are measured.
                if (anchor is not null && !follower.IsFollowing && !IsSeen(anchor)) List.ScrollIntoView(anchor, ScrollIntoViewAlignment.Leading);
                Follow();
            }, "older messages, measured", Microsoft.UI.Dispatching.DispatcherQueuePriority.Low);
        }, "older messages");
    }

    /// <summary>The first line in view of someone who reads back. Not a heading: it may go with the lines above it.</summary>
    private Line? Anchor() => follower.IsFollowing || transcript is not { } shown || List.ItemsPanelRoot is not ItemsStackPanel { FirstVisibleIndex: >= 0 and var first } ? null
        : shown.Lines.Skip(first).FirstOrDefault(line => line.Kind != LineKind.Day);

    /// <summary>For the trials of the screens.</summary>
    internal bool IsSeen(Line line) => transcript?.Lines.IndexOf(line) is >= 0 and var place && List.ItemsPanelRoot is ItemsStackPanel panel && place >= panel.FirstVisibleIndex && place <= panel.LastVisibleIndex;

    /// <summary>How far the end is, for the trials of the screens.</summary>
    internal double DistanceToEnd => scroller is null ? 0 : scroller.ScrollableHeight - scroller.VerticalOffset;
    internal void ScrollBackForTrial() { touchedUntil = Environment.TickCount64 + 1_000; scroller?.ChangeView(null, 0, null, disableAnimation: true); }

    private void Attach()
    {
        if (scroller is not null || TopList.Find(List) is not { } found) return;
        scroller = found;
        scroller.ViewChanged += (_, _) => Follow();
        // What the hand of the user does: the list moves by itself too, when its rows are measured.
        scroller.DirectManipulationStarted += (_, _) => isHeld = true;
        scroller.DirectManipulationCompleted += (_, _) => { isHeld = false; Touched(); };
        List.AddHandler(PointerWheelChangedEvent, new PointerEventHandler((_, _) => Touched()), handledEventsToo: true);
        List.AddHandler(PointerPressedEvent, new PointerEventHandler((_, e) => { if (IsOnBar(e.OriginalSource)) isHeld = true; }), handledEventsToo: true);
        PointerEventHandler released = (_, _) => { if (isHeld) { isHeld = false; Touched(); } };
        List.AddHandler(PointerReleasedEvent, released, handledEventsToo: true);
        List.AddHandler(PointerCaptureLostEvent, released, handledEventsToo: true);
        Follow();
    }

    private void Touched() => touchedUntil = Environment.TickCount64 + 500;

    private static bool IsOnBar(object source)
    {
        for (var element = source as DependencyObject; element is not null; element = VisualTreeHelper.GetParent(element)) if (element is ScrollBar) return true;
        return false;
    }

    private void Follow()
    {
        if (scroller is null) return;
        if (follower.Moved(scroller.VerticalOffset, scroller.ScrollableHeight, isHeld || Environment.TickCount64 < touchedUntil))
            scroller.ChangeView(null, scroller.ScrollableHeight, null, disableAnimation: true);
        if (transcript is { } shown)
        {
            shown.IsReadingBack = !follower.IsFollowing;
            var hasOlder = Paint.ShownIf(shown.CanLoadOlder);
            if (Older.Visibility != hasOlder) Older.Visibility = hasOlder;
            // Only the hand of the user goes up to read; the list may be there for a moment, while it measures its rows.
            var comesToTop = !follower.IsFollowing && scroller.VerticalOffset < scroller.ViewportHeight && (isHeld || Environment.TickCount64 < touchedUntil);
            var isShort = shown.FillsItself && shown.Lines.Count > 0 && scroller.ViewportHeight > 0 && scroller.ScrollableHeight <= 0;
            if ((comesToTop || isShort) && !isLoading && shown.CanLoadOlder) LoadOlder();
            See();
        }
        var (down, news) = (Paint.HiddenIf(follower.IsFollowing), Paint.ShownIf(follower.HasNews));
        // Only when they change: each change is a layout, which comes back here.
        if (Down.Visibility != down) Down.Visibility = down;
        if (News.Visibility != news) News.Visibility = news;
        if (News.Value == follower.Unseen) return;
        News.Value = follower.Unseen;
        AutomationProperties.SetName(Down, follower.HasNews ? Desk.Texts.Format("Transcript_DownNew", follower.Unseen) : Desk.Texts["Transcript_DownPlain"]);
    }

    private void Added(Line line)
    {
        follower.Added(line.IsOwn, line.Said is not null);
        Follow();
        // Said aloud when it comes, by the screen readers that wish it.
        if (line.IsOwn || line.Said is null) return;
        FrameworkElementAutomationPeer.FromElement(List)?.RaiseNotificationEvent(AutomationNotificationKind.ItemAdded, AutomationNotificationProcessing.ImportantMostRecent, line.Spoken, "wired.message");
    }

    private void DownClicked(object sender, RoutedEventArgs e)
    {
        follower.GoToEnd();
        Follow();
        List.Focus(FocusState.Programmatic);
    }

    /// <summary>Each line says who, when and what, even where the name is not written.</summary>
    private void ContainerChanging(ListViewBase sender, ContainerContentChangingEventArgs e)
    {
        if (e.Item is Line line) AutomationProperties.SetName(e.ItemContainer, line.Spoken);
        // The way to react shows beside the message under the mouse, or the one the keyboard is on. A row serves for many messages.
        var row = e.ItemContainer;
        row.PointerEntered -= RowEntered; row.PointerExited -= RowLeft; row.GotFocus -= RowFocused; row.LostFocus -= RowFocused;
        row.PointerEntered += RowEntered; row.PointerExited += RowLeft; row.GotFocus += RowFocused; row.LostFocus += RowFocused;
        ShowTools(row, isShown: false);
    }

    private void RowEntered(object sender, PointerRoutedEventArgs e) => ShowTools((SelectorItem)sender, isShown: true);
    private void RowLeft(object sender, PointerRoutedEventArgs e) => ShowTools((SelectorItem)sender, isShown: false);
    private void RowFocused(object sender, RoutedEventArgs e) => ShowTools((SelectorItem)sender, ((SelectorItem)sender).FocusState == FocusState.Keyboard);

    private static void ShowTools(SelectorItem row, bool isShown)
    {
        if ((row.ContentTemplateRoot as FrameworkElement)?.FindName("React") is not Button tool) return;
        var isUseful = isShown && row.Content is Line { Reactions.CanReact: true };
        (tool.Opacity, tool.IsHitTestVisible) = (isUseful ? 1 : 0, isUseful);
    }

    private void ReactClicked(object sender, RoutedEventArgs e) { if (sender is Button { Tag: Line { Reactions: { } reactions } } tool) ReactionsBar.Ask(tool, reactions); }

    private void ListKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.Up or VirtualKey.Down or VirtualKey.PageUp or VirtualKey.PageDown or VirtualKey.Home or VirtualKey.End) Touched();
        if (e.Key == VirtualKey.R && !Keys.IsDown(VirtualKey.Control) && FocusManager.GetFocusedElement(XamlRoot) is ListViewItem { Content: Line { Reactions: { CanReact: true } answered } } at)
        {
            e.Handled = true;
            ReactionsBar.Ask(at, answered);
            return;
        }
        if (e.Key != VirtualKey.C || !Keys.IsDown(VirtualKey.Control) || (FocusManager.GetFocusedElement(XamlRoot) as ListViewItem)?.Content is not Line line) return;
        e.Handled = true;
        Desk.Copy(line.Text);
    }

    /// <summary>For what the page knows of who wrote the line.</summary>
    internal event Action<MenuFlyout, Line>? MenuFilled;

    private void MenuOpening(object? sender, object e)
    {
        var menu = (MenuFlyout)sender!;
        menu.Items.Clear();
        var target = menu.Target;
        DependencyObject? element = target;
        while (element is not null and not ListViewItem) element = VisualTreeHelper.GetParent(element);
        if (element is not ListViewItem { Content: Line line } row) return;
        // What is selected, or the whole message.
        var selected = (target as TextBlock)?.SelectedText;
        void Item(string key, string glyph, Action action)
        {
            var item = new MenuFlyoutItem { Text = Desk.Texts[key], Icon = new FontIcon { Glyph = glyph } };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        if (line.Reactions is { CanReact: true } reactions) Item("LineMenu_React", "\uE76E", () => ReactionsBar.Ask(row, reactions));
        // Said rather than left out: one would look for it elsewhere.
        else if (line.Reactions is not null) menu.Items.Add(new MenuFlyoutItem { Text = Desk.Texts["LineMenu_ReactNot"], Icon = new FontIcon { Glyph = "\uE76E" }, IsEnabled = false });
        if (line.HasText) Item("LineMenu_Copy", "\uE8C8", () => Desk.Copy(string.IsNullOrEmpty(selected) ? line.Text : selected));
        MenuFilled?.Invoke(menu, line);
        // A picture alone, in a private message of one's own: nothing to do with it from here.
        if (menu.Items.Count == 0) DispatcherQueue.Later(menu.Hide, "an empty menu");
    }
}
