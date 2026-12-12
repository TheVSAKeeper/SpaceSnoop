namespace SpaceSnoop.Wpf.ViewModels.Scan;

internal sealed class ScanTreeOrder
{
    private readonly ScanNodeViewModel[] _roots;
    private readonly List<Branch> _branches = [];

    internal ScanTreeOrder(IEnumerable<ScanNodeViewModel> roots)
    {
        _roots = roots.ToArray();
        foreach (var root in _roots)
        {
            root.CaptureOrder(this);
        }
    }

    internal bool IsEmpty => _branches.Count == 0;

    internal void Include(ScanNodeViewModel parent, ScanSortState sort)
    {
        _branches.Add(new(parent, sort));
    }

    internal void Sort()
    {
        foreach (var branch in _branches)
        {
            branch.Sort();
        }
    }

    internal bool TryApply(IEnumerable<ScanNodeViewModel> roots)
    {
        if (!roots.SequenceEqual(_roots) || _branches.Exists(static branch => !branch.IsCurrent))
        {
            return false;
        }

        foreach (var branch in _branches)
        {
            branch.Apply();
        }

        return true;
    }

    private sealed class Branch
    {
        private readonly ScanNodeViewModel _parent;
        private readonly ScanNodeViewModel[] _original;
        private readonly IEnumerable<ScanNodeViewModel> _order;
        private readonly long _size;
        private readonly int _files;
        private ScanNodeViewModel[]? _sorted;

        internal Branch(ScanNodeViewModel parent, ScanSortState sort)
        {
            _parent = parent;
            _original = parent.Children.ToArray();
            _order = sort.CaptureOrder(_original, static child => child.Space!);
            var directory = (DirectorySpace)parent.Space!;
            _size = directory.TotalSize;
            _files = directory.TotalFileCount;
        }

        internal bool IsCurrent => _parent.Space is DirectorySpace directory
            && directory.TotalSize == _size
            && directory.TotalFileCount == _files
            && _parent.Children.SequenceEqual(_original);

        internal void Sort()
        {
            var sorted = _order.ToArray();
            if (!_original.AsSpan().SequenceEqual(sorted))
            {
                _sorted = sorted;
            }
        }

        internal void Apply()
        {
            if (_sorted is not null)
            {
                _parent.ApplyOrder(_sorted);
            }
        }
    }
}
