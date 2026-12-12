namespace SpaceSnoop.Wpf.ViewModels.Scan;

public sealed partial class ScanNodeViewModel
{
    public void Resort()
    {
        var order = new ScanTreeOrder([this]);
        order.Sort();
        order.TryApply([this]);
    }

    internal void CaptureOrder(ScanTreeOrder order)
    {
        if (!IsLoaded || _sort is null)
        {
            return;
        }

        if (Children.Count > 1)
        {
            order.Include(this, _sort);
        }

        foreach (var child in Children)
        {
            if (!child.IsDirectory)
            {
                break;
            }

            child.CaptureOrder(order);
        }
    }

    internal void ApplyOrder(ScanNodeViewModel[] ordered)
    {
        Children.ReplaceAll(ordered);
        _previewTiles = null;
    }
}
