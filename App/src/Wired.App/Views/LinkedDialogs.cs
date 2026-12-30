using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Views;

/// <summary>An invitation for another server: where this one is, then the code, which is given once.</summary>
public sealed partial class InviteDialog : ContentDialog
{
    private readonly InviteDraft draft;
    private readonly Action<string?> refused;

    internal InviteDialog(InviteDraft draft, Action<string?> refused)
    {
        (this.draft, this.refused) = (draft, refused);
        InitializeComponent();
        (Title, PrimaryButtonText, Explanation.Text, Address.Text) = (Desk.Texts["Linked_InviteTitle"], Desk.Texts["Linked_InviteMake"], Desk.Texts["Linked_InviteText"], draft.Address);
        draft.PropertyChanged += (_, _) => Show();
        Show();
    }

    private void Show()
    {
        Dialogs.Say(Warning, draft.Warning);
        Dialogs.Say(Problem, draft.Problem);
        if (!draft.IsMade) { IsPrimaryButtonEnabled = draft.CanMake; return; }
        if (After.Visibility == Visibility.Visible) return;
        (Before.Visibility, After.Visibility) = (Visibility.Collapsed, Visibility.Visible);
        (Code.Text, Notes.Text) = (draft.Code, draft.Notes);
        (PrimaryButtonText, SecondaryButtonText, CloseButtonText, DefaultButton) = ("", Desk.Texts["Linked_InviteCancel"], Desk.Texts["Linked_InviteDone"], ContentDialogButton.None);
        CopyCode.Focus(FocusState.Programmatic);
    }

    private void AddressChanged(object sender, TextChangedEventArgs e) => draft.Address = Address.Text;
    private void MakeClicked(ContentDialog sender, ContentDialogButtonClickEventArgs e) { e.Cancel = true; draft.Make(); }
    private void CancelClicked(ContentDialog sender, ContentDialogButtonClickEventArgs e) => draft.Cancel(refused);
    private void CopyCodeClicked(object sender, RoutedEventArgs e) => Copy(draft.Code);
    private void CopyLinkClicked(object sender, RoutedEventArgs e) => Copy(draft.Link);
    private void Copy(string text) { Desk.CopySecret(text); Copied.Text = Desk.Texts["Linked_Copied"]; }
}

/// <summary>An invitation received: who it is from, and what will happen. Closed while the servers talk, what comes of it is told in the window.</summary>
public sealed partial class AcceptDialog : ContentDialog
{
    private readonly AcceptDraft draft;

    internal AcceptDialog(AcceptDraft draft)
    {
        this.draft = draft;
        InitializeComponent();
        (PrimaryButtonText, Details.Content, WaitingText.Text) = (Desk.Texts["Linked_AcceptButton"], Desk.Texts["Linked_Details"], Desk.Texts["Linked_AcceptWaiting"]);
        Code.Visibility = Paint.HiddenIf(draft.IsFromLink);
        On.Visibility = Paint.ShownIf(draft.HasChoice);
        foreach (var server in draft.Servers) On.Items.Add(server.Name);
        On.SelectedIndex = 0;
        On.Changed += () => { if (On.SelectedIndex >= 0) draft.Server = draft.Servers[On.SelectedIndex]; };
        draft.PropertyChanged += Changed;
        Closed += (_, _) => { draft.PropertyChanged -= Changed; draft.Closed(); };
        Show();
    }

    private void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e) { if (draft.IsDone) Hide(); else Show(); }

    private void Show()
    {
        Title = draft.Title;
        Dialogs.Say(CodeProblem, draft.TextProblem);
        Who.Visibility = Paint.ShownIf(draft.ShowsWho);
        (Whose.Text, Place.Text, Consequence.Text) = (draft.Name, draft.Place, draft.Consequence);
        if (Address.Text != draft.Address) Address.Text = draft.Address;
        Dialogs.Say(Warning, draft.Warning);
        Waiting.Visibility = Paint.ShownIf(draft.IsWaiting);
        Code.IsEnabled = Address.IsEnabled = On.IsEnabled = draft.CanChange;
        Dialogs.Say(Problem, draft.Problem);
        IsPrimaryButtonEnabled = draft.CanAccept;
    }

    private void DetailsClicked(object sender, RoutedEventArgs e)
    {
        Prints.Children.Clear();
        Dialogs.Fill(Prints, [new(Desk.Texts["Linked_PrintClassic"], draft.Fingerprint), new(Desk.Texts["Linked_PrintPostQuantum"], draft.PostQuantumFingerprint)]);
        (Prints.Visibility, Details.Visibility) = (Visibility.Visible, Visibility.Collapsed);
    }

    private void CodeChanged(object sender, TextChangedEventArgs e) => draft.Text = Code.Text;
    private void AddressChanged(object sender, TextChangedEventArgs e) => draft.Address = Address.Text;
    /// <summary>The window stays, and can be closed: it may take minutes.</summary>
    private void LinkClicked(ContentDialog sender, ContentDialogButtonClickEventArgs e) { e.Cancel = true; draft.Accept(); }
}

/// <summary>Which linked servers a board is shared with.</summary>
public sealed partial class ShareDialog : ContentDialog
{
    internal ShareDraft Draft { get; }

    internal ShareDialog(ShareDraft draft)
    {
        Draft = draft;
        InitializeComponent();
        Title = draft.Title;
        draft.PropertyChanged += (_, _) => Show();
        Show();
    }

    private void Show() => (PrimaryButtonText, IsPrimaryButtonEnabled) = (Draft.SaveText, Draft.CanSave);
    private void ShareClicked(ContentDialog sender, ContentDialogButtonClickEventArgs e) => Dialogs.Wait(e, Problem, Draft.Save);
}
