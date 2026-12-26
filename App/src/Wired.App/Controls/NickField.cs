using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Wired.ViewModels;

namespace Wired.Desktop.Controls;

/// <summary>
/// Follows a field and a list above it, where the nicknames that complete what is typed are shown. The keyboard stays in the field:
/// the arrows, Enter, Tab and Escape are for the list as long as it is open.
/// </summary>
internal sealed class NickField
{
    private readonly TextBox field;
    private readonly ListView list;
    private NickCompletion? completion;
    /// <summary>What an input method has not finished is not text yet.</summary>
    private bool isComposing;
    private bool isPutting;

    public NickField(TextBox field, ListView list)
    {
        (this.field, this.list) = (field, list);
        list.ItemClick += (_, e) => { if (completion is not null && e.ClickedItem is string nick) Choose(completion.Nicks.ToList().IndexOf(nick)); };
        field.TextChanged += (_, _) => Follow(isTyped: true);
        field.SelectionChanged += (_, _) => Follow(isTyped: false);
        field.TextCompositionStarted += (_, _) => isComposing = true;
        field.TextCompositionEnded += (_, _) => { isComposing = false; Follow(isTyped: true); };
        // A click on the list takes the keyboard for an instant.
        field.LostFocus += (_, _) => field.DispatcherQueue.Later(() => { if (completion is { IsOpen: true } && field.FocusState == FocusState.Unfocused && !IsInList()) completion.Close(); }, "the list of the nicknames");
    }

    public NickCompletion? Completion
    {
        get => completion;
        set
        {
            if (completion == value) return;
            if (completion is not null) { completion.Close(); completion.PropertyChanged -= Changed; }
            completion = value;
            if (completion is not null) completion.PropertyChanged += Changed;
            Show();
        }
    }

    // The field ends its lines with one sign of its own: the places are the same.
    private string Written => this.field.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private bool IsInList()
    {
        for (var element = field.XamlRoot is null ? null : FocusManager.GetFocusedElement(field.XamlRoot) as DependencyObject; element is not null; element = VisualTreeHelper.GetParent(element)) if (element == list) return true;
        return false;
    }

    /// <summary>Typing opens the list; going elsewhere in the text only changes or closes it.</summary>
    private void Follow(bool isTyped)
    {
        if (completion is null || isComposing || isPutting || !isTyped && !completion.IsOpen) return;
        if (field.SelectionLength > 0 || field.IsReadOnly || field.FocusState == FocusState.Unfocused) { completion.Close(); return; }
        completion.Update(Written, field.SelectionStart);
    }

    private void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName == nameof(NickCompletion.Spoken)) Show(); }

    private void Show()
    {
        var isOpen = completion is { IsOpen: true };
        if (isOpen)
        {
            if (!ReferenceEquals(list.ItemsSource, completion!.Nicks)) list.ItemsSource = completion.Nicks;
            list.SelectedIndex = completion.Selected;
            list.ScrollIntoView(list.SelectedItem);
        }
        else list.ItemsSource = null;
        list.Visibility = Paint.ShownIf(isOpen);
        // Said aloud: the list is not where the keyboard is.
        if (isOpen) FrameworkElementAutomationPeer.FromElement(field)?.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.ImportantMostRecent, completion!.Spoken, "wired.nicks");
    }

    /// <summary>True when the key was for the list.</summary>
    public bool Handles(KeyRoutedEventArgs e)
    {
        if (completion is null || isComposing || field.IsReadOnly) return false;
        if (!completion.IsOpen)
        {
            // Without anything to complete, Tab goes to the next field, as everywhere.
            if (e.Key != VirtualKey.Tab || Keys.IsDown(VirtualKey.Shift) || Keys.IsDown(VirtualKey.Control) || field.SelectionLength > 0 || !completion.Update(Written, field.SelectionStart, isAsked: true)) return false;
            if (completion.Nicks.Count == 1) Choose(0);
            return e.Handled = true;
        }
        switch (e.Key)
        {
            case VirtualKey.Up: completion.Move(-1); break;
            case VirtualKey.Down: completion.Move(1); break;
            case VirtualKey.Tab when !Keys.IsDown(VirtualKey.Shift):
            case VirtualKey.Enter when !Keys.IsDown(VirtualKey.Shift): Choose(completion.Selected); break;
            case VirtualKey.Escape: completion.Dismiss(); break;
            default: return false;
        }
        return e.Handled = true;
    }

    private void Choose(int index)
    {
        if (completion?.Choose(Written, index) is not { } change) return;
        isPutting = true;
        // Through the selection, so that Ctrl+Z takes it back.
        field.Select(change.Start, change.Length);
        field.SelectedText = change.Text;
        field.Select(change.Cursor, 0);
        isPutting = false;
        field.Focus(FocusState.Programmatic);
    }
}
