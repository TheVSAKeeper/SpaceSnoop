namespace SpaceSnoop.Wpf.ViewModels.Scan;

public sealed class ScanSortState : IComparer<SpaceBase>
{
    public ScanSortField Field { get; set; } = ScanSortField.Size;

    public bool Invert { get; set; } = true;

    public int Compare(SpaceBase? x, SpaceBase? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null)
        {
            return 1;
        }

        if (y is null)
        {
            return -1;
        }

        var xIsDirectory = x is DirectorySpace;
        var yIsDirectory = y is DirectorySpace;

        if (xIsDirectory != yIsDirectory)
        {
            return xIsDirectory ? -1 : 1;
        }

        var result = Field == ScanSortField.Name
            ? string.Compare(x.Name, y.Name, StringComparison.CurrentCulture)
            : Number(x).CompareTo(Number(y));

        return Invert ? -result : result;
    }

    internal IEnumerable<T> CaptureOrder<T>(T[] items, Func<T, SpaceBase> spaceOf)
    {
        if (items.Length <= 1)
        {
            return items;
        }

        return Field == ScanSortField.Name
            ? OrderByKey(items, spaceOf, static space => space.Name, StringComparer.CurrentCulture)
            : OrderByKey(items, spaceOf, Number, Comparer<long>.Default);
    }

    private long Number(SpaceBase space)
    {
        return Field switch
        {
            ScanSortField.Size => space.TotalSize,
            ScanSortField.CreationDate => space.CreationDate.Ticks,
            ScanSortField.LastAccessTime => space.LastAccessTime.Ticks,
            ScanSortField.FileCount when space is DirectorySpace dir => dir.TotalFileCount,
            _ => 0,
        };
    }

    private IEnumerable<T> OrderByKey<T, TKey>(T[] items, Func<T, SpaceBase> spaceOf, Func<SpaceBase, TKey> keyOf, IComparer<TKey> comparer)
    {
        var keys = new TKey[items.Length];
        var directories = new bool[items.Length];
        var directoryCount = 0;
        for (var index = 0; index < items.Length; index++)
        {
            var space = spaceOf(items[index]);
            if (space is DirectorySpace)
            {
                directories[index] = true;
                directoryCount++;
            }

            keys[index] = keyOf(space);
        }

        if (directoryCount == 0 && Field == ScanSortField.FileCount)
        {
            return items;
        }

        var indices = Enumerable.Range(0, items.Length);
        if (directoryCount == 0 || directoryCount == items.Length)
        {
            return (Invert
                ? indices.OrderByDescending(index => keys[index], comparer)
                : indices.OrderBy(index => keys[index], comparer)).Select(index => items[index]);
        }

        var grouped = indices.OrderByDescending(index => directories[index]);
        return (Invert
            ? grouped.ThenByDescending(index => keys[index], comparer)
            : grouped.ThenBy(index => keys[index], comparer)).Select(index => items[index]);
    }
}
