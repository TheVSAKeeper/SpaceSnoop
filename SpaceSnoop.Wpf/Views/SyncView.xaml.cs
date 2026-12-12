namespace SpaceSnoop.Wpf.Views;

public partial class SyncView : UserControl, IView<SyncViewModel>
{
    public SyncView()
    {
        InitializeComponent();
    }

    private void OnParametersVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false && DataContext is SyncViewModel page && (page.IsBusy || !page.Ledger.HasResult))
        {
            ParametersToggle.IsChecked = false;
        }
    }
}
