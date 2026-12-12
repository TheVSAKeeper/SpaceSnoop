namespace SpaceSnoop.Wpf.Views.Scan;

public partial class ScanDuplicatesPanel : UserControl
{
    public ScanDuplicatesPanel()
    {
        InitializeComponent();
    }

    private void OnMemberFocus(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e)
    {
        if (sender is TreeViewItem item && ReferenceEquals(item, e.OriginalSource)
            && item.Template.FindName("PART_Header", item) is ContentPresenter header
            && header.ContentTemplate?.FindName("MarkButton", header) is CommandToggleButton mark)
        {
            mark.Focus();
        }
    }
}
