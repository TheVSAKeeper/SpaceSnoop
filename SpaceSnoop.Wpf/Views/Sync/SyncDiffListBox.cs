using SpaceSnoop.Wpf.ViewModels.Sync;
using System.Windows.Media;

namespace SpaceSnoop.Wpf.Views.Sync;

public sealed class SyncDiffListBox : ListBox
{
    private readonly Queue<ListBoxItem> _detached = [];

    public SyncDiffListBox()
    {
        IsVisibleChanged += (_, _) => _detached.Clear();
    }

    protected override void ClearContainerForItemOverride(DependencyObject element, object item)
    {
        base.ClearContainerForItemOverride(element, item);

        if (element is not ListBoxItem row || ItemsSource is not SyncRowList { IsResetting: true } rows)
        {
            return;
        }

        if (row.ContextMenu is { IsOpen: true } menu && ReferenceEquals(menu.PlacementTarget, row))
        {
            menu.IsOpen = false;
            return;
        }

        if (IsVisible && (rows.Count > 0 || rows.IsAwaitingReplacement)
            && !row.IsKeyboardFocusWithin && !row.IsMouseCaptureWithin && !row.IsSelected)
        {
            _detached.Enqueue(row);
        }
    }

    protected override DependencyObject GetContainerForItemOverride()
    {
        while (_detached.TryDequeue(out var row))
        {
            if (row.Parent is null && VisualTreeHelper.GetParent(row) is null)
            {
                return row;
            }
        }

        return base.GetContainerForItemOverride();
    }

    protected override Size MeasureOverride(Size constraint)
    {
        var size = base.MeasureOverride(constraint);

        if (ItemsSource is not SyncRowList { IsAwaitingReplacement: true })
        {
            _detached.Clear();
        }

        return size;
    }
}
