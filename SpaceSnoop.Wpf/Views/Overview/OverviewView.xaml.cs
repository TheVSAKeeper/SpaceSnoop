using System.Windows.Threading;
using System.ComponentModel;

namespace SpaceSnoop.Wpf.Views.Overview;

public partial class OverviewView : UserControl, IView<OverviewViewModel>
{
    private bool _restored;
    private VirtualizingStackPanel? _panel;

    private OverviewViewModel? ViewModel => DataContext as OverviewViewModel;

    public OverviewView()
    {
        InitializeComponent();
        DataContextChanged += OnPageChanged;
    }

    private void OnPageChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is OverviewViewModel previous)
        {
            PropertyChangedEventManager.RemoveHandler(previous.Rows, OnOrderChanged, string.Empty);
        }

        if (e.NewValue is OverviewViewModel next)
        {
            PropertyChangedEventManager.AddHandler(next.Rows, OnOrderChanged, string.Empty);
        }
    }

    private void OnOrderChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(OverviewRowsViewModel.SortField) or nameof(OverviewRowsViewModel.SortDescending)
            && _restored && IsLoaded && ViewModel?.Rows.ScrollOffset > 0)
        {
            QueueRestore();
        }
    }

    private void OnRowsLoaded(object sender, RoutedEventArgs e)
    {
        _panel = (VirtualizingStackPanel)sender;
        QueueRestore();
    }

    private void QueueRestore()
    {
        _restored = false;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, RestorePosition);
    }

    private void RestorePosition()
    {
        _restored = true;
        if (ViewModel is not { } vm || _panel?.ScrollOwner is not { } viewer || !IsLoaded)
        {
            return;
        }

        if (vm.Rows.ScrolledToEnd)
        {
            viewer.ScrollToBottom();
            return;
        }

        if (vm.Rows.ScrollAnchor is not { } anchor
            || vm.Rows.Rows.FirstOrDefault(x => x.Profile.Id == anchor.Id) is not { } row
            || ProfileList.Items.IndexOf(row) is not (>= 0 and var index))
        {
            viewer.ScrollToVerticalOffset(vm.Rows.ScrollOffset);
            return;
        }

        _panel.BringIndexIntoViewPublic(index);
        Dispatcher.BeginInvoke(
            DispatcherPriority.Loaded,
            () =>
            {
                if (IsLoaded && ProfileList.ItemContainerGenerator.ContainerFromItem(row) is FrameworkElement element)
                {
                    var top = element.TranslatePoint(default, viewer).Y;
                    viewer.ScrollToVerticalOffset(viewer.VerticalOffset + top - anchor.Top);
                }
            });
    }

    private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_restored && ViewModel is { } vm && sender is ScrollViewer viewer && ReferenceEquals(sender, e.OriginalSource))
        {
            vm.Rows.ScrollOffset = e.VerticalOffset;
            vm.Rows.ScrolledToEnd = e.VerticalOffset > 0 && Math.Round(viewer.ScrollableHeight - e.VerticalOffset) == 0;
            vm.Rows.ScrollAnchor = vm.Rows.ScrolledToEnd ? null : FindAnchor(viewer);
        }
    }

    private (string Id, double Top)? FindAnchor(ScrollViewer viewer)
    {
        if (_panel is null)
        {
            return null;
        }

        foreach (UIElement child in _panel.Children)
        {
            if (child is ContentPresenter { Content: OverviewRowViewModel row } item)
            {
                var top = item.TranslatePoint(default, viewer).Y;
                if (top <= 0 && (top + item.ActualHeight) > 0)
                {
                    return (row.Profile.Id, top);
                }
            }
        }

        return null;
    }
}
