using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wired.Desktop.Views;
using Wired.ViewModels;

namespace Wired.Desktop.Controls;

/// <summary>A folder as a column. What is done in it is told to the page that holds the columns.</summary>
public sealed partial class FileColumn : UserControl
{
    public const double Narrowest = 160, Widest = 620;
    private readonly FileActs acts;
    private bool isSized;

    public FolderModel Folder { get; }
    internal ListView Rows => List;

    internal FileColumn(FolderModel folder, FilesView page)
    {
        Folder = folder;
        InitializeComponent();
        Width = 240;
        acts = new(page, List, Mark, item => item as FileModel, () => page.Files?.FolderAt(folder.Path), chosen => page.Files?.Choose(folder, chosen), () => folder.ChosenFiles);
        folder.Filled += Filled;
        // Out of the page for good: the folder may stay a while longer.
        page.ColumnGone += column => { if (column == this) folder.Filled -= Filled; };
        Edge.Moved += by => { isSized = true; Width = Math.Clamp(Width + by, Narrowest, Widest); page.ColumnSized(); };
        Edge.Reset += () => { Fit(); page.ColumnSized(); };
        Filled();
    }

    private void Filled()
    {
        if (!isSized && Folder.Entries.Count > 0) { Fit(); isSized = true; }
        ShowChosen();
    }

    /// <summary>For the longest name, as far as there is room for the others.</summary>
    private void Fit() => Width = Math.Clamp(Folder.Entries.Select(file => file.Name.Length).DefaultIfEmpty(20).Max() * 7.2 + 84, 200, 380);

    internal void ShowChosen() => acts.ShowChosen();
}
