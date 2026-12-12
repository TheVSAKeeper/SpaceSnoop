namespace SpaceSnoop.Wpf.ViewModels.Overview;

public sealed partial class OverviewRowGroup(string name, bool expanded) : ObservableObject
{
    private IReadOnlyList<OverviewRowViewModel> _items = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibleItems))]
    private bool _isExpanded = expanded;

    public string Name { get; } = name;

    public int ItemCount => _items.Count;

    public bool HasHeader { get; private set; }

    public IReadOnlyList<OverviewRowViewModel> VisibleItems => IsExpanded || !HasHeader ? _items : [];

    internal void Update(IEnumerable<OverviewRowViewModel> source, bool grouped)
    {
        var items = source.ToArray();
        var hasHeader = grouped && items.Length > 0;

        if (hasHeader == HasHeader && items.SequenceEqual(_items))
        {
            return;
        }

        _items = items;
        HasHeader = hasHeader;
        OnPropertyChanged(nameof(ItemCount));
        OnPropertyChanged(nameof(HasHeader));
        OnPropertyChanged(nameof(VisibleItems));
    }
}
