using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Views;

/// <summary>A server of the user: where it is, with which account, under which name.</summary>
public sealed partial class ServerEditor : UserControl, ISheet
{
    private readonly Func<ServerDraft, bool> save;
    private bool isTouched, isDone;
    internal ServerDraft Draft { get; }

    private readonly Func<ServerDraft, bool>? connect;

    /// <param name="connect">Without adding it: for one that is new.</param>
    internal ServerEditor(ServerDraft draft, Func<ServerDraft, bool> save, Func<ServerDraft, bool>? connect = null)
    {
        (Draft, this.save, this.connect) = (draft, save, connect);
        InitializeComponent();
        Once.Visibility = OnceAbout.Visibility = Paint.ShownIf(draft.IsNew && connect is not null);
        // The password is never shown again, not even as dots of the right length.
        if (!draft.IsNew) Password.PlaceholderText = Desk.Texts["Draft_PasswordKept"];
        Nick.PlaceholderText = draft.UsualNick.Length > 0 ? Desk.Texts.Format("Draft_UsualNick", draft.UsualNick) : Desk.Texts["Draft_FirstNick"];
        Later.Visibility = Paint.HiddenIf(draft.IsNew);
        if (draft.IsNew) Save.Content = Desk.Texts["Draft_Add"];
        Save.IsEnabled = Once.IsEnabled = draft.IsValid;
        draft.PropertyChanged += (_, _) => { isTouched = true; Save.IsEnabled = Once.IsEnabled = draft.IsValid; };
        if (draft.IsNew) Loaded += (_, _) => Address.Focus(FocusState.Programmatic);
    }

    string ISheet.Title => Desk.Texts[Draft.IsNew ? "Draft_TitleNew" : "Draft_TitleEdit"];
    bool ISheet.HasChanges => isTouched && !isDone;
    public event Action? Done;
    void ISheet.Gone() { }

#pragma warning disable CA1822 // The code made from the XAML calls it on the view.
    private string ProblemText(string? key) => key is null ? "" : Desk.Texts[key];
#pragma warning restore CA1822
    private void PasswordChanged(object sender, RoutedEventArgs e) => Draft.Password = Password.Password;
    private void CancelClicked(object sender, RoutedEventArgs e) { isDone = true; Done?.Invoke(); }
    private void SaveClicked(object sender, RoutedEventArgs e) => End(save);
    private void OnceClicked(object sender, RoutedEventArgs e) => End(connect!);

    private void End(Func<ServerDraft, bool> act)
    {
        if (!act(Draft)) return;
        isDone = true;
        Done?.Invoke();
    }
}

/// <summary>A file or a folder: what the server says of it, and what one may change. The rights of a drop box have a page of their own.</summary>
public sealed partial class FileSheet : UserControl, ISheet
{
    private static readonly string[] Kinds = ["folder", "uploads", "dropbox"];
    private readonly FileDetails details;
    private readonly string title;
    private readonly Wired.Bridge.Rights usual;
    private bool isDone;

    internal FileSheet(FileCard card)
    {
        (details, title) = (card.Details, card.Name);
        InitializeComponent();
        FileName.Text = card.Name;
        Dialogs.Fill(Lines, card.Lines);
        (Comment.Text, Comment.IsReadOnly) = (details.Comment, !details.CanComment);
        Comment.Visibility = Paint.ShownIf(details.CanComment || details.Comment.Length > 0);
        for (var label = 0; label <= 7; label++) Label.Items.Add(Desk.Texts[$"Label_{label}"]);
        (Label.SelectedIndex, Label.IsEnabled) = ((int)Math.Min(details.Label, 7), details.CanLabel);
        Label.Visibility = Paint.ShownIf(details.CanLabel || details.Label > 0);
        foreach (var kind in Kinds) Kind.Items.Add(Desk.Texts[$"File_{kind}"]);
        Kind.SelectedIndex = Array.IndexOf(Kinds, details.Kind);
        Kind.Visibility = KindAbout.Visibility = Paint.ShownIf(details.CanChangeKind);
        Editor.Rights = usual = details.Rights ?? new("", true, true, "", false, false, false, true);
        Kind.Changed += Show;
        Show();
        Save.Visibility = Paint.ShownIf(details.CanChange);
        Dialogs.Say(Shared, details.SharedWarning);
    }

    string ISheet.Title => title;
    bool ISheet.HasChanges => !isDone && details.CanChange && (Written != details.Comment.ReplaceLineEndings("\n") || Label.SelectedIndex != (int)Math.Min(details.Label, 7) || ChosenKind != details.Kind || HasRights && Editor.Rights != usual);
    public event Action? Done;
    void ISheet.Gone() { }

    private string Written => Comment.Text.ReplaceLineEndings("\n");
    private string ChosenKind => Kind.SelectedIndex >= 0 ? Kinds[Kind.SelectedIndex] : details.Kind;
    private bool HasRights => ChosenKind == "dropbox" && (details.Rights is not null || details.CanChangeKind);

    private void Show()
    {
        // One tab alone is nothing to choose from.
        RightsTab.Visibility = Tabs.Visibility = Paint.ShownIf(HasRights);
        if (!HasRights) Tabs.SelectedItem = GeneralTab;
        Editor.IsEnabled = details.CanChangeRights || details.CanChangeKind;
    }

    private void TabChosen(SelectorBar sender, SelectorBarSelectionChangedEventArgs e)
    {
        if (Editor is null) return;
        var isRights = sender.SelectedItem == RightsTab;
        (General.Visibility, Editor.Visibility) = (Paint.HiddenIf(isRights), Paint.ShownIf(isRights));
    }

    private void CancelClicked(object sender, RoutedEventArgs e) { isDone = true; Done?.Invoke(); }
    private void SaveClicked(object sender, RoutedEventArgs e) => Sheets.Wait(Save, Problem, then =>
        details.Save(Written, (uint)Math.Max(0, Label.SelectedIndex), ChosenKind, HasRights ? Editor.Rights : null, then), () => { isDone = true; Done?.Invoke(); });
}

/// <summary>A thread to begin, or a post to change: room to write, beside what one is reading.</summary>
public sealed partial class PostEditor : UserControl, ISheet
{
    private readonly BoardsModel? boards;
    private readonly DraftFiles? files;
    private readonly PostModel? post;
    private readonly List<AttachmentModel> kept = [];

    private void ShowKept() { Kept.ItemsSource = kept.ToArray(); KeptPanel.Visibility = Paint.ShownIf(kept.Count > 0); }
    private void KeptRemoved(object sender, RoutedEventArgs e) { kept.Remove((AttachmentModel)((FrameworkElement)sender).Tag); ShowKept(); Check(); }

    private bool isDone, isWaiting;

    internal PostEditor(BoardsModel boards)
    {
        (this.boards, files) = (boards, boards.NewFiles());
        InitializeComponent();
        Bar.Serve(Body, Sight, Page);
        Complete(boards.NewCompletion());
        Joined.Files = files;
        files.PropertyChanged += (_, _) => Check();
        Save.Content = Desk.Texts["Thread_Publish"];
        Check();
        Warn(boards, () => boards.SelectedBoard?.Path, () => boards.CanAttachToThread);
        Loaded += (_, _) => Subject.Focus(FocusState.Programmatic);
    }

    internal PostEditor(PostModel post)
    {
        (this.post, files) = (post, post.NewFiles());
        InitializeComponent();
        Bar.Serve(Body, Sight, Page);
        Complete(post.NewCompletion());
        Joined.Files = files;
        kept = [.. post.Attachments];
        ShowKept();
        files.PropertyChanged += (_, _) => Check();
        Subject.Visibility = Paint.ShownIf(post.HasSubject);
        (Subject.Text, Body.Text) = (post.Subject, post.EditedText);
        Check();
        Warn(post.Board.Of, () => post.Board.Path, () => post.CanAttach);
        Loaded += (_, _) => Body.Focus(FocusState.Programmatic);
    }

    /// <summary>It may be read elsewhere, or go there: said for as long as it is true, with whether files can go along.</summary>
    private void Warn(BoardsModel of, Func<string?> place, Func<bool> canAttach)
    {
        void Say()
        {
            Dialogs.Say(Notice, of.NoticeOf(place()));
            ToolTipService.SetToolTip(Notice, of.NoticeTipOf(place()));
            var noFiles = of.AttachProblemOf(place());
            (AttachPlace.Visibility, AttachButton.IsEnabled) = (Paint.ShownIf(canAttach() || noFiles is not null), noFiles is null);
            ToolTipService.SetToolTip(AttachPlace, noFiles);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(AttachButton, noFiles ?? "");
        }
        void Heard(object? sender, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName is nameof(BoardsModel.SourceText) or "") Say(); }
        of.PropertyChanged += Heard;
        Unloaded += (_, _) => of.PropertyChanged -= Heard;
        Say();
    }

    private void Complete(NickCompletion completion)
    {
        var nicks = new Controls.NickField(Body, Nicks) { Completion = completion };
        Body.PreviewKeyDown += (_, e) => nicks.Handles(e);
    }

    string ISheet.Title => Desk.Texts[post is null ? "Thread_New" : post.HasSubject ? "PostDialog_Thread" : "PostDialog_Post"];
    private string Written => Body.Text.ReplaceLineEndings("\n");
    bool ISheet.HasChanges => !isDone && (post is null ? Subject.Text.Trim().Length > 0 || Body.Text.Trim().Length > 0 || files!.HasAny : files!.HasAny || kept.Count != post.Attachments.Count || Subject.Text != post.Subject || Written != post.EditedText.ReplaceLineEndings("\n"));
    public event Action? Done;
    /// <summary>Given up: the copies made of the photos go too.</summary>
    void ISheet.Gone() => files?.Clear();

    private void Changed(object sender, TextChangedEventArgs e) => Check();
    private void Check() => Save.IsEnabled = !isWaiting && Subject.Text.Trim().Length > 0 && (Body.Text.Trim().Length > 0 || files is { HasAny: true } || kept.Count > 0) && files is not { IsSettled: false };
    private async void AttachClicked(object sender, RoutedEventArgs e) => files!.Add(await Desk.PickFiles(), problem => Dialogs.Say(Problem, problem));
    private void CancelClicked(object sender, RoutedEventArgs e) { isDone = true; Done?.Invoke(); }

    /// <summary>The window stays until the server took the text: refused, it is still there.</summary>
    private async void SaveClicked(object sender, RoutedEventArgs e)
    {
        if (boards?.PublishQuestionOf(boards.SelectedBoard?.Path, Send) is not { } question) { Send(); return; }
        Save.IsEnabled = false;
        var answer = await new ConfirmDialog(question.Title, question.Text, question.Button) { XamlRoot = XamlRoot, RequestedTheme = ActualTheme }.ShowAsync();
        Check();
        if (answer == ContentDialogResult.Primary) question.Accept();
    }

    private void Send()
    {
        // A server that has to ask another one takes its time: the button says what it does.
        var (word, isAfar) = (Save.Content, (boards ?? post!.Board.Of).AttachProblemOf(boards is null ? post!.Board.Path : boards.SelectedBoard?.Path) is not null);
        if (isAfar) Save.Content = Desk.Texts["Linked_Publishing"];
        isWaiting = true;
        Sheets.Wait(Save, Problem, then =>
        {
            void Answered(string? problem) { (isWaiting, Save.Content) = (false, word); then(problem); }
            if (post is not null) post.Edit(Subject.Text, Written, Answered, [.. kept.Select(file => file.Source)], files); else boards!.Start(Subject.Text, Written, files!, Answered);
        }, () => { isDone = true; Done?.Invoke(); });
    }
}

/// <summary>A picture or a text, large. A file of the server is only looked at: it is never handed to another program.</summary>
public sealed partial class PictureView : UserControl, ISheet
{
    /// <summary>Enough to know what it is. A text of several megabytes would hold the window.</summary>
    private const int LongestText = 100_000;
    private readonly string title;
    private Action fetch;
    private readonly FilesModel? files;
    private readonly IReadOnlyList<FileModel> around = [];
    private int at;

    internal PictureView(AttachmentModel picture)
    {
        (title, fetch) = (picture.Name, () => picture.Save(Desk.Downloads));
        InitializeComponent();
        picture.ShowWhole(async data => Show(data is null ? null : await Paint.Picture(data, 1_600), picture.Detail));
    }

    /// <summary>It is there already: nothing more is asked to its site.</summary>
    internal PictureView(WebPicture picture)
    {
        (title, fetch) = (picture.Host, () => { });
        InitializeComponent();
        Save.Visibility = Visibility.Collapsed;
        async void Draw() => Show(picture.Data is { } data ? await Paint.Picture(data, 1_600) : null, Desk.Texts["Preview_None"]);
        Draw();
    }

    /// <summary>One file, and those beside it, one after the other.</summary>
    internal PictureView(FilesModel files, FileModel file)
    {
        (title, fetch, this.files, around) = (file.Name, () => { }, files, files.Around(file));
        InitializeComponent();
        at = Math.Max(0, around.ToList().IndexOf(file));
        Before.Visibility = After.Visibility = Paint.ShownIf(around.Count > 1);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Windows.System.VirtualKey.Left or Windows.System.VirtualKey.Right) || around.Count < 2) return;
            e.Handled = true;
            Go(e.Key == Windows.System.VirtualKey.Left ? -1 : 1);
        };
        Look();
    }

    private void BeforeClicked(object sender, RoutedEventArgs e) => Go(-1);
    private void AfterClicked(object sender, RoutedEventArgs e) => Go(1);

    private void Go(int by)
    {
        if (at + by < 0 || at + by >= around.Count) return;
        at += by;
        Look();
    }

    private void Look()
    {
        var file = around[at];
        fetch = () => files!.Download([file], Desk.Downloads);
        (Before.IsEnabled, After.IsEnabled) = (at > 0, at + 1 < around.Count);
        Which.Text = around.Count > 1 ? Desk.Texts.Format("Picture_Which", file.Name, at + 1, around.Count) : file.Name;
        (Coming.IsActive, Picture.Source, Page.Visibility, Frame.Visibility) = (true, null, Visibility.Collapsed, Visibility.Visible);
        (Sheets.Visibility, Stage.Visibility) = (Visibility.Collapsed, Visibility.Collapsed);
        Leaves.Children.Clear();
        Quiet();
        Dialogs.Say(Problem, null);
        files!.Preview(file, async (data, problem) =>
        {
            // One has gone on to the next meanwhile.
            if (around[at] != file) return;
            if (data is not null && file.IsDocument) { await ShowDocument(file, data); return; }
            if (data is not null && file.PlayedAs is { } kind)
            {
                // From the memory: nothing is written, and nothing starts by itself.
                var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                await stream.WriteAsync(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(data));
                stream.Seek(0);
                if (around[at] != file || isGone) { stream.Dispose(); return; }
                Coming.IsActive = false;
#pragma warning disable CA1031 // Some editions of Windows have no player: the rest of this page must do without.
                try
                {
                    var player = new MediaPlayerElement { AreTransportControlsEnabled = true, AutoPlay = false, Source = Windows.Media.Core.MediaSource.CreateFromStream(stream, kind) };
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(player, Desk.Texts["Picture_Player"]);
                    (Stage.Child, Stage.Visibility, Frame.Visibility) = (player, Visibility.Visible, Visibility.Collapsed);
                }
                catch (Exception) { stream.Dispose(); Show(null, Desk.Texts["Preview_None"]); }
#pragma warning restore CA1031
                return;
            }
            if (data is not null && !file.IsPicture)
            {
                Coming.IsActive = false;
                var text = System.Text.Encoding.UTF8.GetString(data, 0, Math.Min(data.Length, LongestText));
                (Words.Text, Page.Visibility, Frame.Visibility) = (data.Length > LongestText ? text + "…" : text, Visibility.Visible, Visibility.Collapsed);
                Page.ChangeView(null, 0, null, disableAnimation: true);
                return;
            }
            var picture = data is null ? null : await Paint.Picture(data, 1_600);
            if (around[at] == file) Show(picture, problem ?? Desk.Texts["Preview_None"]);
        });
    }

    private bool isGone;

    private void Quiet()
    {
        if (Stage.Child is not MediaPlayerElement player) return;
        var former = player.Source as Windows.Media.Core.MediaSource;
        (player.Source, Stage.Child) = (null, null);
        former?.Dispose();
    }

    /// <summary>The first pages, drawn by Windows: enough to know what it is.</summary>
    private async Task ShowDocument(FileModel file, byte[] data)
    {
        const int most = 20;
        try
        {
            using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            await stream.WriteAsync(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(data));
            var document = await Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(stream);
            for (uint number = 0; number < Math.Min(most, document.PageCount); number++)
            {
                using var page = document.GetPage(number);
                using var drawn = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                // A page may say that it is a kilometre high.
                var (width, height) = (Math.Clamp(page.Size.Width, 1, 20_000), Math.Clamp(page.Size.Height, 1, 20_000));
                var wide = (uint)Math.Clamp(Math.Min(1_400, 4_000 * width / height), 1, 1_400);
                await page.RenderToStreamAsync(drawn, new() { DestinationWidth = wide });
                drawn.Seek(0);
                var image = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage();
                await image.SetSourceAsync(drawn);
                if (around[at] != file || isGone) return;
                (Coming.IsActive, Sheets.Visibility, Frame.Visibility) = (false, Visibility.Visible, Visibility.Collapsed);
                Leaves.Children.Add(new Image { Source = image, MaxWidth = 900, Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform });
            }
            if (document.PageCount > most) Leaves.Children.Add(new TextBlock { Text = Desk.Texts.Format("Preview_MorePages", most, document.PageCount), Style = (Style)Application.Current.Resources["QuietText"], HorizontalAlignment = HorizontalAlignment.Center });
        }
#pragma warning disable CA1031 // The file is someone else's: damaged, or locked by a password, it says so.
        catch (Exception)
#pragma warning restore CA1031
        {
            if (around[at] == file) Show(null, Desk.Texts["Preview_None"]);
        }
    }

    private void Show(Microsoft.UI.Xaml.Media.ImageSource? image, string problem)
    {
        Coming.IsActive = false;
        Picture.Source = image;
        Dialogs.Say(Problem, image is null ? problem : null);
    }

    string ISheet.Title => title;
    bool ISheet.HasChanges => false;
    public event Action? Done;
    void ISheet.Gone() { isGone = true; Quiet(); }

    private void FrameSizeChanged(object sender, SizeChangedEventArgs e) => (Picture.MaxWidth, Picture.MaxHeight) = (e.NewSize.Width, e.NewSize.Height);
    private void CancelClicked(object sender, RoutedEventArgs e) => Done?.Invoke();
    private void SaveClicked(object sender, RoutedEventArgs e) { fetch(); Done?.Invoke(); }
}

internal static class Sheets
{
    /// <summary>The window stays until the server did it: refused, what was written is still there.</summary>
    public static void Wait(Button button, TextBlock place, Action<Action<string?>> ask, Action done)
    {
        button.IsEnabled = false;
        Dialogs.Say(place, null);
        ask(problem =>
        {
            button.IsEnabled = true;
            Dialogs.Say(place, problem);
            if (problem is null) done();
        });
    }
}
