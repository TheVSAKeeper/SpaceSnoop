namespace SpaceSnoop.Wpf.ViewModels.Scan;

public sealed partial class ScanViewModel
{
    private bool CanCloseScan(ScanNodeViewModel? node)
    {
        return !IsBusy && !_isPreparing && !Marks.IsSaving && node?.Result is not null && Roots.Contains(node);
    }

    [RelayCommand(CanExecute = nameof(CanCloseScan))]
    private void CloseScan(ScanNodeViewModel? node)
    {
        if (node?.Space is not DirectorySpace directory || !CanCloseScan(node))
        {
            return;
        }

        var marked = Marks.HasMarked && ScanTreeEditor.HasMarkedSelfOrChild(directory);
        if (marked && (!_dialogs.Confirm(Strings.Scan_Ctx_Close, Strings.Format_Scan_Ctx_CloseMarked(node.AbsolutePath))
            || !CanCloseScan(node)))
        {
            return;
        }

        var current = ReferenceEquals(node, Roots[0]);
        Roots.Remove(node);
        if (marked)
        {
            ScanTreeEditor.RestoreUnownedMarksInStore(Roots, directory);
            Marks.RecountMarked();
        }

        Treemap.RefreshAfterDeletion([directory]);
        if (!current)
        {
            return;
        }

        CancelPendingMemoryReturn();
        Duplicates.Clear();
        if (CurrentRoot is { } remaining && CurrentResult is { } result)
        {
            Summary.Apply(remaining, result.Elapsed, result.Traversal, Roots[0].Drive, result.Notes);
            SelectedDrive = remaining.AbsolutePath;
        }
        else
        {
            Summary.Clear();
            HasResult = false;
        }
    }
}
