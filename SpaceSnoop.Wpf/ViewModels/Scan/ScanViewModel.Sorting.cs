namespace SpaceSnoop.Wpf.ViewModels.Scan;

public sealed partial class ScanViewModel
{
    private int _sortVersion;

    internal Task PendingSort { get; private set; } = Task.CompletedTask;

    private void ResortRoots()
    {
        var version = Interlocked.Increment(ref _sortVersion);
        if (Roots.Count > 0)
        {
            PendingSort = ResortAsync(version, PendingSort);
        }
    }

    private async Task ResortAsync(int version, Task previous)
    {
        await previous.ConfigureAwait(false);
        try
        {
            while (version == Volatile.Read(ref _sortVersion))
            {
                var order = await _uiDispatcher.InvokeAsync(() => new ScanTreeOrder(Roots)).ConfigureAwait(false);
                if (order.IsEmpty || version != Volatile.Read(ref _sortVersion))
                {
                    return;
                }

                await Task.Run(order.Sort, CancellationToken.None).ConfigureAwait(false);
                if (version != Volatile.Read(ref _sortVersion)
                    || await _uiDispatcher.InvokeAsync(() => ApplyOrder(order, version)).ConfigureAwait(false))
                {
                    return;
                }
            }
        }
        catch (Exception exception)
        {
            _logger.ScanSortFailed(exception);
            await _uiDispatcher.InvokeAsync(() =>
                {
                    if (version == _sortVersion)
                    {
                        _notifier.Notify(Strings.Scan_Sort_Failed, StatusSeverity.Error);
                    }
                })
                .ConfigureAwait(false);
        }
    }

    private bool ApplyOrder(ScanTreeOrder order, int version)
    {
        if (version != _sortVersion)
        {
            return true;
        }

        var updating = IsUpdatingSelection;
        IsUpdatingSelection = true;
        try
        {
            return order.TryApply(Roots);
        }
        finally
        {
            IsUpdatingSelection = updating;
        }
    }
}
