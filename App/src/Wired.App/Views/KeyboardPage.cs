using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Wired.Desktop.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Views;

/// <summary>
/// The page Keyboard of the settings: every action of the menus, in their order, with its shortcut. A click on a shortcut
/// listens for another one; Escape gives up, Backspace or Delete leaves the action without one. One that is taken is given
/// only when the user says so, and the other action is then left without; one that Windows keeps is refused.
/// </summary>
internal sealed class KeyboardPage
{
    private readonly ShortcutTable table;
    private readonly TextBox search;
    private readonly TextBlock none;
    private readonly FrameworkElement owner;
    private readonly ITexts texts = Desk.Texts;
    private readonly List<(TextBlock Heading, StackPanel Card, List<Row> Rows)> menus = [];
    private Row? listening;

    public KeyboardPage(ShortcutTable table, StackPanel place, TextBox search, TextBlock none, Button resetAll, FrameworkElement owner)
    {
        (this.table, this.search, this.none, this.owner) = (table, search, none, owner);
        var language = texts["Keys_Language"];
        foreach (var menu in table.Catalog.Menus.Where(menu => menu.IsOn(ActionCatalog.Windows)))
        {
            var actions = table.Actions.Where(action => action.Menu == menu.Id).ToList();
            if (actions.Count == 0) continue;
            var heading = new TextBlock { Text = menu.Title(language, ActionCatalog.Windows), Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] };
            AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
            var card = new StackPanel { Style = (Style)Application.Current.Resources["CardStack"] };
            List<Row> rows = [.. actions.Select(action => new Row(this, action, menu.Title(language, ActionCatalog.Windows), language))];
            foreach (var row in rows) card.Children.Add(row.Whole);
            place.Children.Add(heading);
            place.Children.Add(card);
            menus.Add((heading, card, rows));
        }
        search.TextChanged += Searched;
        resetAll.Click += ResetAllClicked;
        table.Changed += Show;
        Show();
    }

    /// <summary>The settings are closed.</summary>
    public void Gone() => table.Changed -= Show;

    /// <summary>A shortcut is being typed: Escape is for it.</summary>
    public bool IsListening => listening is not null;

    private void Show()
    {
        foreach (var (_, _, rows) in menus) foreach (var row in rows) row.Show();
    }

    /// <summary>By the name of the action, or by its key: "ctrl+d", "Maj", "F5".</summary>
    private void Searched(object sender, TextChangedEventArgs e)
    {
        var wanted = ClientActions.Folded(search.Text);
        var isAny = false;
        foreach (var (heading, card, rows) in menus)
        {
            var isMenu = false;
            foreach (var row in rows)
            {
                var isShown = wanted.Length == 0 || row.Matches(wanted);
                row.Whole.Visibility = Paint.ShownIf(isShown);
                isMenu |= isShown;
            }
            heading.Visibility = card.Visibility = Paint.ShownIf(isMenu);
            isAny |= isMenu;
        }
        none.Visibility = Paint.ShownIf(!isAny);
    }

    private async void ResetAllClicked(object sender, RoutedEventArgs e)
    {
        Stop();
        var question = new ConfirmDialog(texts["Keys_ResetAllTitle"], texts["Keys_ResetAllText"], texts["Keys_ResetAllButton"]);
        if (await OneDialog.Ask(this, question, owner, () => Sheet.WindowOf("preferences")?.Activate()) == ContentDialogResult.Primary) table.ResetAll();
    }

    private void Listen(Row row)
    {
        if (listening is { } former && former != row) former.Stop();
        listening = row;
    }

    private void Stop() { listening?.Stop(); listening = null; }

    /// <summary>"« Se déconnecter » (menu Connexion)", and so for each.</summary>
    private string Holders(IReadOnlyList<CatalogAction> holders)
    {
        var language = texts["Keys_Language"];
        return string.Join(", ", holders.Select(holder => texts.Format("Keys_Holder", holder.Title(language), table.Catalog.MenuOf(holder)?.Title(language, ActionCatalog.Windows) ?? "")));
    }

    /// <summary>An action, its shortcut, and what is said when the one asked for cannot be given at once.</summary>
    private sealed class Row
    {
        private readonly KeyboardPage page;
        private readonly CatalogAction action;
        private readonly string title, menu;
        private readonly Button key = new() { MinWidth = 130, HorizontalContentAlignment = HorizontalAlignment.Center };
        private readonly TextBlock keyText = new();
        private readonly Button reset = new();
        private readonly StackPanel notice = new() { Spacing = 8, Visibility = Visibility.Collapsed, Margin = new(0, 4, 0, 0) };
        private readonly TextBlock noticeText = new() { TextWrapping = TextWrapping.Wrap };
        private readonly StackPanel answers = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
        private Shortcut? asked;

        public Grid Whole { get; } = new() { ColumnSpacing = 12, RowSpacing = 0 };

        public Row(KeyboardPage page, CatalogAction action, string menu, string language)
        {
            (this.page, this.action, this.menu, title) = (page, action, menu, action.Title(language));
            var texts = page.texts;
            Whole.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            Whole.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            Whole.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            Whole.RowDefinitions.Add(new() { Height = GridLength.Auto });
            Whole.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var name = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            key.Content = keyText;
            Grid.SetColumn(key, 1);
            reset.Content = texts["Keys_Reset"];
            AutomationProperties.SetName(reset, texts.Format("Keys_ResetName", title));
            Grid.SetColumn(reset, 2);
            var (cancel, replace) = (new Button { Content = texts["Keys_Cancel"] }, new Button { Content = texts["Keys_Replace"], Style = (Style)Application.Current.Resources["AccentButtonStyle"] });
            answers.Children.Add(cancel);
            answers.Children.Add(replace);
            // Heard at once by who listens, as it is seen at once.
            AutomationProperties.SetLiveSetting(noticeText, AutomationLiveSetting.Assertive);
            notice.Children.Add(noticeText);
            notice.Children.Add(answers);
            Grid.SetRow(notice, 1);
            Grid.SetColumnSpan(notice, 3);
            foreach (var part in new FrameworkElement[] { name, key, reset, notice }) Whole.Children.Add(part);
            key.Click += (_, _) => Begin();
            key.PreviewKeyDown += Pressed;
            key.LostFocus += (_, _) => { if (page.listening == this) page.Stop(); };
            reset.Click += (_, _) => Ask(page.table.DefaultOf(action.Id));
            cancel.Click += (_, _) => { Hide(); key.Focus(FocusState.Programmatic); };
            replace.Click += (_, _) => { if (asked is { } given) page.table.Set(action.Id, given); Hide(); key.Focus(FocusState.Programmatic); };
            if (page.table.IsFixed(action.Id))
            {
                key.IsEnabled = false;
                ToolTipService.SetToolTip(key, texts["Keys_Fixed"]);
            }
        }

        private ShortcutTable Table => page.table;
        private ITexts Texts => page.texts;
        private string? Now => Table.Of(action.Id)?.Display(Texts);

        public bool Matches(string wanted) =>
            ClientActions.Folded(title).Contains(wanted, StringComparison.Ordinal) || ClientActions.Folded(menu).Contains(wanted, StringComparison.Ordinal)
            || Table.Of(action.Id) is { } shortcut && (ClientActions.Folded(shortcut.Display(Texts)).Contains(wanted, StringComparison.Ordinal) || ClientActions.Folded(shortcut.ToString()).Contains(wanted, StringComparison.Ordinal));

        public void Show()
        {
            if (page.listening == this) return;
            var isLost = Table.IsLost(action.Id);
            keyText.Text = Now ?? Texts[isLost ? "Keys_Lost" : "Keys_None"];
            // Taken by another one: said in the colour of a warning, and in words.
            if (isLost) keyText.Foreground = (Brush)Application.Current.Resources["SystemFillColorCautionBrush"]; else keyText.ClearValue(TextBlock.ForegroundProperty);
            var fixedly = Table.IsFixed(action.Id);
            AutomationProperties.SetName(key, Texts.Format(fixedly ? "Keys_FixedName" : "Keys_Button", title, keyText.Text));
            reset.Visibility = Paint.ShownIf(Table.IsChanged(action.Id));
        }

        private void Begin()
        {
            if (Table.IsFixed(action.Id)) return;
            Hide();
            page.Listen(this);
            keyText.Text = Texts["Keys_Listening"];
            keyText.ClearValue(TextBlock.ForegroundProperty);
            AutomationProperties.SetName(key, Texts.Format("Keys_Button", title, keyText.Text));
            FrameworkElementAutomationPeer.FromElement(key)?.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantMostRecent, keyText.Text, "listening");
        }

        public void Stop() => Show();

        private static readonly VirtualKey[] Modifiers =
        [
            VirtualKey.Control, VirtualKey.LeftControl, VirtualKey.RightControl, VirtualKey.Shift, VirtualKey.LeftShift, VirtualKey.RightShift,
            VirtualKey.Menu, VirtualKey.LeftMenu, VirtualKey.RightMenu, VirtualKey.LeftWindows, VirtualKey.RightWindows,
        ];

        private void Pressed(object sender, KeyRoutedEventArgs e)
        {
            if (page.listening != this || Modifiers.Contains(e.Key)) return;
            var modifiers = (Keys.IsDown(VirtualKey.Control) ? KeyModifiers.Ctrl : 0) | (Keys.IsDown(VirtualKey.Menu) ? KeyModifiers.Alt : 0) | (Keys.IsDown(VirtualKey.Shift) ? KeyModifiers.Shift : 0);
            // Tab alone, or with Shift, keeps moving from control to control.
            if (e.Key == VirtualKey.Tab && (modifiers & ~KeyModifiers.Shift) == 0) { page.Stop(); return; }
            e.Handled = true;
            // A moment later: the window, which closes on Escape, must still see that it was for the shortcut.
            if (modifiers == 0 && e.Key == VirtualKey.Escape) { key.DispatcherQueue.TryEnqueue(() => { if (page.listening == this) page.Stop(); }); return; }
            if (modifiers == 0 && e.Key is VirtualKey.Back or VirtualKey.Delete)
            {
                page.listening = null;
                Table.Set(action.Id, null);
                Show();
                return;
            }
            // A key that has no name here, as one of the numbers on the side: still listening.
            if (Shortcut.KeyOf((int)e.Key) is not { } name || Shortcut.Of(modifiers, name) is not { } shortcut) return;
            page.listening = null;
            Ask(shortcut);
        }

        /// <summary>Given at once when it is free; otherwise, what stands in the way is said.</summary>
        private void Ask(Shortcut? wanted)
        {
            Hide();
            if (wanted is not { } shortcut) { Table.Set(action.Id, null); Show(); return; }
            switch (Table.Weigh(action.Id, shortcut))
            {
                case KeyVerdict.Free: Table.Set(action.Id, shortcut); break;
                case KeyVerdict.Reserved: Tell(Texts.Format("Keys_Reserved", shortcut.Display(Texts)), null); break;
                case KeyVerdict.Taken: Tell(Texts.Format("Keys_Taken", shortcut.Display(Texts), page.Holders(Table.Holders(action.Id, shortcut))), shortcut); break;
            }
            Show();
        }

        private void Tell(string text, Shortcut? replacing)
        {
            (asked, noticeText.Text) = (replacing, text);
            answers.Visibility = Paint.ShownIf(replacing is not null);
            notice.Visibility = Visibility.Visible;
        }

        private void Hide() { notice.Visibility = Visibility.Collapsed; asked = null; }
    }
}
