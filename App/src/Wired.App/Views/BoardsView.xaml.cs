using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wired.Desktop.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Views;

public sealed partial class BoardsView : UserControl
{
    private ServerModel? server;

    internal event Action<BoardsModel>? NewAsked;
    internal ITexts? Texts { get; set; }

    private readonly DispatcherQueueTimer writing;

    public BoardsView()
    {
        InitializeComponent();
        PostList.GotFocus += PostTouched;
        Composer.TakeDrops();
        writing = DispatcherQueue.CreateTimer();
        (writing.Interval, writing.IsRepeating) = (TimeSpan.FromSeconds(0.6), false);
        writing.Tick += (_, _) => Trouble.Guard(() => { if (Search.Text.Trim().Length > 2) Boards?.Find(Search.Text); }, "a search being typed");
    }

    /// <summary>Ctrl+F.</summary>
    internal void FocusSearch() => Search.Focus(FocusState.Keyboard);

    internal BoardsModel? Boards => server?.Boards;
    internal ListView Posts => PostList;

    // From the menus

    /// <summary>The post the keyboard was on last, in the thread shown.</summary>
    private PostModel? touched;
    private void PostTouched(object sender, RoutedEventArgs e) => touched = (e.OriginalSource as ListViewItem)?.Content as PostModel ?? (e.OriginalSource as FrameworkElement)?.DataContext as PostModel ?? touched;
    /// <summary>That one, or the first of the thread.</summary>
    internal PostModel? Touched => Boards is { } boards && touched is not null && boards.Posts.Contains(touched) ? touched : Boards?.Posts.FirstOrDefault();
    internal void Reply() => Composer.FocusInput();
    internal void Quote() { if (Boards is { CanReply: true } boards && Touched is { } post) { boards.Quote(post); Composer.FocusInput(); } }

    internal ServerModel? Server
    {
        get => server;
        set
        {
            if (server == value) return;
            if (server is not null) { server.Boards.PropertyChanged -= BoardsChanged; server.Boards.OwnReplyShown -= ShowEnd; server.Boards.OwnThreadShown -= ShowThread; server.Boards.Opened -= Opened; server.Boards.Answered -= Answered; server.Boards.PublishAsked -= Publish; }
            server = value;
            if (server is not null) { server.Boards.PropertyChanged += BoardsChanged; server.Boards.OwnReplyShown += ShowEnd; server.Boards.OwnThreadShown += ShowThread; server.Boards.Opened += Opened; server.Boards.Answered += Answered; server.Boards.PublishAsked += Publish; }
            Search.Text = Boards?.Search ?? "";
            Bindings.Update();
            Composer.Source = Boards;
            Choose();
        }
    }

    private void BoardsChanged(object? sender, PropertyChangedEventArgs e) { if (e.PropertyName is nameof(BoardsModel.SelectedBoard) or nameof(BoardsModel.SelectedThread) or "") Choose(); }

    private void Choose()
    {
        BoardList.SelectedItem = Boards?.SelectedBoard;
        ThreadList.SelectedItem = Boards?.SelectedThread;
    }

    private void BoardChosen(object sender, SelectionChangedEventArgs e) 
    {
        if (Boards is null || BoardList.SelectedItem is not BoardModel chosen) return;
        // A title is passed by: what is read stays, and stays the chosen one. The keyboard is on the title all the same.
        if (chosen.IsShareRoot) DispatcherQueue.Later(Choose, "a title of the boards"); else Boards.SelectedBoard = chosen;
    }
    private void ThreadChosen(object sender, SelectionChangedEventArgs e) { if (Boards is not null && ThreadList.SelectedItem is ThreadModel chosen) Boards.SelectedThread = chosen; }
    private void BackToBoards(object sender, RoutedEventArgs e) { if (Boards is not null) Boards.SelectedBoard = null; }
    private void BackToThreads(object sender, RoutedEventArgs e) { if (Boards is not null) Boards.SelectedThread = null; }
    private void NewClicked(object sender, RoutedEventArgs e) { if (Boards is not null) NewAsked?.Invoke(Boards); }

    private void SearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs e) { writing.Stop(); Boards?.Find(e.QueryText); }
    private void SearchChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs e) 
    {
        writing.Stop();
        if (sender.Text.Length == 0) { if (Boards is { IsSearching: true }) Boards.Find(""); }
        else if (e.Reason == AutoSuggestionBoxTextChangeReason.UserInput) writing.Start();
    }
    private void HitClicked(object sender, ItemClickEventArgs e) { if (e.ClickedItem is HitModel hit) Boards?.Open(hit); }

    private void HitMenuOpening(object? sender, object e) => Fill(sender, (item, target) =>
    {
        if (target.DataContext is not HitModel hit || Boards is not { } boards) return;
        item("HitMenu_Open", true, () => boards.Open(hit));
        item("ThreadMenu_Unread", boards.IsHitUnread(hit) == false, () => boards.SetUnread(hit, isUnread: true));
        item("ThreadMenu_Read", boards.IsHitUnread(hit) == true, () => boards.SetUnread(hit, isUnread: false));
        item("LineMenu_Copy", true, () => Desk.Copy(hit.Snippet));
    });

    internal event Action<PublishQuestion>? PublishAsked;
    private void Publish(PublishQuestion question) => PublishAsked?.Invoke(question);
    internal event Action<ServerModel, Concerned>? ReportAsked;
    private void Report(ServerModel here, Concerned person) => ReportAsked?.Invoke(here, person);
    internal event Action<PostModel>? EditAsked;
    internal event Action<PostModel>? DeleteAsked;

    private void AllReadClicked(object sender, RoutedEventArgs e) => Boards?.MarkAllRead();

#pragma warning disable CA1822 // The code made from the XAML calls it on the view.
    private void PostShown(ListViewBase sender, ContainerContentChangingEventArgs e) { if (!e.InRecycleQueue && e.Item is PostModel post) post.Show(); }
#pragma warning restore CA1822

    private static void Fill(object? sender, Action<Action<string, bool, Action>, FrameworkElement> fill)
    {
        var menu = (MenuFlyout)sender!;
        menu.Items.Clear();
        fill((key, isShown, action) =>
        {
            if (!isShown) return;
            var item = new MenuFlyoutItem { Text = Desk.Texts[key] };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }, menu.Target);
    }

    // Talking about a thread or a post in a chat

    internal event Action<ServerModel, SharedItem>? ChatAboutAsked;

    /// <summary>"Chat…" and "Copy Link", at the top of a menu, apart from the rest.</summary>
    private void Share(object? sender, SharedItem item)
    {
        var (menu, at) = ((MenuFlyout)sender!, 0);
        if (server is not { } here) return;
        void Item(string key, Action action)
        {
            var made = new MenuFlyoutItem { Text = Desk.Texts[key] };
            made.Click += (_, _) => action();
            menu.Items.Insert(at++, made);
        }
        if (here.IsOnline) Item("Chat_ActionMenu", () => ChatAboutAsked?.Invoke(here, item));
        Item("Chat_CopyLink", () => Desk.Copy(here.LinkTo(item.Link)));
        if (menu.Items.Count > at) menu.Items.Insert(at, new MenuFlyoutSeparator());
    }

    private void ChatThreadClicked(object sender, RoutedEventArgs e) { if (server is { } here && Boards?.SelectedThread is { } thread) ChatAboutAsked?.Invoke(here, SharedItem.Of(thread)); }
    private void ChatPostClicked(object sender, RoutedEventArgs e) { if (server is { } here && ((FrameworkElement)sender).Tag is PostModel post) ChatAboutAsked?.Invoke(here, SharedItem.Of(post)); }

    private void PostMenuOpening(object? sender, object e) => Fill(sender, (item, target) =>
    {
        if (target.DataContext is not PostModel post) return;
        // From the text itself, or from the button beside it.
        var part = (target as TextBlock)?.SelectedText is { Length: > 0 } here ? here : SelectedIn(PostList.ContainerFromItem(post));
        item("PostMenu_QuotePart", Boards is { CanReply: true } && part.Length > 0, () => { Boards?.Quote(post, part); Composer.FocusInput(); });
        item("PostMenu_Quote", Boards is { CanReply: true }, () => { Boards?.Quote(post); Composer.FocusInput(); });
        item("PostMenu_React", post.Reactions.CanReact, () => ReactionsBar.Ask(target, post.Reactions));
        item("LineMenu_Copy", true, () => Desk.Copy(part.Length > 0 ? part : post.EditedText));
        item("PostMenu_Edit", post.CanEdit, () => EditAsked?.Invoke(post));
        item(post.HasSubject ? "PostMenu_DeleteThread" : "PostMenu_Delete", post.CanDelete, () => DeleteAsked?.Invoke(post));
        Share(sender, SharedItem.Of(post));
        if (server is { } on) PersonActs.Add((MenuFlyout)sender!, on, on.About(post), Report);
    });

    internal event Action<BoardsModel, BoardModel?, string>? BoardAsked;
    internal event Action<BoardsModel, ThreadModel>? MoveThreadAsked;

    private void BoardMenuOpening(object? sender, object e) => Fill(sender, (item, target) =>
    {
        if (target.DataContext is not BoardModel board || Boards is not { } boards) return;
        item("BoardMenu_EditSmart", board.IsSmart, () => BoardAsked?.Invoke(boards, board, "smart"));
        item("BoardMenu_RemoveSmart", board.IsSmart, () => BoardAsked?.Invoke(boards, board, "forget"));
        item("BoardMenu_NewSmart", board is { IsSmart: false, IsShareRoot: false }, () => BoardAsked?.Invoke(boards, null, "smart"));
        item("BoardMenu_Read", boards.HasUnreadIn(board), () => boards.SetUnread(board, isUnread: false));
        item("BoardMenu_Unread", boards.HasReadIn(board), () => boards.SetUnread(board, isUnread: true));
        if (board.IsSmart) return;
        item("Boards_AllReadItem", !board.IsShareRoot, boards.MarkAllRead);
        item("BoardMenu_New", boards.CanCreateBoard && !board.IsShared, () => BoardAsked?.Invoke(boards, null, "new"));
        item("BoardMenu_Rename", boards.CanRenameBoard(board), () => BoardAsked?.Invoke(boards, board, "rename"));
        item("BoardMenu_Move", boards.CanMoveBoard(board), () => BoardAsked?.Invoke(boards, board, "move"));
        item("BoardMenu_Rights", boards.CanSeeRightsOf(board), () => BoardAsked?.Invoke(boards, board, "rights"));
        item("BoardMenu_Share", boards.CanShare(board), () => BoardAsked?.Invoke(boards, board, "share"));
        item(board.IsShared ? "BoardMenu_Hide" : "BoardMenu_Delete", boards.CanDeleteBoard(board), () => BoardAsked?.Invoke(boards, board, "delete"));
    });

    private void AddOpening(object? sender, object e) => Fill(sender, (item, _) =>
    {
        if (Boards is not { } boards) return;
        item("BoardMenu_New", boards.CanCreateBoard, () => BoardAsked?.Invoke(boards, null, "new"));
        item("BoardMenu_NewSmart", true, () => BoardAsked?.Invoke(boards, null, "smart"));
    });

    private void OrderOpening(object? sender, object e)
    {
        var menu = (MenuFlyout)sender!;
        menu.Items.Clear();
        if (Boards is not { } boards) return;
        foreach (var order in Enum.GetValues<ThreadOrder>())
        {
            var item = new RadioMenuFlyoutItem { Text = Desk.Texts[$"Order_{order}"], IsChecked = boards.Order == order, GroupName = "order" };
            item.Click += (_, _) => boards.Order = order;
            menu.Items.Add(item);
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        var reversed = new ToggleMenuFlyoutItem { Text = Desk.Texts["Boards_Reversed"], IsChecked = boards.IsOrderReversed };
        reversed.Click += (_, _) => boards.IsOrderReversed = !boards.IsOrderReversed;
        menu.Items.Add(reversed);
    }

    private void ThreadMenuOpening(object? sender, object e) => Fill(sender, (item, target) =>
    {
        if (target.DataContext is not ThreadModel thread) return;
        item("ThreadMenu_Read", thread.IsUnread, () => Boards?.SetUnread(thread, isUnread: false));
        item("ThreadMenu_Unread", !thread.IsUnread, () => Boards?.SetUnread(thread, isUnread: true));
        if (Boards is { } boards)
        {
            item("ThreadMenu_Edit", boards.CanEditThread(thread), () => boards.WithFirstPost(thread, post => EditAsked?.Invoke(post)));
            item("ThreadMenu_Move", boards.CanMoveThread(thread), () => MoveThreadAsked?.Invoke(Boards!, thread));
            item("PostMenu_DeleteThread", boards.CanDeleteThread(thread), () => DeleteThreadAsked?.Invoke(boards, thread));
        }
        Share(sender, SharedItem.Of(thread));
        if (server is { } on) PersonActs.Add((MenuFlyout)sender!, on, on.About(thread), Report);
    });

    internal event Action<BoardsModel, ThreadModel>? DeleteThreadAsked;

    /// <summary>Twice: to answer.</summary>
    private void ThreadDoubleTapped(object sender, Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e) { if (Boards is { CanReply: true } && (e.OriginalSource as FrameworkElement)?.DataContext is ThreadModel) Composer.FocusInput(); }

    private void FoldClicked(object sender, RoutedEventArgs e) { if (((FrameworkElement)sender).Tag is BoardModel board) Boards?.Fold(board, !board.IsFolded); }

    private void SectionTapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        // Its buttons do what they say.
        for (var at = e.OriginalSource as DependencyObject; at is not null && !ReferenceEquals(at, sender); at = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(at)) if (at is Button) return;
        if (((FrameworkElement)sender).DataContext is BoardModel { HasInside: true } board) Boards?.Fold(board, !board.IsFolded);
    }

    /// <summary>The arrows to the sides fold and unfold, as in the Explorer.</summary>
    private void BoardKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key is not (Windows.System.VirtualKey.Left or Windows.System.VirtualKey.Right) || ((e.OriginalSource as ListViewItem)?.Content ?? BoardList.SelectedItem) is not BoardModel { HasInside: true } board) return;
        e.Handled = true;
        Boards?.Fold(board, e.Key == Windows.System.VirtualKey.Left);
    }

    private static string SelectedIn(DependencyObject? parent)
    {
        if (parent is TextBlock { SelectedText: { Length: > 0 } text }) return text;
        for (var index = 0; parent is not null && index < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(parent); index++) if (SelectedIn(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(parent, index)) is { Length: > 0 } found) return found;
        return "";
    }

    // Dragging: a thread on a board, a board in another or out of all of them, a smart one among the others

    private object? held;
    private Microsoft.UI.Xaml.Controls.Primitives.SelectorItem? pointed;

    private void ThreadTaken(object sender, DragItemsStartingEventArgs e) { if (Boards is { } boards && e.Items is [ThreadModel thread] && boards.CanMoveThread(thread)) Take(e, thread, thread.Subject); else e.Cancel = true; }
    private void BoardTaken(object sender, DragItemsStartingEventArgs e) { if (Boards is { } boards && e.Items is [BoardModel board] && (board.IsSmart || boards.CanMoveBoard(board))) Take(e, board, board.Name); else e.Cancel = true; }

    private void Take(DragItemsStartingEventArgs e, object what, string name)
    {
        held = what;
        e.Data.SetText(name);
        e.Data.RequestedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Move;
    }

    private void LetGo(ListViewBase sender, DragItemsCompletedEventArgs e) { held = null; Point(null); }
    private void OutOfBoards(object sender, DragEventArgs e) => Point(null);

    private void Point(Microsoft.UI.Xaml.Controls.Primitives.SelectorItem? row)
    {
        if (pointed == row) return;
        pointed?.ClearValue(Control.BackgroundProperty);
        pointed = row;
        if (row is not null) row.Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentFillColorTertiaryBrush"];
    }

    /// <summary>What would become of what is held, over that row or over none. Null: nothing.</summary>
    private (string Caption, Action Act)? Weigh(BoardModel? over)
    {
        if (Boards is not { } boards) return null;
        void Refused(string? problem) { if (problem is not null) server?.Say(problem); }
        return held switch
        {
            ThreadModel thread when over is { IsSmart: false, IsShared: false } && over.Path != thread.Summary.Board => (Desk.Texts.Format("Drop_ThreadTo", over.Name), () => boards.Move(thread, over.Path, Refused)),
            BoardModel { Smart: { } moved } when over?.Smart is { } other && other.Id != moved.Id => (Desk.Texts["Drop_Before"], () => boards.Put(moved, other)),
            BoardModel { IsSmart: false } board when over is { IsSmart: false } && boards.PlacesFor(board).Contains(over.Path) => (Desk.Texts.Format("Drop_BoardTo", over.Name), () => boards.Move(board, over.Path, Refused)),
            BoardModel { IsSmart: false } board when over is null && board.Parent.Length > 0 => (Desk.Texts["Drop_BoardRoot"], () => boards.Move(board, "", Refused)),
            _ => null,
        };
    }

    private Microsoft.UI.Xaml.Controls.Primitives.SelectorItem? RowUnder(DragEventArgs e) => Microsoft.UI.Xaml.Media.VisualTreeHelper.FindElementsInHostCoordinates(e.GetPosition(null), BoardList).OfType<Microsoft.UI.Xaml.Controls.Primitives.SelectorItem>().FirstOrDefault();

    private void OverBoards(object sender, DragEventArgs e)
    {
        if (held is null) return;
        e.Handled = true;
        var row = RowUnder(e);
        var goal = Weigh(row?.Content as BoardModel);
        Point(goal is null ? null : row);
        e.AcceptedOperation = goal is null ? Windows.ApplicationModel.DataTransfer.DataPackageOperation.None : Windows.ApplicationModel.DataTransfer.DataPackageOperation.Move;
        if (goal is { } known) (e.DragUIOverride.Caption, e.DragUIOverride.IsCaptionVisible) = (known.Caption, true);
    }

    private void DroppedOnBoards(object sender, DragEventArgs e)
    {
        if (held is null) return;
        e.Handled = true;
        var goal = Weigh(RowUnder(e)?.Content as BoardModel);
        held = null;
        Point(null);
        goal?.Act();
    }

    // Where one begins to read

    private ScrollViewer? scroller;

    private void Opened(PostModel? wanted)
    {
        if (wanted is null) { ShowEnd(); return; }
        Go(wanted, 0);
        // Asked again once the posts above are measured.
        void Go(PostModel post, int tries)
        {
            if (!PostList.Items.Contains(post)) return;
            PostList.ScrollIntoView(post, ScrollIntoViewAlignment.Leading);
            if (tries < 5) DispatcherQueue.Later(() => Go(post, tries + 1), "the post that was found", DispatcherQueuePriority.Low);
        }
    }

    /// <summary>Who is at the end follows. Who reads back is left where they are.</summary>
    private void Answered()
    {
        scroller ??= TopList.Find(PostList);
        if (scroller is null || scroller.ScrollableHeight - scroller.VerticalOffset < 40) ShowEnd();
    }

    /// <summary>One's own new thread, whole: once the list has made its row.</summary>
    private void ShowThread(ThreadModel thread) => DispatcherQueue.Later(() => { if (ThreadList.Items.Contains(thread)) ThreadList.ScrollIntoView(thread); }, "one's own thread", Microsoft.UI.Dispatching.DispatcherQueuePriority.Low);

    /// <summary>What one has just written is brought into view. Asked again once the posts are measured: the first time, the list does not know its height.</summary>
    private void ShowEnd()
    {
        var tries = 0;
        void Go()
        {
            if (PostList.Items.Count == 0) return;
            PostList.ScrollIntoView(PostList.Items[^1], ScrollIntoViewAlignment.Leading);
            if (++tries < 5) DispatcherQueue.Later(Go, "the last post", Microsoft.UI.Dispatching.DispatcherQueuePriority.Low);
        }
        Go();
    }
}
