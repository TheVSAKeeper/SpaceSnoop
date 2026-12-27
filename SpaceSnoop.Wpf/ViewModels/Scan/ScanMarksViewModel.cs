using KeepShell.Services;
using System.Collections.ObjectModel;

namespace SpaceSnoop.Wpf.ViewModels.Scan;

public sealed partial class ScanMarksViewModel : ObservableObject
{
    private readonly IDialogService _dialogs;
    private readonly DeleteProgressDialogFactory _deleteDialogFactory;
    private readonly OperationPreferences _operations;
    private readonly ILogger _logger;
    private readonly ScanNodeFactory _nodeFactory;
    private readonly ObservableCollection<ScanNodeViewModel> _roots;
    private readonly ScanSummaryViewModel _summary;
    private readonly ScanTreemapViewModel _treemap;
    private readonly Func<ScanNodeViewModel?> _selectedNode;
    private readonly Action<ScanNodeViewModel?> _setSelectedNode;
    private readonly Action _clearHasResult;
    private readonly Func<bool> _isScanning;
    private readonly Action _reloadDrives;
    private long _markedBytes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMarked))]
    [NotifyPropertyChangedFor(nameof(ShowReview))]
    [NotifyPropertyChangedFor(nameof(DeleteHint))]
    [NotifyCanExecuteChangedFor(nameof(DeleteMarkedCommand))]
    private int _markedCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeleteHint))]
    private string _markedSizeText = string.Empty;

    internal event Action<IReadOnlySet<SpaceBase>>? ItemsDeleted;

    public bool HasMarked => MarkedCount > 0;

    public string DeleteHint => HasMarked
        ? Strings.Format_Scan_Marks_DeleteHint(MarkedCount, Strings.Format_Scan_Inspector_ObjectWord(MarkedCount), MarkedSizeText)
        : Strings.Scan_Marks_DeleteEmptyHint;

    internal static Func<string, bool> SupportsRecycleBin { get; set; } = RecycleBin.SupportsRecycleBin;

    internal ScanMarksViewModel(
        IDialogService dialogs,
        DeleteProgressDialogFactory deleteDialogFactory,
        OperationPreferences operations,
        ILogger logger,
        ScanNodeFactory nodeFactory,
        ObservableCollection<ScanNodeViewModel> roots,
        ScanSummaryViewModel summary,
        ScanTreemapViewModel treemap,
        Func<ScanNodeViewModel?> selectedNode,
        Action<ScanNodeViewModel?> setSelectedNode,
        Action clearHasResult,
        Func<bool> isScanning,
        Action reloadDrives,
        string? deferredFile = null)
    {
        _dialogs = dialogs;
        _deleteDialogFactory = deleteDialogFactory;
        _operations = operations;
        _logger = logger;
        _nodeFactory = nodeFactory;
        _roots = roots;
        _summary = summary;
        _treemap = treemap;
        _selectedNode = selectedNode;
        _setSelectedNode = setSelectedNode;
        _clearHasResult = clearHasResult;
        _isScanning = isScanning;
        _reloadDrives = reloadDrives;
        _deferred = new(deferredFile ?? System.IO.Path.Combine(AppStorage.DataDirectory, "deferred-deletion.dat"));
        _operations.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(OperationPreferences.ConfirmBeforeDelete))
            {
                OnPropertyChanged(nameof(ShowReview));
            }
        };

        nodeFactory.MarkSnapshot = CaptureMarks;
        nodeFactory.MarksChanged += RecountMarked;
    }

    internal void RecountMarked()
    {
        Recount(ScanTreeEditor.CollectMarked(_roots));
    }

    internal void RecountMarkedAfterScan(ScanNodeViewModel freshRoot, List<SpaceBase> transferred)
    {
        if (!HasMarked && transferred.Count == 0)
        {
            return;
        }

        var marked = ScanTreeEditor.CollectMarked(_roots, freshRoot);
        marked.AddRange(transferred);
        Recount(marked);
    }

    internal void ApplyDeletionResult(IReadOnlyList<SpaceBase> deletedItems)
    {
        if (deletedItems.Count == 0)
        {
            return;
        }

        _logger.DeletionResultApplied(deletedItems.Count);

        var deletedSet = new HashSet<SpaceBase>(ReferenceEqualityComparer.Instance);

        foreach (var item in deletedItems)
        {
            deletedSet.Add(item);
        }

        var selected = _selectedNode();

        if (selected?.Space is not null && deletedSet.Contains(selected.Space))
        {
            _setSelectedNode(null);
        }

        foreach (var item in deletedItems)
        {
            if (item.Parent is DirectorySpace parentDir)
            {
                parentDir.Remove(item);
            }
        }

        var rootsToRemove = new List<ScanNodeViewModel>();

        foreach (var rootVm in _roots)
        {
            if (rootVm.Space is not null && deletedSet.Contains(rootVm.Space))
            {
                rootsToRemove.Add(rootVm);
            }
            else
            {
                ScanTreeEditor.RefreshNodeAfterDeletion(rootVm, deletedSet);
            }
        }

        foreach (var rootVm in rootsToRemove)
        {
            _roots.Remove(rootVm);
        }

        var resultPath = ScanTreeEditor.NormalizePath(_summary.ResultPath);
        var resultRoot = _roots.FirstOrDefault(r => ScanTreeEditor.SamePath(ScanTreeEditor.NormalizePath(r.AbsolutePath), resultPath));

        if (resultRoot?.Space is DirectorySpace resultDir)
        {
            _summary.Refresh(resultDir);
        }
        else if (rootsToRemove.Any(r => ScanTreeEditor.SamePath(ScanTreeEditor.NormalizePath(r.AbsolutePath), resultPath)))
        {
            _clearHasResult();
        }

        _treemap.RefreshAfterDeletion(deletedSet);
        ItemsDeleted?.Invoke(deletedSet);
        RecountMarked();
        _reloadDrives();
    }

    internal ScanMarkScopeSnapshot CaptureScopeMarks(SpaceBase root, SpaceBase space)
    {
        var scope = ScanTreeEditor.FindMarkScope(root, space);

        if (ReferenceEquals(scope, root) && !scope.IsDeleted)
        {
            var occurrences = _roots.Count(node => ReferenceEquals(node.Space, root));

            if (occurrences == 0)
            {
                return new(root, scope, 0, 0);
            }

            var others = ScanTreeEditor.CollectMarked(_roots.Where(node => !ReferenceEquals(node.Space, root)));
            return new(
                root,
                scope,
                (MarkedCount - others.Count) / occurrences,
                (_markedBytes - others.Sum(static item => item.TotalSize)) / occurrences);
        }

        var snapshot = ScanTreeEditor.CaptureMarks(root, scope, _nodeFactory.MarksPresent);
        return new(snapshot.Root, snapshot.Scope, snapshot.Count, snapshot.Bytes);
    }

    internal void UnmarkFromDialog(SpaceBase item)
    {
        if (!item.IsDeleted)
        {
            return;
        }

        item.Restore();
        ScanTreeEditor.RefreshNodeMarks(_roots, [item]);
        RecountMarked();
    }

    private ScanMarkSnapshot CaptureMarks(SpaceBase root, SpaceBase space)
    {
        var scope = CaptureScopeMarks(root, space);
        return new(scope.Root, scope.Scope, scope.Count, scope.Bytes);
    }

    private void RecountMarked(ScanMarkSnapshot before)
    {
        var scopes = before.Scopes;

        if (scopes.Count == 0)
        {
            return;
        }

        var deltaCount = 0;
        var deltaBytes = 0L;
        var anyOccurrence = false;

        foreach (var item in scopes)
        {
            var occurrences = _roots.Count(root => ReferenceEquals(root.Space, item.Root));

            if (occurrences == 0)
            {
                continue;
            }

            anyOccurrence = true;
            var marked = ScanTreeEditor.CollectMarked(item.Scope);
            var bytes = marked.Sum(static entry => entry.TotalSize);
            deltaCount += (marked.Count - item.Count) * occurrences;
            deltaBytes += (bytes - item.Bytes) * occurrences;
        }

        if (!anyOccurrence)
        {
            return;
        }

        ApplyMarkedTotals(
            MarkedCount + deltaCount,
            _markedBytes + deltaBytes);
    }

    private void Recount(List<SpaceBase> marked)
    {
        ApplyMarkedTotals(marked.Count, marked.Sum(static item => item.TotalSize));
    }

    private void ApplyMarkedTotals(int count, long bytes)
    {
        _markedBytes = bytes;
        _nodeFactory.MarksPresent = count > 0;
        MarkedCount = count;
        MarkedSizeText = count > 0 ? SizeFormatter.Format(bytes) : string.Empty;
        _treemap?.RefreshMarks();
    }

    private bool CanDeleteMarked()
    {
        return !_isScanning() && !IsSaving && MarkedCount > 0;
    }

    [RelayCommand(CanExecute = nameof(CanDeleteMarked))]
    private Task DeleteMarkedAsync()
    {
        return ReviewAsync(false);
    }

    private async Task ReviewAsync(bool forceReview)
    {
        var marked = ScanTreeEditor.CollectMarked(_roots);

        if (marked.Count == 0)
        {
            _logger.NothingMarkedForDeletion();
            _dialogs.Info(Strings.Scan_Marks_DeleteDialogTitle, Strings.Scan_Marks_DeleteNothingMarked);
            return;
        }

        var probe = SupportsRecycleBin;
        var mode = _operations.DeleteMode;
        var modePermanent = mode == DeleteMode.Permanent;
        var confirm = _operations.ConfirmBeforeDelete;
        var rows = await Task.Run(() =>
            marked.Select(item => new DeleteRowViewModel(item, modePermanent, probe)).ToArray());

        if (!CanDeleteMarked()
            || mode != _operations.DeleteMode
            || !marked.SequenceEqual(ScanTreeEditor.CollectMarked(_roots), ReferenceEqualityComparer.Instance)
            || rows.Any(row => row.SizeBytes != row.Space.TotalSize || !string.Equals(row.Path, row.Space.AbsolutePath, StringComparison.Ordinal)))
        {
            return;
        }

        var dialog = _deleteDialogFactory.CreatePrepared(modePermanent, rows, UnmarkFromDialog);
        _logger.DeletionRequested(marked.Count, modePermanent || dialog.ForcedByNetwork);

        if (!forceReview && !confirm && !_operations.ConfirmBeforeDelete && !dialog.ForcedByNetwork)
        {
            dialog.StartCommand.Execute(null);
        }

        var (last, deleted) = await ShowDeletionAsync(dialog, modePermanent, UnmarkFromDialog);
        ApplyDeletionResult(deleted);

        if (last.DeferRequested)
        {
            await SaveDeferredCommand.ExecuteAsync(last.Items.ToArray());
            return;
        }

        last.Completion.Apply(_dialogs, _logger);
    }

    private async Task<(DeleteProgressDialogViewModel Last, List<SpaceBase> Deleted)> ShowDeletionAsync(
        DeleteProgressDialogViewModel dialog, bool permanent, Action<SpaceBase> unmark)
    {
        var deleted = new List<SpaceBase>();
        while (true)
        {
            try
            {
                await _dialogs.ShowAsync(dialog);
            }
            finally
            {
                dialog.RetryCommand.Cancel();
                await dialog.StopAsync();
            }

            deleted.AddRange(dialog.DeletedItems);
            if (dialog.RetryRows is not { Length: > 0 } rows)
            {
                return (dialog, deleted);
            }

            var next = _deleteDialogFactory.CreatePrepared(permanent, rows, unmark);
            next.Deferred = dialog.Deferred;
            dialog = next;
        }
    }
}
