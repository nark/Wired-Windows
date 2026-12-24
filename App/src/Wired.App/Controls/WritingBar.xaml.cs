using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Wired.ViewModels;

namespace Wired.Desktop.Controls;

/// <summary>What puts the marks of a text for the boards, and shows what it will look like.</summary>
public sealed partial class WritingBar : UserControl
{
    private TextBox? field;
    private FrameworkElement? sight;
    private StackPanel? page;

    public WritingBar() => InitializeComponent();

    /// <param name="text">Where one writes.</param>
    /// <param name="seen">What takes its place to show the text as it will be, and the panel that holds it.</param>
    internal void Serve(TextBox text, FrameworkElement seen, StackPanel content)
    {
        (field, sight, page) = (text, seen, content);
        text.PreviewKeyDown += (_, e) =>
        {
            if (!Keys.IsDown(VirtualKey.Control) || Keys.IsDown(VirtualKey.Shift) || Keys.IsDown(VirtualKey.Menu) || Visibility != Visibility.Visible) return;
            var what = e.Key switch { VirtualKey.B => "bold", VirtualKey.I => "italic", VirtualKey.K => "link", _ => null };
            if (what is null) return;
            e.Handled = true;
            Apply(what);
        };
    }

    private void ToolClicked(object sender, RoutedEventArgs e)
    {
        var tool = (Button)sender;
        if ((string)tool.Tag == "emoji") EmojiPicker.Ask(tool, Insert, stays: true); else Apply((string)tool.Tag);
    }

    internal void Insert(string text) { if (field is { IsReadOnly: false }) InsertIn(field, text); }

    internal static void InsertIn(TextBox field, string text)
    {
        var at = field.SelectionStart;
        field.SelectedText = text;
        (field.SelectionStart, field.SelectionLength) = (at + text.Length, 0);
    }

    private void Apply(string what)
    {
        if (field is not { IsReadOnly: false } text) return;
        // The field ends its lines with one sign of its own: the places are the same.
        var (written, start, length, texts) = (text.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'), text.SelectionStart, text.SelectionLength, Desk.Texts);
        var made = what switch
        {
            "bold" => Writing.Wrap(written, start, length, "**", texts["Write_AWord"]),
            "italic" => Writing.Wrap(written, start, length, "*", texts["Write_AWord"]),
            "code" => Writing.Wrap(written, start, length, "`", "code"),
            "link" => Writing.Link(written, start, length, texts["Write_AName"]),
            "picture" => Writing.Link(written, start, length, texts["Write_APicture"], isPicture: true),
            "quote" => Writing.Lines(written, start, length, "> "),
            _ => Writing.Lines(written, start, length, "- "),
        };
        // Through the selection, so that Ctrl+Z takes it back.
        text.SelectAll();
        text.SelectedText = made.Text;
        text.Focus(FocusState.Programmatic);
        text.Select(made.Start, made.Length);
    }

    private void PreviewClicked(object sender, RoutedEventArgs e) => See(Seeing.IsChecked == true);

    /// <summary>What was written, as those who read it will see it.</summary>
    internal void See(bool isSeen)
    {
        if (field is null || sight is null || page is null) return;
        Seeing.IsChecked = isSeen;
        (field.Visibility, sight.Visibility) = (Paint.HiddenIf(isSeen), Paint.ShownIf(isSeen));
        foreach (var tool in Tools.Children.OfType<Button>()) tool.IsEnabled = !isSeen;
        if (isSeen) Rich.SetBlocks(page, field.Text.Trim().Length > 0 ? MessageText.Blocks(field.Text.ReplaceLineEndings("\n")) : [new TextBlockPart(false, [new(Desk.Texts["Write_Nothing"], ViewModels.TextStyle.Italic)])]);
        else field.Focus(FocusState.Programmatic);
    }
}
