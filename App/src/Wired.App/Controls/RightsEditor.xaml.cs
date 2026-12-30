using Microsoft.UI.Xaml.Controls;
using Wired.Bridge;

namespace Wired.Desktop.Controls;

/// <summary>Who reads and writes in a board, or in a drop box.</summary>
public sealed partial class RightsEditor : UserControl
{
    public RightsEditor() => InitializeComponent();

    /// <summary>Of a board of another server, only who reads it is decided here. What is said of writing stays as it was.</summary>
    public bool IsReadingOnly { set => OwnerWrites.Visibility = GroupWrites.Visibility = AllWrite.Visibility = Paint.HiddenIf(value); }

    public Rights Rights
    {
        get => new(Owner.Text.Trim(), OwnerReads.IsChecked == true, OwnerWrites.IsChecked == true, Group.Text.Trim(), GroupReads.IsChecked == true, GroupWrites.IsChecked == true, AllRead.IsChecked == true, AllWrite.IsChecked == true);
        set
        {
            (Owner.Text, Group.Text) = (value.Owner, value.Group);
            (OwnerReads.IsChecked, OwnerWrites.IsChecked, GroupReads.IsChecked, GroupWrites.IsChecked) = (value.OwnerRead, value.OwnerWrite, value.GroupRead, value.GroupWrite);
            (AllRead.IsChecked, AllWrite.IsChecked) = (value.EveryoneRead, value.EveryoneWrite);
        }
    }
}
