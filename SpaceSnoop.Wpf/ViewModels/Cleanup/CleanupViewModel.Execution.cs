using System.IO;

namespace SpaceSnoop.Wpf.ViewModels.Cleanup;

public sealed partial class CleanupViewModel
{
    [RelayCommand]
    private void OpenFolder(CleanupTargetViewModel? row)
    {
        if (row is not { HasPath: true, Path.Length: > 0 })
        {
            return;
        }

        if (!_shell.Open(row.Path))
        {
            _notifier.Notify(Strings.Format_Cleanup_Windows_OpenFailed(row.Path), StatusSeverity.Warning);
        }
    }

    [RelayCommand]
    private void OpenSystemTool(CleanupTargetViewModel? row)
    {
        if (row is not { IsUnsupported: true })
        {
            return;
        }

        var drive = Path.GetPathRoot(row.Path)?.TrimEnd('\\');

        var tool = Path.Combine(Environment.SystemDirectory, "cleanmgr.exe");

        if (string.IsNullOrEmpty(drive) || !_shell.Start(tool, "/d", drive))
        {
            _notifier.Notify(Strings.Cleanup_Windows_DiskCleanupFailed, StatusSeverity.Warning);
        }
    }

    [RelayCommand]
    private void SelectAll()
    {
        _selection.Apply(Targets, static row => row.IsSelected = row.CanClean);
    }

    [RelayCommand]
    private void ClearSelection()
    {
        _selection.Apply(Targets, static row => row.IsSelected = false);
    }

    [RelayCommand]
    private Task CleanOneAsync(CleanupTargetViewModel? row)
    {
        return row is null || !row.CanClean || IsBusy
            ? Task.CompletedTask
            : RunCleanupAsync([row]);
    }

    [RelayCommand(CanExecute = nameof(CanClean))]
    private Task CleanSelectedAsync()
    {
        return RunCleanupAsync(SelectedRows());
    }

    private async Task RunCleanupAsync(IReadOnlyList<CleanupTargetViewModel> rows)
    {
        while (rows.Count > 0 && !IsBusy)
        {
            var bytes = rows.Sum(static x => x.SizeBytes);
            var files = rows.Sum(static x => x.Files);
            var confirm = CleanupConfirm.Build(rows, bytes, files, null);

            if (!await _dialogs.ShowAsync(confirm) || IsBusy || rows.Any(row => !Targets.Contains(row) || !row.CanClean))
            {
                return;
            }

            var dialog = await RunConfirmedAsync(rows, bytes, files, CancellationToken.None, false);
            if (!dialog.RetryRequested)
            {
                return;
            }

            rows = rows.Where(row => Targets.Contains(row) && row.CanClean).ToArray();
        }
    }

    private async Task<CleanupProgressDialogViewModel> RunConfirmedAsync(
        IReadOnlyList<CleanupTargetViewModel> rows,
        long bytes,
        int files,
        CancellationToken cancellationToken,
        bool automated)
    {
        var dialog = _dialogFactory.Create(new([.. rows.Select(static x => x.Model)], bytes, files, cancellationToken));

        IsBusy = true;

        try
        {
            if (automated)
            {
                await RunDialogForAutomationAsync(dialog);
            }
            else
            {
                await _dialogs.ShowAsync(dialog);
            }
        }
        finally
        {
            await dialog.StopAsync();
            IsBusy = false;
        }

        _uiDispatcher.Invoke(() => _notifier.Notify(
            dialog.StatusText,
            dialog.HasErrors || dialog.WasCancelled || dialog.FreedBytes == 0 ? StatusSeverity.Warning : StatusSeverity.Success));

        var verified = await RemeasureAfterCleanupAsync(rows, dialog.StatusText, cancellationToken);
        if (!automated)
        {
            if (verified)
            {
                dialog.Completion.Apply(_dialogs, _logger);
            }
            else if (dialog.Completion.Take() is CompletionAction.Sleep or CompletionAction.ShutDown or CompletionAction.CloseApplication)
            {
                _logger.CleanupCompletionBlocked();
                _notifier.Notify(Strings.Dialog_After_Blocked, StatusSeverity.Warning);
            }
        }

        return dialog;
    }

    private async Task<bool> RemeasureAfterCleanupAsync(
        IReadOnlyList<CleanupTargetViewModel> rows,
        string summary,
        CancellationToken cancellationToken)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _measureCts = cancellation;
        ProgressValue = 0;
        ProgressMax = Math.Max(rows.Count, 1);
        IsBusy = true;
        StatusText = summary;

        try
        {
            foreach (var row in rows)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                StatusText = Strings.Format_Cleanup_Windows_RemeasureProgress(summary, ProgressValue + 1, ProgressMax, row.Name);
                await MeasureRowAsync(row, cancellation.Token);
                ProgressValue++;
            }

            StatusText = summary;
            return !cancellation.IsCancellationRequested && rows.All(static row => row.IsAvailable && !row.HasUnreadable && row.Files == 0);
        }
        catch (OperationCanceledException)
        {
            StatusText = Strings.Format_Cleanup_Windows_RemeasureCancelled(summary);
            return false;
        }
        finally
        {
            _measureCts = null;
            IsBusy = false;
            ApplyPendingRebuild();
        }
    }
}
