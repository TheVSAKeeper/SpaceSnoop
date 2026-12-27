using MahApps.Metro.IconPacks;

namespace SpaceSnoop.Wpf.ViewModels.Scan;

public sealed partial class ScanMarksViewModel
{
    private readonly DeferredDeletion _deferred;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteMarkedCommand))]
    private bool _isSaving;

    public bool HasDeferred => _deferred.Exists;

    public bool ShowReview => HasMarked && !_operations.ConfirmBeforeDelete;

    [RelayCommand]
    private Task ReviewMarkedAsync()
    {
        return CanDeleteMarked() ? ReviewAsync(true) : Task.CompletedTask;
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task SaveDeferredAsync(DeleteRowViewModel[] rows, CancellationToken token)
    {
        IsSaving = true;
        try
        {
            await Task.Run(() => _deferred.Save(rows, token), token);
            foreach (var row in rows)
            {
                row.Space.Restore();
            }

            ScanTreeEditor.RefreshNodeMarks(_roots, rows.Select(row => row.Space));
            RecountMarked();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            ReportListError(exception, Strings.Dialog_Delete_SaveFailed);
        }
        finally
        {
            IsSaving = false;
            OnPropertyChanged(nameof(HasDeferred));
        }
    }

    [RelayCommand]
    private async Task OpenDeferredAsync()
    {
        if (IsSaving || _isScanning())
        {
            return;
        }

        var mode = _operations.DeleteMode;
        var probe = SupportsRecycleBin;
        DeferredItem[] saved;
        DeleteRowViewModel[] rows;
        try
        {
            saved = await Task.Run(_deferred.Read);
            rows = await Task.Run(() => saved.Select(item =>
                new DeleteRowViewModel(item.ForReview(), mode == DeleteMode.Permanent, probe)).ToArray());
        }
        catch (Exception exception)
        {
            ReportListError(exception, Strings.Dialog_Delete_LoadFailed);
            return;
        }

        if (_isScanning() || mode != _operations.DeleteMode || IsSaving)
        {
            return;
        }

        var dialog = _deleteDialogFactory.CreatePrepared(mode == DeleteMode.Permanent, rows, static _ => { });
        dialog.Deferred = saved.ToDictionary(item => item.Path, StringComparer.Ordinal);
        try
        {
            await _dialogs.ShowAsync(dialog);
        }
        finally
        {
            await dialog.StopAsync();
        }

        if (dialog.DeletedItems.Count == 0)
        {
            return;
        }

        var roots = _roots.Select(root => root.Space).OfType<SpaceBase>().ToArray();
        var deleted = new List<SpaceBase>();
        foreach (var item in dialog.DeletedItems)
        {
            var match = ScanLookup.Find(roots, item.AbsolutePath);
            if (match is not null && match.AbsolutePath == item.AbsolutePath)
            {
                deleted.Add(match);
            }
        }

        ApplyDeletionResult(deleted);
        if (deleted.Count == 0)
        {
            _reloadDrives();
        }

        try
        {
            await Task.Run(() => _deferred.RemoveDeleted(saved, dialog.DeletedItems));
            OnPropertyChanged(nameof(HasDeferred));
        }
        catch (Exception exception)
        {
            ReportListError(exception, Strings.Dialog_Delete_UpdateFailed);
            return;
        }

        dialog.Completion.Apply(_dialogs, _logger);
    }

    [RelayCommand]
    private async Task ForgetDeferredAsync()
    {
        var confirm = new ConfirmDialogViewModel(
            Strings.Dialog_Delete_Deferred,
            PackIconLucideKind.Trash2,
            [Strings.Dialog_Delete_ClearHint],
            [
                new(Strings.Settings_Storage_Cancel, ConfirmChoiceKind.Dismissive),
                new(Strings.Dialog_Delete_Clear, ConfirmChoiceKind.Destructive),
            ]);
        if (!await _dialogs.ShowAsync(confirm))
        {
            return;
        }

        try
        {
            _deferred.Forget();
            OnPropertyChanged(nameof(HasDeferred));
        }
        catch (Exception exception)
        {
            ReportListError(exception, Strings.Dialog_Delete_UpdateFailed);
        }
    }

    private void ReportListError(Exception exception, string message)
    {
        _logger.DeferredListFailed(exception);
        _dialogs.Info(Strings.Dialog_Delete_Deferred, message);
    }
}
