using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Views;

/// <summary>The history of the public chats: a chat, a day, and what was said that day.</summary>
public sealed partial class ArchiveView : UserControl, ISheet
{
    private readonly Controls.Finder finder;
    internal ArchiveModel Model { get; }

    internal ArchiveView(ArchiveModel model)
    {
        Model = model;
        InitializeComponent();
        foreach (var room in model.Rooms) Where.Items.Add(room.ToString());
        if (model.Room is { } chosen) Where.SelectedIndex = model.Rooms.ToList().IndexOf(chosen);
        Where.Changed += () => { if (Where.SelectedIndex >= 0) model.Room = model.Rooms[Where.SelectedIndex]; };
        finder = new(Search, model.Find);
        model.PropertyChanged += Changed;
        model.App.HidingChanged += model.Again;
        Show();
    }

    string ISheet.Title => Desk.Texts["Archive_Title"];
    bool ISheet.HasChanges => false;
#pragma warning disable CS0067 // Its window is closed by the user alone.
    public event Action? Done;
#pragma warning restore CS0067
    void ISheet.Gone() { Model.PropertyChanged -= Changed; Model.App.HidingChanged -= Model.Again; }

    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ArchiveModel.Day) or nameof(ArchiveModel.Lines)) Show();
        // Asked from Search Everywhere.
        else if (e.PropertyName == nameof(ArchiveModel.Room) && Model.Room is { } room && Model.Rooms.ToList().IndexOf(room) is var index && Where.SelectedIndex != index) Where.SelectedIndex = index;
        else if (e.PropertyName == nameof(ArchiveModel.Words) && Search.Text.Trim() != Model.Words) Search.Text = Model.Words;
    }

    private void Show()
    {
        Days.SelectedItem = Model.Day;
        if (Model.Lines.FirstOrDefault(line => line.IsFound) is not { } found) return;
        // Once the list has its new lines.
        DispatcherQueue.Later(() => { if (Model.Lines.Contains(found)) Lines.ScrollIntoView(found, ScrollIntoViewAlignment.Leading); }, "a line that was found", Microsoft.UI.Dispatching.DispatcherQueuePriority.Low);
    }

    private void DayChosen(object sender, SelectionChangedEventArgs e) { if (Days.SelectedItem is ArchiveDay day) Model.Day = day; }
}
