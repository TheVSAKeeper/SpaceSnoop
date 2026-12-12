namespace SpaceSnoop.Wpf.Views.Overview;

public partial class OverviewRow : UserControl
{
    public OverviewRow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => RowMoreToggle.IsChecked = false;
    }
}
