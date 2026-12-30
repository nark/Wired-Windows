using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Views;

public sealed partial class TrustDialog : ContentDialog
{
    internal TrustQuestion Question { get; }

    internal TrustDialog(TrustQuestion question)
    {
        Question = question;
        InitializeComponent();
        if (!question.CanAccept) SecondaryButtonText = "";
    }
}

public sealed partial class ForgetDialog : ContentDialog
{
    internal ForgetDialog(string title)
    {
        InitializeComponent();
        Title = title;
    }
}

public sealed partial class RemoveDialog : ContentDialog
{
    internal RemoveDialog(string title)
    {
        InitializeComponent();
        Title = title;
    }
}

public sealed partial class RemoveTalkDialog : ContentDialog
{
    internal RemoveTalkDialog(string title)
    {
        InitializeComponent();
        Title = title;
    }
}

public sealed partial class TopicDialog : ContentDialog
{
    internal string Text => Topic.Text.ReplaceLineEndings("\n").Trim();

    internal TopicDialog(ChatModel chat)
    {
        InitializeComponent();
        Title = chat.Name;
        (Topic.Text, By.Text) = (chat.Topic, chat.TopicBy);
        By.Visibility = Paint.Shown(chat.TopicBy);
        if (chat.CanSetTopic) return;
        Topic.IsReadOnly = true;
        PrimaryButtonText = "";
        DefaultButton = ContentDialogButton.Close;
    }
}

public sealed partial class PersonDialog : ContentDialog
{
    internal PersonDialog(PersonCard card) : this(card.Nick, card.Lines) => Picture.Portrait = card.Portrait;

    private PersonDialog(string name, IReadOnlyList<KeyValuePair<string, string>> lines)
    {
        InitializeComponent();
        Nick.Text = name;
        Dialogs.Fill(Lines, lines);
    }
}

public sealed partial class RecipientDialog : ContentDialog
{
    private readonly Func<string, IReadOnlyList<Recipient>> find;
    internal Recipient? Chosen { get; private set; }

    internal RecipientDialog(ConversationsModel messages) : this(messages.Recipients) { }

    internal RecipientDialog(ChatModel chat) : this(chat.Guests) => (Title, PrimaryButtonText) = (Desk.Texts["Guest_Title"], Desk.Texts["Guest_Button"]);

    private RecipientDialog(Func<string, IReadOnlyList<Recipient>> find)
    {
        this.find = find;
        InitializeComponent();
        Fill();
    }

    private void Fill()
    {
        var found = find(Search.Text);
        People.ItemsSource = found;
        Nobody.Visibility = Paint.ShownIf(found.Count == 0);
        if (Search.Text.Trim().Length > 0 && found.Count > 0) People.SelectedIndex = 0;
    }

    private void SearchChanged(object sender, TextChangedEventArgs e) => Fill();
    private void PersonChosen(object sender, SelectionChangedEventArgs e) => IsPrimaryButtonEnabled = (Chosen = People.SelectedItem as Recipient) is not null;
    private void PersonDoubleTapped(object sender, Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e) { if (Chosen is not null) { IsDone = true; Hide(); } }
    /// <summary>Chosen by a double click rather than by the button.</summary>
    internal bool IsDone { get; private set; }
}

public sealed partial class ModerationDialog : ContentDialog
{
    private readonly ModerationAct act;

    internal ModerationDialog(ModerationAct act)
    {
        this.act = act;
        InitializeComponent();
        (Title, PrimaryButtonText, Explanation.Text) = (act.Title, act.Button, act.Explanation);
        End.Visibility = Paint.ShownIf(act.HasLength);
    }

    private void DoClicked(ContentDialog sender, ContentDialogButtonClickEventArgs e) =>
        Dialogs.Wait(e, Problem, then => act.Do(Reason.Text, End.End, then));
}

public sealed partial class PasswordDialog : ContentDialog
{
    private readonly ServerModel server;

    internal PasswordDialog(ServerModel server)
    {
        this.server = server;
        InitializeComponent();
        Explanation.Text = Desk.Texts.Format(server.MustChangePassword ? "Password_Must" : "Password_May", server.Name);
    }

    private void Changed(object sender, RoutedEventArgs e)
    {
        var isSame = First.Password == Second.Password;
        IsPrimaryButtonEnabled = First.Password.Length > 0 && isSame;
        Dialogs.Say(Problem, Second.Password.Length >= First.Password.Length && !isSame ? Desk.Texts["Password_Differ"] : null);
    }

    private void SaveClicked(ContentDialog sender, ContentDialogButtonClickEventArgs e) => Dialogs.Wait(e, Problem, then => server.ChangePassword(First.Password, then));
}

public sealed partial class ChatNameDialog : ContentDialog
{
    private readonly ServerModel server;

    internal ChatNameDialog(ServerModel server)
    {
        this.server = server;
        InitializeComponent();
    }

    private void Changed(object sender, TextChangedEventArgs e) => IsPrimaryButtonEnabled = Wanted.Text.Trim().Length > 0;
    private void SaveClicked(ContentDialog sender, ContentDialogButtonClickEventArgs e) => Dialogs.Wait(e, Problem, then => server.CreatePublic(Wanted.Text, then));
}

/// <summary>For what cannot be undone. The first button, which Enter presses, does nothing.</summary>
public sealed partial class ConfirmDialog : ContentDialog
{
    /// <param name="refusal">Another word than "Cancel".</param>
    internal ConfirmDialog(string title, string explanation, string button, string? refusal = null)
    {
        InitializeComponent();
        (Title, Explanation.Text, PrimaryButtonText) = (title, explanation, button);
        if (refusal is not null) CloseButtonText = refusal;
    }
}

internal static class Dialogs
{
    public static void Fill(StackPanel place, IReadOnlyList<KeyValuePair<string, string>> lines)
    {
        foreach (var (label, value) in lines) place.Children.Add(new StackPanel
        {
            Children =
            {
                new TextBlock { Text = label, Style = (Style)Application.Current.Resources["QuietText"] },
                new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
            },
        });
    }

    public static void Say(TextBlock place, string? problem) => (place.Text, place.Visibility) = (problem ?? "", Paint.Shown(problem));

    /// <summary>The window stays until the server did it: refused, what was written is still there.</summary>
    public static void Wait(ContentDialogButtonClickEventArgs e, TextBlock place, Action<Action<string?>> ask)
    {
        var deferral = e.GetDeferral();
        Say(place, null);
        ask(problem =>
        {
            e.Cancel = problem is not null;
            Say(place, problem);
            deferral.Complete();
        });
    }
}

/// <summary>A name, for a folder, a file or a board.</summary>
public sealed partial class FileNameDialog : ContentDialog
{
    private readonly string former;
    private readonly Func<string, string?> check;
    private readonly Action<string, Action<string?>> save;

    private static readonly string[] Kinds = ["folder", "uploads", "dropbox"];

    // The name without its ending, as the Explorer does.
    internal FileNameDialog(FilesModel files, FileModel file, ITexts texts) : this(texts["FileName_Rename"], file.Name, files.Problem, (name, then) => files.Rename(file, name, then), file.IsFolder ? null : Path.GetFileNameWithoutExtension(file.Name).Length) { }

    /// <summary>A new folder, in that one.</summary>
    internal FileNameDialog(FilesModel files, string place, ITexts texts, bool canChooseKind) : this(texts["FileName_New"], "", files.Problem, (_, _) => { })
    {
        save = (name, then) => files.Create(name, then, Kinds[Math.Max(0, Kind.SelectedIndex)], place);
        // Inside a synchronised one, the servers only take ordinary ones.
        Kind.Visibility = Paint.ShownIf(canChooseKind && files.FolderAt(place).Kind != "sync");
        foreach (var kind in Kinds) Kind.Items.Add(texts[$"File_{kind}"]);
        Kind.SelectedIndex = 0;
    }

    internal FileNameDialog(string title, string former, Func<string, string?> check, Action<string, Action<string?>> save, int? selected = null)
    {
        (this.former, this.check, this.save) = (former, check, save);
        InitializeComponent();
        (Title, Wanted.Text) = (title, former);
        Loaded += (_, _) => { Wanted.Focus(FocusState.Programmatic); Wanted.Select(0, selected ?? former.Length); };
    }

    private void WantedChanged(object sender, TextChangedEventArgs e)
    {
        var problem = check(Wanted.Text);
        IsPrimaryButtonEnabled = problem is null && Wanted.Text.Trim() != former;
        Dialogs.Say(Problem, Wanted.Text.Length == 0 ? null : problem);
    }

    private void SaveClicked(ContentDialog sender, ContentDialogButtonClickEventArgs e) => Dialogs.Wait(e, Problem, then => save(Wanted.Text, then));
}

public sealed partial class DeleteFilesDialog : ContentDialog
{
    internal DeleteFilesDialog(IReadOnlyList<FileModel> chosen, ITexts texts)
    {
        InitializeComponent();
        Title = chosen.Count == 1 ? texts.Format("DeleteFiles_One", chosen[0].Name) : texts.Format("DeleteFiles_Many", chosen.Count);
        Warning.Text = texts[chosen.Any(file => file.IsFolder) ? "DeleteFiles_Folder" : "DeleteFiles_File"];
    }
}

public sealed partial class BanDialog : ContentDialog
{
    private readonly AdministrationModel model;

    internal BanDialog(AdministrationModel model, string? address = null)
    {
        this.model = model;
        InitializeComponent();
        if (address is not null) Address.Text = address;
    }

    private void SaveClicked(ContentDialog sender, ContentDialogButtonClickEventArgs e) => Dialogs.Wait(e, Problem, then => model.AddBan(Address.Text, End.End, then));
}

/// <summary>A new board, or who reads and writes in one that is there.</summary>
public sealed partial class BoardDialog : ContentDialog
{
    private readonly BoardsModel boards;
    private readonly BoardModel? board;

    /// <param name="board">Null for a new one.</param>
    internal BoardDialog(BoardsModel boards, BoardModel? board, Wired.Bridge.Rights rights)
    {
        (this.boards, this.board) = (boards, board);
        InitializeComponent();
        Title = board is null ? Desk.Texts["BoardDialog_New"] : Desk.Texts.Format("BoardDialog_Rights", board.Name);
        Wanted.Visibility = Within.Visibility = Paint.ShownIf(board is null);
        Within.Items.Add(Desk.Texts["Board_Top"]);
        foreach (var place in boards.OwnBoards) Within.Items.Add(place);
        Within.SelectedIndex = 0;
        Editor.Rights = rights;
        Editor.IsReadingOnly = board is { IsShared: true };
        Dialogs.Say(Shared, board is null ? null : boards.SharedWarning(board));
        Editor.IsEnabled = board is null || boards.CanSetRights;
        if (board is not null && !boards.CanSetRights) PrimaryButtonText = "";
    }

    private void SaveClicked(ContentDialog sender, ContentDialogButtonClickEventArgs e)
    {
        if (board is null && boards.Problem(Wanted.Text) is { } problem) { e.Cancel = true; Dialogs.Say(Problem, problem); return; }
        Dialogs.Wait(e, Problem, then =>
        {
            if (board is null) boards.Create(Within.SelectedIndex > 0 ? Within.SelectedItem! : "", Wanted.Text, Editor.Rights, then); else boards.SetRights(board, Editor.Rights, then);
        });
    }
}

/// <summary>Which threads a smart board gathers.</summary>
public sealed partial class SmartBoardDialog : ContentDialog
{
    private readonly BoardsModel boards;
    private readonly SmartBoard? known;

    /// <param name="known">Null for a new one.</param>
    internal SmartBoardDialog(BoardsModel boards, SmartBoard? known)
    {
        (this.boards, this.known) = (boards, known);
        InitializeComponent();
        Title = Desk.Texts[known is null ? "SmartBoard_New" : "SmartBoard_Edit"];
        Where.Items.Add(Desk.Texts["SmartBoard_Everywhere"]);
        foreach (var place in boards.Boards) Where.Items.Add(boards.ShownPath(place.Path));
        // One of another server may gather a board that is not here: it is kept.
        var former = known is { Board.Length: > 0 } ? boards.ShownPath(known.Board) : null;
        if (former is not null && !Where.Items.Contains(former)) Where.Items.Add(former);
        Where.SelectedItem = former ?? Where.Items[0];
        if (known is not null) (Wanted.Text, Subject.Text, Words.Text, Nick.Text, Unread.IsOn) = (known.Name, known.Subject, known.Words, known.Nick, known.UnreadOnly);
        IsPrimaryButtonEnabled = Wanted.Text.Trim().Length > 0;
        Wanted.TextChanged += (_, _) => IsPrimaryButtonEnabled = Wanted.Text.Trim().Length > 0;
    }

    private string Chosen(string shown) => boards.Boards.FirstOrDefault(place => boards.ShownPath(place.Path) == shown)?.Path ?? known?.Board ?? shown;

    private void SaveClicked(ContentDialog sender, ContentDialogButtonClickEventArgs e) =>
        boards.Keep(new(known?.Id ?? Guid.NewGuid().ToString("N"), Wanted.Text.Trim(), Where.SelectedIndex > 0 ? Chosen(Where.SelectedItem!) : "", Subject.Text.Trim(), Words.Text.Trim(), Nick.Text.Trim(), Unread.IsOn));
}

/// <summary>Another board, for a board or a thread.</summary>
public sealed partial class PlaceDialog : ContentDialog
{
    private readonly IReadOnlyList<string> places;
    private readonly Action<string, Action<string?>> move;

    internal PlaceDialog(string name, IEnumerable<string> places, Action<string, Action<string?>> move)
    {
        (this.places, this.move) = ([.. places], move);
        InitializeComponent();
        Title = Desk.Texts.Format("PlaceDialog_Title", name);
        foreach (var place in this.places) Places.Items.Add(place.Length == 0 ? Desk.Texts["Board_Top"] : place);
        Places.SelectedIndex = this.places.Count > 0 ? 0 : -1;
        IsPrimaryButtonEnabled = this.places.Count > 0;
    }

    private void SaveClicked(ContentDialog sender, ContentDialogButtonClickEventArgs e) => Dialogs.Wait(e, Problem, then => move(places[Math.Max(0, Places.SelectedIndex)], then));
}

