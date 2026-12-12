namespace SpaceSnoop.Wpf.Views.Sync;

public partial class SyncEndpointsRow : UserControl
{
    public SyncEndpointsRow()
    {
        InitializeComponent();
    }

    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        var size = base.ArrangeOverride(arrangeBounds);
        var left = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(LeftEndpoint);
        var right = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(RightEndpoint);
        var stacked = right.Top > left.Top;
        if (stacked != (DirectionRotation.Angle > 0))
        {
            DirectionRotation.Angle = stacked ? 90 : 0;
        }

        return size;
    }
}
