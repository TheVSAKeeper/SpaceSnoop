using KeepShell.Services.Modal;
using SpaceSnoop.Core.Export;

namespace SpaceSnoop.Wpf.ViewModels.Dialogs;

public sealed partial class ScanExportDialogViewModel : ObservableObject, IDialogViewModel, IAcceptableDialog
{
    private readonly HashSet<Folder> _selected = [];

    public event EventHandler<bool>? RequestClose;

    public IReadOnlyList<Folder> Roots { get; }

    public string Summary => Strings.Format_Scan_Export_FolderCount(_selected.Count);

    internal ScanExportDialogViewModel(IReadOnlyList<ScanNodeViewModel> roots, IEnumerable<ScanNodeViewModel> selection)
    {
        Roots = roots.Select(node => new Folder(this, node, (DirectorySpace)node.Space!, null)).ToArray();
        var paths = new Dictionary<(SpaceBase Root, DirectorySpace Directory), bool>();
        foreach (var node in selection)
        {
            if (node.Root is not { } root || node.Space is not DirectorySpace directory)
            {
                continue;
            }

            paths[(root, directory)] = true;
            while (!ReferenceEquals(directory, root) && directory.Parent is DirectorySpace parent && paths.TryAdd((root, parent), false))
            {
                directory = parent;
            }
        }

        foreach (var root in Roots)
        {
            root.ApplySelection(paths);
        }

        if (_selected.Count == 0)
        {
            Roots[0].IsExpanded = true;
        }
    }

    internal bool IsCurrent(IReadOnlyList<ScanNodeViewModel> roots)
    {
        return _selected.Count > 0 && _selected.All(item => roots.Contains(item.Source)
            && ScanNodeViewModel.IsAttachedToRoot(item.Source.Space!, item.Directory));
    }

    internal FullScanExport.Folder[] SelectedFolders()
    {
        return _selected.Select(item =>
        {
            var notes = item.Source.Result?.Notes ?? ScanNotes.ForTraversal(1);
            var parallelism = Math.Max(1, notes.Parallelism);
            return new FullScanExport.Folder(item.Directory,
                new(ScanExport.DefaultDepth, parallelism > 1, parallelism, notes.Engine),
                ScanExportNotes.From(notes.ExtraNameBytes, notes.DroppedObjects, notes.DroppedBytes, notes.UnknownSizeFiles, notes.PartialRecords));
        }).ToArray();
    }

    public bool TryAccept()
    {
        if (!CanContinue())
        {
            return false;
        }

        Continue();
        return true;
    }

    private bool CanContinue() => _selected.Count > 0;

    [RelayCommand(CanExecute = nameof(CanContinue))]
    private void Continue()
    {
        RequestClose?.Invoke(this, true);
    }

    [RelayCommand]
    private void Cancel()
    {
        RequestClose?.Invoke(this, false);
    }

    public sealed partial class Folder : ObservableObject
    {
        private readonly ScanExportDialogViewModel _owner;
        private readonly Folder? _parent;
        private Folder[]? _children;
        private bool? _isChecked;
        private bool _canSelect;

        [ObservableProperty]
        private bool _isExpanded;

        internal DirectorySpace Directory { get; }

        internal ScanNodeViewModel Source { get; }

        public string Name => _parent is null ? Directory.AbsolutePath : Directory.Name;

        public string Path => Directory.AbsolutePath;

        public string Size => SizeFormatter.Format(Directory.TotalSize);

        public bool IsSelected => _owner._selected.Contains(this);

        public bool CanSelect => _canSelect;

        public bool? IsChecked
        {
            get => _isChecked;
            set
            {
                if (!CanSelect || !SetProperty(ref _isChecked, value == true))
                {
                    return;
                }

                if (value == true)
                {
                    _owner._selected.Add(this);
                }
                else
                {
                    _owner._selected.Remove(this);
                }

                OnPropertyChanged(nameof(IsSelected));
                IncludeChildren(value == true);
                for (var parent = _parent; parent is not null; parent = parent._parent)
                {
                    bool? state = parent._children!.Any(child => child.IsChecked != false) ? null : false;
                    parent.SetProperty(ref parent._isChecked, state, nameof(IsChecked));
                }

                _owner.OnPropertyChanged(nameof(Summary));
                _owner.ContinueCommand.NotifyCanExecuteChanged();
            }
        }

        public IReadOnlyList<Folder?> Children
        {
            get
            {
                if (_children is not null)
                {
                    return _children;
                }

                return Directory.TotalDirectoryCount > 0 ? [null] : [];
            }
        }

        internal Folder(ScanExportDialogViewModel owner, ScanNodeViewModel source, DirectorySpace directory, Folder? parent)
        {
            _owner = owner;
            Source = source;
            Directory = directory;
            _parent = parent;
            _canSelect = parent?.IsChecked != true;
            _isChecked = !_canSelect;
        }

        partial void OnIsExpandedChanged(bool value)
        {
            if (value && _children is null)
            {
                _children = Directory.SubDirectories
                    .OrderBy(static child => child.Name, StringComparer.CurrentCultureIgnoreCase)
                    .Select(child => new Folder(_owner, Source, child, this))
                    .ToArray();
                OnPropertyChanged(nameof(Children));
            }
        }

        internal void ApplySelection(Dictionary<(SpaceBase Root, DirectorySpace Directory), bool> paths)
        {
            if (!paths.TryGetValue((Source.Space!, Directory), out var selected))
            {
                return;
            }

            if (selected)
            {
                _isChecked = true;
                _owner._selected.Add(this);
                return;
            }

            _isChecked = null;
            IsExpanded = true;
            foreach (var child in _children!)
            {
                child.ApplySelection(paths);
            }
        }

        private void IncludeChildren(bool included)
        {
            foreach (var child in _children ?? [])
            {
                if (_owner._selected.Remove(child))
                {
                    child.OnPropertyChanged(nameof(IsSelected));
                }

                child.SetProperty(ref child._canSelect, !included, nameof(CanSelect));
                child.SetProperty(ref child._isChecked, included, nameof(IsChecked));
                child.IncludeChildren(included);
            }
        }
    }
}
