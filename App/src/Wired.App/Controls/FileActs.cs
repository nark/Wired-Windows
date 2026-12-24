using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.ApplicationModel.DataTransfer.DragDrop;
using VirtualKey = Windows.System.VirtualKey;
using Wired.Desktop.Views;
using Wired.ViewModels;

namespace Wired.Desktop.Controls;

/// <summary>What the mouse holds, from the files of a server, as long as it holds it.</summary>
internal static class Dragging
{
    public static Held? Now { get; set; }

    /// <summary>The keys of the Explorer: Alt, or Ctrl and Shift, for a link. Ctrl alone copies, which the servers do not.</summary>
    public static (bool IsLink, bool IsCopy) Wanted(DragDropModifiers keys)
    {
        var (isControl, isShift) = (keys.HasFlag(DragDropModifiers.Control), keys.HasFlag(DragDropModifiers.Shift));
        return (keys.HasFlag(DragDropModifiers.Alt) || isControl && isShift, isControl && !isShift);
    }

    /// <summary>Says, beside the mouse, what would become of it on that folder. False: nothing.</summary>
    public static bool Weigh(DragEventArgs e, FilesModel files, FileModel folder)
    {
        Drop drop;
        if (Now is { } held)
        {
            var (isLink, isCopy) = Wanted(e.Modifiers);
            drop = isCopy ? new(Desk.Texts["Drop_NoCopy"], false) : files.Weigh(held, folder, isLink);
            e.AcceptedOperation = !drop.IsPossible ? DataPackageOperation.None : isLink ? DataPackageOperation.Link : DataPackageOperation.Move;
        }
        else if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            drop = files.WeighUpload(folder);
            e.AcceptedOperation = drop.IsPossible ? DataPackageOperation.Copy : DataPackageOperation.None;
        }
        else return false;
        e.Handled = true;
        (e.DragUIOverride.Caption, e.DragUIOverride.IsCaptionVisible, e.DragUIOverride.IsGlyphVisible) = (drop.Text, true, true);
        return drop.IsPossible;
    }

    public static async void Drop(DragEventArgs e, FilesModel files, FileModel folder, Action<string?> refused)
    {
        e.Handled = true;
        if (Now is { } held)
        {
            var (isLink, isCopy) = Wanted(e.Modifiers);
            Now = null;
            if (!isCopy) files.Take(held, folder, isLink, refused);
            return;
        }
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var waiting = e.GetDeferral();
        try { files.Upload([.. (await e.DataView.GetStorageItemsAsync()).Select(item => item.Path).Where(path => path.Length > 0)], folder); }
        finally { waiting.Complete(); }
    }
}

/// <summary>Opens what the mouse waits over, as the Explorer does.</summary>
internal sealed class Spring
{
    private readonly DispatcherQueueTimer timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
    private object? over;
    private Action? open;

    public Spring()
    {
        (timer.Interval, timer.IsRepeating) = (TimeSpan.FromSeconds(0.9), false);
        timer.Tick += (_, _) => { var action = open; open = null; if (action is not null) Trouble.Guard(action, "a folder opened by waiting over it"); };
    }

    public void Over(object? what, Action? action)
    {
        if (Equals(over, what)) return;
        (over, open) = (what, action);
        timer.Stop();
        if (action is not null) timer.Start();
    }

    public void Leave() => Over(null, null);
}

/// <summary>What one does in a list of files, whether it is a column or the whole page: choosing, the keys, the menu, and what is dragged from it and to it.</summary>
internal sealed class FileActs
{
    private readonly FilesView page;
    private readonly ListView list;
    private readonly FrameworkElement mark;
    private readonly Func<object?, FileModel?> fileOf;
    private readonly Func<FileModel?> background;
    private readonly Action<IReadOnlyList<FileModel>> choose;
    private readonly Func<IReadOnlyList<FileModel>> chosen;
    private readonly Spring spring = new();
    private readonly TypeAhead typed = new(TimeProvider.System);
    private SelectorItem? target;
    private bool isShowing;

    public FileActs(FilesView page, ListView list, FrameworkElement mark, Func<object?, FileModel?> fileOf, Func<FileModel?> background, Action<IReadOnlyList<FileModel>> choose, Func<IReadOnlyList<FileModel>> chosen)
    {
        (this.page, this.list, this.mark, this.fileOf, this.background, this.choose, this.chosen) = (page, list, mark, fileOf, background, choose, chosen);
        list.SelectionChanged += (_, _) => { if (!isShowing) choose(Chosen); };
        list.GotFocus += (_, _) => page.Used(list);
        list.PreviewKeyDown += KeyDown;
        list.CharacterReceived += Typed;
        list.DoubleTapped += (_, e) => { if (Under(e.OriginalSource) is { } file) page.Open(file); };
        list.Tapped += (_, e) => { if (Row(e.OriginalSource) is null && !IsPart(e.OriginalSource)) { list.SelectedItems.Clear(); choose([]); list.Focus(FocusState.Pointer); page.Used(list); } };
        list.ContextRequested += MenuRequested;
        list.DragItemsStarting += Starting;
        list.DragItemsCompleted += (_, _) => { Dragging.Now = null; Clear(); };
        list.DragOver += Over;
        list.DragLeave += (_, _) => Clear();
        list.Drop += Dropped;
    }

    public List<FileModel> Chosen => [.. list.SelectedItems.Select(fileOf).OfType<FileModel>()];

    /// <summary>What the model says is chosen: after the list was read again, or when something was chosen elsewhere.</summary>
    public void ShowChosen()
    {
        var wanted = chosen().ToHashSet();
        if (wanted.SetEquals(Chosen)) return;
        isShowing = true;
        try
        {
            for (var at = list.SelectedItems.Count - 1; at >= 0; at--) if (fileOf(list.SelectedItems[at]) is not { } file || !wanted.Contains(file)) list.SelectedItems.RemoveAt(at);
            var there = Chosen.ToHashSet();
            foreach (var item in list.Items) if (fileOf(item) is { } file && wanted.Contains(file) && !there.Contains(file)) list.SelectedItems.Add(item);
        }
        finally { isShowing = false; }
    }

    // What is under the mouse

    private static SelectorItem? Row(object source)
    {
        for (var element = source as DependencyObject; element is not null; element = VisualTreeHelper.GetParent(element)) if (element is SelectorItem row) return row;
        return null;
    }

    /// <summary>The bar at the side is no background.</summary>
    private static bool IsPart(object source)
    {
        for (var element = source as DependencyObject; element is not null and not ListView; element = VisualTreeHelper.GetParent(element)) if (element is ScrollBar or ButtonBase) return true;
        return false;
    }

    private FileModel? Under(object source) => Row(source) is { } row ? fileOf(row.Content) : null;

    // The keys

    private void KeyDown(object sender, KeyRoutedEventArgs e)
    {
        var (chosen, isAlt, isControl) = (Chosen, Keys.IsDown(VirtualKey.Menu), Keys.IsDown(VirtualKey.Control));
        if (page.Files is not { } files || Keys.IsDown(VirtualKey.Shift) || isControl) return;
        switch (e.Key)
        {
            case VirtualKey.Left when isAlt: files.GoBack(); break;
            case VirtualKey.Right when isAlt: files.GoForward(); break;
            case VirtualKey.Up when isAlt: files.GoUp(); break;
            case VirtualKey.Enter when isAlt && chosen is [{ CanLook: true } one]: page.Look(one); break;
            case VirtualKey.Left when !isAlt: if (!page.Step(list, -1)) return; break;
            case VirtualKey.Right when !isAlt: if (!page.Step(list, 1)) return; break;
            case VirtualKey.Enter when chosen.Count > 0: if (chosen is [var only]) page.Open(only); else page.Fetch(chosen); break;
            // In the middle of a name, it is a letter.
            case VirtualKey.Space when !typed.IsTyping && chosen.Find(file => file.CanPreview) is { } seen: page.Preview(seen); break;
            case VirtualKey.Back: files.GoUp(); break;
            case VirtualKey.F5: files.Reload(); break;
            case VirtualKey.F2 when chosen is [{ CanRename: true } renamed]: page.Rename(renamed); break;
            case VirtualKey.Delete when chosen.Count > 0 && chosen.TrueForAll(file => file.CanDelete): page.Delete(chosen); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Typed(UIElement sender, CharacterReceivedRoutedEventArgs e)
    {
        if (Keys.IsDown(VirtualKey.Control) || Keys.IsDown(VirtualKey.Menu) || e.Character == ' ' && !typed.IsTyping) return;
        var at = typed.Find(e.Character, [.. list.Items.Select(item => fileOf(item)?.Name ?? "")], list.SelectedIndex);
        if (at < 0) return;
        e.Handled = true;
        list.SelectedIndex = at;
        Show(list.Items[at]);
    }

    /// <summary>In view, and under the keyboard.</summary>
    public void Show(object item)
    {
        list.ScrollIntoView(item);
        list.DispatcherQueue.Later(() => (list.ContainerFromItem(item) as SelectorItem)?.Focus(FocusState.Keyboard), "a row brought into view", DispatcherQueuePriority.Low);
    }

    // The menu

    /// <summary>About all that is chosen, or the row alone when it is not part of it; beside the rows, about the folder.</summary>
    private void MenuRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        e.Handled = true;
        // By the keyboard, the row the list made; by the mouse, what is under it.
        var file = Under(e.OriginalSource);
        if (file is not null && !Chosen.Contains(file)) { list.SelectedItems.Clear(); list.SelectedItems.Add(Row(e.OriginalSource)!.Content); }
        var menu = page.Menu(file is null ? [] : Chosen, file is { IsFolder: true } ? file : background());
        if (menu.Items.Count == 0) return;
        if (e.TryGetPosition(list, out var place)) menu.ShowAt(list, place); else menu.ShowAt(e.OriginalSource as FrameworkElement ?? list);
    }

    // Dragging

    private void Starting(object sender, DragItemsStartingEventArgs e)
    {
        List<FileModel> taken = [.. e.Items.Select(fileOf).OfType<FileModel>()];
        if (page.Files is not { } files || taken.Count == 0) { e.Cancel = true; return; }
        Dragging.Now = files.Hold(taken);
        e.Data.RequestedOperation = DataPackageOperation.Move | DataPackageOperation.Link | DataPackageOperation.Copy;
        e.Data.Properties.Title = taken.Count == 1 ? taken[0].Name : Desk.Texts.Format("Drag_Many", taken.Count);
        e.Data.SetData("Wired.Files", e.Data.Properties.Title);
        PromisedFiles.Offer(e.Data, files, Dragging.Now.Files);
    }

    private (FileModel? Folder, SelectorItem? Row) Goal(DragEventArgs e)
    {
        foreach (var element in VisualTreeHelper.FindElementsInHostCoordinates(e.GetPosition(null), list))
            if (element is SelectorItem row) return fileOf(row.Content) is { IsFolder: true } folder ? (folder, row) : (background(), null);
        return (background(), null);
    }

    private void Over(object sender, DragEventArgs e)
    {
        if (page.Files is not { } files || Goal(e) is not ({ } folder, var row)) return;
        var isPossible = Dragging.Weigh(e, files, folder);
        Point(isPossible ? row : null, isPossible && row is null);
        // Refused here, it may be for something further in.
        spring.Over(row is null ? null : folder.Path, row is null ? null : () => page.OpenByWaiting(folder));
        page.Near(e);
    }

    private void Point(SelectorItem? row, bool isWhole)
    {
        mark.Visibility = Paint.ShownIf(isWhole);
        if (target == row) return;
        target?.ClearValue(Control.BackgroundProperty);
        target = row;
        if (row is not null) row.Background = (Brush)Application.Current.Resources["AccentFillColorTertiaryBrush"];
    }

    private void Clear() { Point(null, false); spring.Leave(); }

    private void Dropped(object sender, DragEventArgs e)
    {
        var goal = Goal(e).Folder;
        Clear();
        if (page.Files is { } files && goal is { } folder) Dragging.Drop(e, files, folder, page.Refused);
    }
}
