using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Views;

/// <summary>What is reported, why, and a few words. Where nobody receives it, it can be copied.</summary>
public sealed partial class ReportDialog : ContentDialog
{
    private readonly ReportDraft draft;

    internal ReportDialog(ReportDraft draft)
    {
        this.draft = draft;
        InitializeComponent();
        (Title, Quote.Text, QuotePlace.Visibility) = (draft.Title, draft.Quote, Paint.ShownIf(draft.HasQuote));
        AutomationProperties.SetName(QuoteScroller, draft.Quote);
        foreach (var reason in ReportDraft.Reasons) Reason.Items.Add(draft.TextOf(reason));
        AlsoHide.Visibility = Paint.ShownIf(draft.CanHide);
        draft.PropertyChanged += (_, _) => Show();
        Show();
    }

    private void Show()
    {
        Explanation.Text = draft.Explanation;
        PrimaryButtonText = draft.IsForOneself ? "" : Desk.Texts[draft.IsReceived ? "Report_Send" : "Report_Copy"];
        CloseButtonText = Desk.Texts[draft.IsReceived ? "Report_Cancel" : "Report_Done"];
        IsPrimaryButtonEnabled = !draft.IsReceived || draft.CanSend;
    }

    private void ReasonChosen(object sender, SelectionChangedEventArgs e) { if (Reason.SelectedIndex >= 0) draft.Reason = ReportDraft.Reasons[Reason.SelectedIndex]; }
    private void CommentChanged(object sender, TextChangedEventArgs e) => draft.Comment = Comment.Text;
    private void AlsoHideClicked(object sender, RoutedEventArgs e) => draft.AlsoHides = AlsoHide.IsChecked == true;

    private void PrimaryClicked(ContentDialog sender, ContentDialogButtonClickEventArgs e)
    {
        if (!draft.IsReceived) { e.Cancel = true; Desk.Copy(draft.Copied); return; }
        Dialogs.Wait(e, Problem, then => draft.Send(problem =>
        {
            then(problem);
            // The sentence above the buttons says it already.
            if (!draft.IsReceived) Dialogs.Say(Problem, null);
        }));
    }

    /// <summary>"Done", where nobody receives it: what was asked for the user alone is done all the same.</summary>
    private void WindowClosing(ContentDialog sender, ContentDialogClosingEventArgs e) { if (!draft.IsReceived && e.Result == ContentDialogResult.None && !e.Cancel) draft.Finish(); }
}
