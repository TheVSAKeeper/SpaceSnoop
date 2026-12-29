using System.Windows.Input;

namespace SpaceSnoop.Wpf.Views.Dialogs;

public partial class ScanExportDialogView : UserControl, IView<ScanExportDialogViewModel>
{
    public ScanExportDialogView()
    {
        InitializeComponent();
    }

    private void OnTreeKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && e.OriginalSource is TreeViewItem { DataContext: ScanExportDialogViewModel.Folder folder })
        {
            folder.IsChecked = folder.IsChecked != true;
            e.Handled = true;
        }
    }
}
