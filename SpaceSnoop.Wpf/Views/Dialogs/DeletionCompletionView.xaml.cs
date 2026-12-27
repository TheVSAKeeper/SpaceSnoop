namespace SpaceSnoop.Wpf.Views.Dialogs;

public partial class DeletionCompletionView : UserControl
{
    public DeletionCompletionView()
    {
        InitializeComponent();
    }

    private void KeepSelection(object sender, SelectionChangedEventArgs e)
    {
        // Ctrl+щелчок может снять подсветку до того, как WPF вернёт значение привязки.
        if (e.AddedItems.Count == 0 && sender is ListBox { DataContext: DeletionCompletion completion } list)
        {
            list.SelectedIndex = list.Items.IndexOf(completion.SelectedChoice);
        }
    }
}
