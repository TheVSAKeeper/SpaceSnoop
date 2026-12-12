using System.Collections;
using System.Collections.Specialized;

namespace SpaceSnoop.Wpf.ViewModels.Sync;

internal readonly record struct SyncRowItem(object Source, int Indent, bool Expanded = false);

public sealed class SyncRowList : ObservableObject, IReadOnlyList<SyncNodeViewModel>, IList, INotifyCollectionChanged
{
    private readonly ISyncRowHost _host;
    private Dictionary<int, SyncNodeViewModel> _realized = [];
    private List<SyncRowItem> _items = [];
    private SyncRowsRequest? _request;

    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    public int Count => _items.Count;

    internal int RealizedCount => _realized.Count;

    internal bool IsResetting { get; private set; }

    internal bool IsAwaitingReplacement { get; private set; }

    bool IList.IsFixedSize => true;
    bool IList.IsReadOnly => true;
    bool ICollection.IsSynchronized => false;
    object ICollection.SyncRoot => this;

    public SyncNodeViewModel this[int index]
    {
        get
        {
            if (!_realized.TryGetValue(index, out var row))
            {
                row = CreateRow(_items[index], _request!);
                _realized.Add(index, row);
            }

            return row;
        }
    }

    object? IList.this[int index]
    {
        get => this[index];
        set => throw new NotSupportedException();
    }

    internal SyncRowList(ISyncRowHost host)
    {
        _host = host;
    }

    public IEnumerator<SyncNodeViewModel> GetEnumerator()
    {
        for (var index = 0; index < Count; index++)
        {
            yield return this[index];
        }
    }

    internal void Replace(SyncRowsRequest? request, List<SyncRowItem> items, bool awaitingReplacement = false)
    {
        var emptyAgain = Count == 0 && items.Count == 0 && _request is not null && request is not null;
        IsAwaitingReplacement = awaitingReplacement;
        _request = request;
        _items = items;

        if (emptyAgain)
        {
            return;
        }

        _realized = [];
        OnPropertyChanged(nameof(Count));
        OnPropertyChanged("Item[]");
        IsResetting = true;
        try
        {
            CollectionChanged?.Invoke(this, new(NotifyCollectionChangedAction.Reset));
        }
        finally
        {
            IsResetting = false;
        }
    }

    internal void RefreshSubtreeActions()
    {
        foreach (var row in _realized.Values.Where(static row => row.IsDirectory).ToArray())
        {
            row.RefreshSubtreeAction();
        }
    }

    internal void RefreshPlanAccess()
    {
        foreach (var row in _realized.Values.ToArray())
        {
            row.RefreshPlanAccess();
        }
    }

    internal void RefreshActions()
    {
        foreach (var row in _realized.Values.ToArray())
        {
            row.RefreshAction();
        }
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    int IList.IndexOf(object? value)
    {
        foreach (var (index, row) in _realized)
        {
            if (ReferenceEquals(row, value))
            {
                return index;
            }
        }

        return -1;
    }

    bool IList.Contains(object? value)
    {
        return ((IList)this).IndexOf(value) >= 0;
    }

    void ICollection.CopyTo(Array array, int index)
    {
        foreach (var row in this)
        {
            array.SetValue(row, index++);
        }
    }

    int IList.Add(object? value)
    {
        throw new NotSupportedException();
    }

    void IList.Clear()
    {
        throw new NotSupportedException();
    }

    void IList.Insert(int index, object? value)
    {
        throw new NotSupportedException();
    }

    void IList.Remove(object? value)
    {
        throw new NotSupportedException();
    }

    void IList.RemoveAt(int index)
    {
        throw new NotSupportedException();
    }

    private SyncNodeViewModel CreateRow(SyncRowItem item, SyncRowsRequest request)
    {
        if (item.Source is SyncNodeViewModel header)
        {
            return header;
        }

        var outcome = request.Outcomes.GetValueOrDefault(item.Source);

        if (item.Source is FileComparison file)
        {
            return new(file, item.Indent, _host, request.FlatView)
            {
                Outcome = outcome,
            };
        }

        var directory = (DirectoryComparison)item.Source;
        var sizes = request.FlatView ? default : request.DirSizeCache?.GetValueOrDefault(directory);
        return new(directory, item.Indent, item.Expanded, sizes?.Left ?? 0, sizes?.Right ?? 0, _host, request.FlatView)
        {
            Outcome = outcome,
        };
    }
}
