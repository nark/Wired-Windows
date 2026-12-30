using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.System;
using Wired.ViewModels;

namespace Wired.Desktop.Controls;

/// <summary>Where one writes, in a chat, to someone, or under a thread. Enter sends, Shift+Enter goes to the next line.</summary>
public sealed partial class ComposerView : UserControl
{
    private IComposer? source;
    private Command? command;

    public ComposerView()
    {
        InitializeComponent();
        Bar.Serve(Input, Sight, Page);
        nicks = new(Input, Nicks);
    }

    private readonly NickField nicks;

    private void EmojiClicked(object sender, RoutedEventArgs e) => EmojiPicker.Ask(EmojiButton, emoji => WritingBar.InsertIn(Input, emoji), stays: true);

    /// <summary>Files let go anywhere on the page are joined to what one writes. The mark shows it.</summary>
    internal void TakeDrops()
    {
        // Its page is only known once it is in it.
        void Found(object sender, RoutedEventArgs e) { Loaded -= Found; if (Parent is Grid page) TakeDrops(page); }
        Loaded += Found;
    }

    private void TakeDrops(Grid page)
    {
        var mark = new Border { Margin = new(6), CornerRadius = new(8), BorderThickness = new(3), BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentFillColorDefaultBrush"], IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        Grid.SetRowSpan(mark, 9);
        Grid.SetColumnSpan(mark, 9);
        page.Children.Add(mark);
        // Without a ground, nothing is under the mouse between two messages.
        page.Background ??= new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        page.AllowDrop = true;
        page.DragOver += (_, e) =>
        {
            if (e.Handled || !CanAttach || Dragging.Now is not null || !e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            (e.AcceptedOperation, e.Handled) = (DataPackageOperation.Copy, true);
            (e.DragUIOverride.Caption, e.DragUIOverride.IsCaptionVisible) = (Desk.Texts["Drop_Join"], true);
            mark.Visibility = Visibility.Visible;
        };
        page.DragLeave += (_, _) => mark.Visibility = Visibility.Collapsed;
        page.Drop += async (_, e) => { mark.Visibility = Visibility.Collapsed; if (Dragging.Now is null) await Take(e.DataView); };
    }

    private bool CanAttach => source is { CanAttach: true };

    public IComposer? Source
    {
        get => source;
        set
        {
            if (source == value) return;
            if (source is not null) source.PropertyChanged -= SourceChanged;
            if (command is not null) command.CanExecuteChanged -= CommandChanged;
            source = value;
            command = source?.Send;
            Joined.Files = source?.Files;
            nicks.Completion = source?.Completion;
            // A post is longer than a message, and may have a shape.
            Bar.See(isSeen: false);
            Bar.Visibility = Paint.ShownIf(source is BoardsModel);
            EmojiButton.Visibility = Paint.HiddenIf(source is BoardsModel);
            if (source is not null) source.PropertyChanged += SourceChanged;
            if (command is not null) command.CanExecuteChanged += CommandChanged;
            Show();
        }
    }

    private string Draft { get => source?.Draft ?? ""; set { if (source is not null) source.Draft = value; } }
    private bool CanWrite => source is { CanWrite: true };
    private string? Wrong => source?.SendProblem;

    private void SourceChanged(object? sender, PropertyChangedEventArgs e) => Show();
    private void CommandChanged(object? sender, EventArgs e) => Show();

    private void Show()
    {
        // The field uses its own line ends: writing the same text again would move the cursor.
        if (Input.Text.ReplaceLineEndings("\n") != Draft)
        {
            Input.Text = Draft;
            Input.SelectionStart = Input.Text.Length;
        }
        Input.PlaceholderText = source?.Placeholder ?? "";
        // Someone may leave while they are written to: the text stays in sight, and in one's hands.
        Input.IsReadOnly = !CanWrite;
        Input.IsEnabled = CanWrite || Draft.Length > 0;
        Button.IsEnabled = command?.CanExecute(null) == true;
        (Problem.Text, Problem.Visibility) = (Wrong ?? "", Paint.Shown(Wrong));
        (Notice.Text, Notice.Visibility) = (source?.Notice ?? "", Paint.Shown(source?.Notice));
        var noFiles = source?.AttachProblem;
        (AttachPlace.Visibility, AttachButton.IsEnabled) = (Paint.ShownIf(CanAttach || noFiles is not null), noFiles is null);
        ToolTipService.SetToolTip(AttachPlace, noFiles);
        AutomationProperties.SetHelpText(AttachButton, noFiles ?? "");
        EmojiButton.IsEnabled = Bar.IsEnabled = CanWrite;
        var isSending = source is { IsSending: true };
        (Sending.IsActive, SendSymbol.Visibility) = (isSending, Paint.HiddenIf(isSending));
        AutomationProperties.SetName(Button, Desk.Texts[isSending ? "Composer_Sending" : "Composer_SendName"]);
        var suggestions = (source as ChatModel)?.Suggestions ?? [];
        if (!ReferenceEquals(Commands.ItemsSource, suggestions))
        {
            Commands.ItemsSource = suggestions;
            Commands.SelectedIndex = suggestions.Count > 0 ? 0 : -1;
        }
        Commands.Visibility = Paint.ShownIf(suggestions.Count > 0);
    }

    private void InputChanged(object sender, TextChangedEventArgs e) => Draft = Input.Text.ReplaceLineEndings("\n");
    // Files: chosen, dropped, or pasted. A picture that was only copied becomes a file first.

    private async void AttachClicked(object sender, RoutedEventArgs e)
    {
        // What one was writing to when the window of Windows opened, whatever is on screen when it closes.
        var asked = source;
        asked?.Attach(await Desk.PickFiles());
    }

    private async void InputPaste(object sender, TextControlPasteEventArgs e)
    {
        var pasted = Clipboard.GetContent();
        if (!CanAttach || pasted.Contains(StandardDataFormats.Text) || !pasted.Contains(StandardDataFormats.StorageItems) && !pasted.Contains(StandardDataFormats.Bitmap)) return;
        e.Handled = true;
        await Take(pasted);
    }

    private async Task Take(DataPackageView view)
    {
        if (source is not { CanAttach: true } talk) return;
        try
        {
            if (view.Contains(StandardDataFormats.StorageItems)) talk.Attach((await view.GetStorageItemsAsync()).OfType<StorageFile>().Select(file => file.Path).Where(path => path.Length > 0));
            else if (view.Contains(StandardDataFormats.Bitmap))
            {
                using var copied = await (await view.GetBitmapAsync()).OpenReadAsync();
                using var picture = await (await BitmapDecoder.CreateAsync(copied)).GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
                var path = Path.Combine(DraftFiles.NewFolder(), $"{DateTime.Now:yyyy-MM-dd HH.mm.ss}.png");
                using (var file = File.Create(path))
                {
                    var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, file.AsRandomAccessStream());
                    encoder.SetSoftwareBitmap(picture);
                    await encoder.FlushAsync();
                }
                talk.Attach([path]);
            }
        }
#pragma warning disable CA1031 // The clipboard belongs to other programs, which may give anything, or nothing any more.
        catch (Exception) { }
#pragma warning restore CA1031
    }

    private void SendClicked(object sender, RoutedEventArgs e) { Send(); Input.Focus(FocusState.Programmatic); }

    private void Send()
    {
        Draft = Input.Text.ReplaceLineEndings("\n");
        if (command?.CanExecute(null) == true) command.Execute(null);
    }

    private void Choose(CommandSuggestion suggestion)
    {
        Draft = suggestion.Completed;
        Input.Focus(FocusState.Programmatic);
        Input.SelectionStart = Input.Text.Length;
    }

    private void CommandClicked(object sender, ItemClickEventArgs e) { if (e.ClickedItem is CommandSuggestion suggestion) Choose(suggestion); }

    /// <summary>Enter that ends the word of an input method never comes here.</summary>
    private void InputKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (Commands.Visibility == Visibility.Visible && Commands.Items.Count > 0)
        {
            switch (e.Key)
            {
                case VirtualKey.Up or VirtualKey.Down:
                    e.Handled = true;
                    var count = Commands.Items.Count;
                    Commands.SelectedIndex = (Commands.SelectedIndex + (e.Key == VirtualKey.Down ? 1 : count - 1)) % count;
                    Commands.ScrollIntoView(Commands.SelectedItem);
                    return;
                case VirtualKey.Tab when !Keys.IsDown(VirtualKey.Shift):
                case VirtualKey.Enter when Commands.SelectedItem is CommandSuggestion { } chosen && chosen.Completed != Draft:
                    if (Commands.SelectedItem is not CommandSuggestion suggestion) break;
                    e.Handled = true;
                    Choose(suggestion);
                    return;
                case VirtualKey.Escape:
                    e.Handled = true;
                    Commands.Visibility = Visibility.Collapsed;
                    return;
            }
        }
        if (nicks.Handles(e)) return;
        if (e.Key is VirtualKey.Up or VirtualKey.Down && Keys.IsDown(VirtualKey.Control) && !Keys.IsDown(VirtualKey.Shift))
        {
            e.Handled = true;
            Draft = Input.Text.ReplaceLineEndings("\n");
            if (source?.Recall(e.Key == VirtualKey.Up) == true) Input.SelectionStart = Input.Text.Length;
            return;
        }
        if (e.Key != VirtualKey.Enter || Keys.IsDown(VirtualKey.Shift)) return;
        e.Handled = true;
        Send();
    }

    internal void FocusInput() => Input.Focus(FocusState.Programmatic);
}
