using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Wired.ViewModels;

namespace Wired.Desktop.Controls;

/// <summary>What a message was answered with. Takes no room as long as nobody did.</summary>
public sealed partial class ReactionsBar : UserControl
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(nameof(Source), typeof(object), typeof(ReactionsBar), new(null, (view, e) => ((ReactionsBar)view).Changed(e.OldValue as ReactionsModel)));

    public ReactionsBar()
    {
        InitializeComponent();
        Visibility = Visibility.Collapsed;
        // A row that leaves the screen stops listening, or what it shows would keep it.
        Loaded += (_, _) => { if (Model is { } model) { model.PropertyChanged -= ModelChanged; model.PropertyChanged += ModelChanged; Show(); } };
        Unloaded += (_, _) => { if (Model is { } model) model.PropertyChanged -= ModelChanged; };
    }

    public object? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    /// <summary>Under a post there is always the way to add one; under a message, in its menu.</summary>
    public bool IsAlwaysShown { get; set; }
    private ReactionsModel? Model => Source as ReactionsModel;

    private void Changed(ReactionsModel? former)
    {
        if (former is not null) former.PropertyChanged -= ModelChanged;
        if (Model is { } model && IsLoaded) model.PropertyChanged += ModelChanged;
        Show();
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e) => Show();

    private void Show()
    {
        Chips.ItemsSource = Model?.All;
        Chips.IsEnabled = Model is { CanReact: true };
        More.Visibility = Paint.ShownIf(Model is { CanReact: true });
        Visibility = Paint.ShownIf(Model is { HasAny: true } || IsAlwaysShown && Model is { CanReact: true });
    }

    private void ChipClicked(object sender, RoutedEventArgs e)
    {
        var chip = (ToggleButton)sender;
        // The server decides: until its answer the chip stays as it was.
        chip.IsChecked = chip.IsChecked != true;
        Model?.Toggle((string)chip.Tag);
    }

    private void MoreClicked(object sender, RoutedEventArgs e) { if (Model is { } model) Ask(More, model); }

    /// <summary>The usual emojis first, then all of them.</summary>
    public static void Ask(FrameworkElement at, ReactionsModel model) => EmojiPicker.Ask(at, model.Toggle);
}
