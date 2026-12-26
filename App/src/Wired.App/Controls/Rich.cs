using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.UI.Text;
using Wired.ViewModels;

namespace Wired.Desktop.Controls;

/// <summary>Texts with marks and links, and the colour of the names, as properties of the ordinary controls.</summary>
public static class Rich
{
    // Pieces of a message, in a TextBlock.

    public static readonly DependencyProperty PiecesProperty = DependencyProperty.RegisterAttached("Pieces", typeof(object), typeof(Rich), new(null, (target, e) => Fill((TextBlock)target, e.NewValue as IReadOnlyList<TextPiece>)));
    public static object? GetPieces(DependencyObject target) => target.GetValue(PiecesProperty);
    public static void SetPieces(DependencyObject target, object? value) => target.SetValue(PiecesProperty, value);

    private static void Fill(TextBlock block, IReadOnlyList<TextPiece>? pieces)
    {
        block.Inlines.Clear();
        block.TextHighlighters.Clear();
        var at = 0;
        foreach (var piece in pieces ?? [])
        {
            var run = new Run { Text = piece.Text };
            if (piece.Style.HasFlag(TextStyle.Bold)) run.FontWeight = FontWeights.SemiBold;
            if (piece.Style.HasFlag(TextStyle.Italic)) run.FontStyle = FontStyle.Italic;
            if (piece.Style.HasFlag(TextStyle.Strike)) run.TextDecorations = TextDecorations.Strikethrough;
            if (piece.Style.HasFlag(TextStyle.Code)) run.FontFamily = new("Cascadia Mono, Consolas");
            // Seen without its colour too.
            if (piece.Style.HasFlag(TextStyle.Found)) (run.FontWeight, run.TextDecorations, run.Foreground) = (FontWeights.Bold, TextDecorations.Underline, (Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"]);
            if (piece.Style.HasFlag(TextStyle.Named))
            {
                run.FontWeight = FontWeights.Bold;
                // On the colour of a watched word, or in a contrast theme, the letters alone say it.
                if (Paint.IsHighContrast) run.TextDecorations = TextDecorations.Underline;
                else
                {
                    var ground = new TextHighlighter { Background = Paint.Solid(MentionTint.Strong.For(block.ActualTheme == ElementTheme.Dark)), Foreground = (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"] };
                    ground.Ranges.Add(new TextRange(at, piece.Text.Length));
                    block.TextHighlighters.Add(ground);
                    Redraw(block);
                }
            }
            at += piece.Text.Length;
            if (piece.Link is { } link)
            {
                // Always underlined. On a coloured bubble, in the colour of the text around: no other is sure to be read.
                var anchor = new Hyperlink { UnderlineStyle = UnderlineStyle.Single };
                if (block.ReadLocalValue(TextBlock.ForegroundProperty) is Brush ink) anchor.Foreground = ink;
                anchor.Inlines.Add(run);
                ToolTipService.SetToolTip(anchor, link.AbsoluteUri);
                anchor.Click += async (_, _) => await Desk.Follow(link);
                block.Inlines.Add(anchor);
            }
            else block.Inlines.Add(run);
        }
    }

    // The colour behind a name follows the theme

    private static readonly DependencyProperty IsRedrawnProperty = DependencyProperty.RegisterAttached("IsRedrawn", typeof(bool), typeof(Rich), new(false));
    private static void Redraw(TextBlock block)
    {
        if ((bool)block.GetValue(IsRedrawnProperty)) return;
        block.SetValue(IsRedrawnProperty, true);
        block.ActualThemeChanged += (sender, _) => { foreach (var ground in ((TextBlock)sender).TextHighlighters) ground.Background = Paint.Solid(MentionTint.Strong.For(sender.ActualTheme == ElementTheme.Dark)); };
    }

    // The blocks of a post, in a StackPanel: paragraphs, and quotes behind a bar.

    public static readonly DependencyProperty BlocksProperty = DependencyProperty.RegisterAttached("Blocks", typeof(object), typeof(Rich), new(null, (target, e) => Fill((StackPanel)target, e.NewValue as IReadOnlyList<TextBlockPart>)));
    public static object? GetBlocks(DependencyObject target) => target.GetValue(BlocksProperty);
    public static void SetBlocks(DependencyObject target, object? value) => target.SetValue(BlocksProperty, value);

    private static void Fill(StackPanel panel, IReadOnlyList<TextBlockPart>? blocks)
    {
        panel.Children.Clear();
        foreach (var part in blocks ?? [])
        {
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, LineHeight = 21 };
            // The menu of the post, with what is selected.
            if (panel.ContextFlyout is { } menu) text.ContextFlyout = menu;
            if (part.IsQuote) text.Style = (Style)Application.Current.Resources["QuoteText"];
            Fill(text, part.Pieces);
            panel.Children.Add(part.IsQuote ? new Border { Child = text, Style = (Style)Application.Current.Resources["QuoteBar"] } : text);
        }
    }

    // A name in its colour, which follows the theme. In a contrast theme it has none.

    public static readonly DependencyProperty NickProperty = DependencyProperty.RegisterAttached("Nick", typeof(string), typeof(Rich), new(null, (target, _) => Named((TextBlock)target)));
    public static string? GetNick(DependencyObject target) => (string?)target.GetValue(NickProperty);
    public static void SetNick(DependencyObject target, string? value) => target.SetValue(NickProperty, value);

    // The colour of an account: that of the text for "black", none in a contrast theme.

    public static readonly DependencyProperty AccountProperty = DependencyProperty.RegisterAttached("Account", typeof(uint), typeof(Rich), new(0u, (target, _) => Coloured((TextBlock)target)));
    public static uint GetAccount(DependencyObject target) => (uint)target.GetValue(AccountProperty);
    public static void SetAccount(DependencyObject target, uint value) => target.SetValue(AccountProperty, value);

    private static void Coloured(TextBlock block)
    {
        if (!(bool)block.GetValue(IsWatchedProperty))
        {
            block.SetValue(IsWatchedProperty, true);
            block.ActualThemeChanged += (sender, _) => Coloured((TextBlock)sender);
            block.Loaded += (sender, _) => Coloured((TextBlock)sender);
        }
        if (AccountColor.Of(GetAccount(block)) is not { } color || Paint.IsHighContrast) block.ClearValue(TextBlock.ForegroundProperty);
        else block.Foreground = Paint.Solid(color.For(block.ActualTheme == ElementTheme.Dark));
    }

    private static readonly DependencyProperty IsWatchedProperty = DependencyProperty.RegisterAttached("IsWatched", typeof(bool), typeof(Rich), new(false));

    private static void Named(TextBlock block)
    {
        if (!(bool)block.GetValue(IsWatchedProperty))
        {
            block.SetValue(IsWatchedProperty, true);
            block.ActualThemeChanged += (sender, _) => Named((TextBlock)sender);
            block.Loaded += (sender, _) => Named((TextBlock)sender);
        }
        if (GetNick(block) is not { Length: > 0 } nick || Paint.IsHighContrast) block.ClearValue(TextBlock.ForegroundProperty);
        else block.Foreground = Paint.Solid(NickColor.Of(nick).For(block.ActualTheme == ElementTheme.Dark));
    }
}
