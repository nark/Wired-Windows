using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Views;

/// <summary>Chat about a thread, a post, a file or a folder: in a public chat, a private one, a new one, or a private message.</summary>
public sealed partial class ChatAboutDialog : ContentDialog
{
    private readonly ChatAbout about;
    private bool isFilling;

    internal ChatAboutDialog(ChatAbout about)
    {
        this.about = about;
        InitializeComponent();
        (Title, Explanation.Text, Preview.Source) = (about.Title, about.Explanation, about.Preview);
        Recipient.PlaceholderText = Desk.Texts["Chat_ChooseUser"];
        Invited.ItemsSource = about.Invited;
        Recipient.ItemsSource = about.Others;
        isFilling = true;
        foreach (var place in about.Places) Places.Items.Add(place);
        Places.SelectedItem = about.Place;
        Recipient.SelectedItem = about.Recipient;
        isFilling = false;
        about.PropertyChanged += (_, _) => Show();
        Show();
        // What one may add first is the few words.
        Opened += (_, _) => Comment.Focus(FocusState.Programmatic);
    }

    private void Show()
    {
        Invitation.Visibility = Paint.ShownIf(about.ShowsInvited);
        Recipient.Visibility = Paint.ShownIf(about.ShowsRecipient);
        Invite.IsEnabled = about.CanInvite;
        IsPrimaryButtonEnabled = about.CanSend;
    }

    private void PlaceChosen(object sender, SelectionChangedEventArgs e) { if (!isFilling && Places.SelectedItem is ChatAboutPlace place) about.Place = place; }
    private void RecipientChosen(object sender, SelectionChangedEventArgs e) { if (!isFilling) about.Recipient = Recipient.SelectedItem as PersonModel; }
    private void CommentChanged(object sender, TextChangedEventArgs e) => about.Comment = Comment.Text.ReplaceLineEndings("\n");
    private void UninviteClicked(object sender, RoutedEventArgs e) { if (((FrameworkElement)sender).Tag is PersonModel person) about.Uninvite(person); }
    private void CopyClicked(object sender, RoutedEventArgs e) => Desk.Copy(about.LinkText);

    private void InviteOpening(object? sender, object e)
    {
        var menu = (MenuFlyout)sender!;
        menu.Items.Clear();
        foreach (var person in about.Invitable)
        {
            var item = new MenuFlyoutItem { Text = person.Nick };
            item.Click += (_, _) => about.Invite(person);
            menu.Items.Add(item);
        }
    }

    private void SendClicked(ContentDialog sender, ContentDialogButtonClickEventArgs e) => Dialogs.Wait(e, Problem, about.Send);
}
