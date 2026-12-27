using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wired.Desktop.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Views;

/// <summary>An account or a group: who it is on one side, what it may do on the other, and what will be saved underneath.</summary>
public sealed partial class AccountEditor : UserControl, ISheet
{
    internal AccountDraft Draft { get; }
    private bool isDone, isSaving, isFilling;

    internal AccountEditor(AccountDraft draft)
    {
        Draft = draft;
        InitializeComponent();
        if (!draft.IsNew) Secret.PlaceholderText = Desk.Texts["Account_PasswordKept"];
        MainGroup.Items.Add(Desk.Texts["Account_NoGroup"]);
        foreach (var group in draft.Groups) MainGroup.Items.Add(group);
        MainGroup.Changed += () => { if (!isFilling) draft.MainGroup = MainGroup.SelectedIndex > 0 ? draft.Groups[MainGroup.SelectedIndex - 1] : ""; };
        foreach (var group in draft.Groups)
        {
            var box = new CheckBox { Content = group, Tag = group };
            box.Click += (_, _) => draft.SetIn(group, box.IsChecked == true);
            Others.Children.Add(box);
        }
        OthersTitle.Visibility = Paint.ShownIf(draft.Groups.Count > 0);
        for (var color = 0u; color < AccountColor.Count; color++)
        {
            var word = new TextBlock { Text = Desk.Texts[$"AccountColor_{color}"] };
            Rich.SetAccount(word, color);
            Tints.Items.Add(word);
        }
        Categories.SelectedIndex = draft.Privileges.Count > 0 ? 0 : -1;
        Show();
        draft.PropertyChanged += DraftChanged;
    }

    string ISheet.Title => Draft.Title;
    bool ISheet.HasChanges => !isDone && Draft.HasChanges;
    public event Action? Done;
    void ISheet.Gone() => Draft.PropertyChanged -= DraftChanged;

    private void DraftChanged(object? sender, PropertyChangedEventArgs e) => Show();

    /// <summary>What was undone goes back to its place on screen.</summary>
    private void Show()
    {
        isFilling = true;
        MainGroup.SelectedIndex = Draft.MainGroup.Length > 0 ? 1 + Draft.Groups.ToList().IndexOf(Draft.MainGroup) : 0;
        foreach (var box in Others.Children.OfType<CheckBox>())
        {
            var group = (string)box.Tag;
            box.IsChecked = Draft.IsIn(group);
            // The main one is chosen above.
            box.Visibility = Paint.HiddenIf(group == Draft.MainGroup && !Draft.IsIn(group));
        }
        Tints.SelectedIndex = (int)Math.Min(Draft.Color, AccountColor.Count - 1);
        if (Draft.Password.Length == 0 && Secret.Password.Length > 0) Secret.Password = "";
        isFilling = false;
        Save.IsEnabled = Draft.CanSave && !isSaving;
        // Beside the field, while it is typed; the others are plain to see.
        if (Draft.Limits.Any(limit => limit.IsWrong)) Dialogs.Say(Problem, Draft.Problem); else if (!isSaving) Dialogs.Say(Problem, null);
    }

    private void SecretChanged(object sender, RoutedEventArgs e) => Draft.Password = Secret.Password;
    private void TintChosen(object sender, SelectionChangedEventArgs e) { if (!isFilling && Tints.SelectedIndex >= 0) Draft.Color = (uint)Tints.SelectedIndex; }

    private void PartChosen(SelectorBar sender, SelectorBarSelectionChangedEventArgs e)
    {
        if (Rights is null) return;
        var (isRights, isLimits) = (sender.SelectedItem == RightsPart, sender.SelectedItem == LimitsPart);
        (Identity.Visibility, Rights.Visibility, LimitsPage.Visibility) = (Paint.HiddenIf(isRights || isLimits), Paint.ShownIf(isRights), Paint.ShownIf(isLimits));
    }

    internal void ShowLimitsForPicture() => Parts.SelectedItem = LimitsPart;
    internal void ShowRightsForPicture()
    {
        Parts.SelectedItem = RightsPart;
        // One with many of them.
        Categories.SelectedIndex = 2;
    }

    private void CategoryChosen(object sender, SelectionChangedEventArgs e)
    {
        if (Categories.SelectedItem is not PrivilegeGroup group) return;
        if (Search.Text.Length > 0) Search.Text = "";
        Fill(group.Choices);
    }

    private void SearchChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs e)
    {
        var text = sender.Text.Trim();
        if (text.Length > 0)
        {
            Categories.SelectedIndex = -1;
            Fill(Draft.Find(text));
        }
        else if (Categories.SelectedIndex < 0) Categories.SelectedIndex = 0;
    }

    private void Fill(IReadOnlyList<PrivilegeChoice> choices)
    {
        Choices.ItemsSource = choices;
        NothingFound.Visibility = Paint.ShownIf(choices.Count == 0);
    }

    /// <summary>All those shown, the category or what was found: what cannot be given is left as it is.</summary>
    private void SetShown(bool isOn) { foreach (var choice in (Choices.ItemsSource as IEnumerable<PrivilegeChoice>) ?? []) if (choice.CanGive || !isOn) choice.IsOn = isOn; }
    private void AllowShownClicked(object sender, RoutedEventArgs e) => SetShown(true);
    private void RefuseShownClicked(object sender, RoutedEventArgs e) => SetShown(false);

    private void CancelClicked(object sender, RoutedEventArgs e) { isDone = true; Done?.Invoke(); }

    private void SaveClicked(object sender, RoutedEventArgs e)
    {
        if (!Draft.CanSave) return;
        isSaving = true;
        Save.IsEnabled = false;
        Dialogs.Say(Problem, null);
        Draft.Save(problem =>
        {
            isSaving = false;
            Save.IsEnabled = Draft.CanSave;
            Dialogs.Say(Problem, problem);
            if (problem is not null) return;
            isDone = true;
            Done?.Invoke();
        });
    }
}
