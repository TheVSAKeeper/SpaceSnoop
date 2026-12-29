using SpaceSnoop.Core.Export;
using System.IO;

namespace SpaceSnoop.Wpf.ViewModels.Scan;

public sealed partial class ScanViewModel
{
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenPickerCommand))]
    [NotifyCanExecuteChangedFor(nameof(CloseScanCommand))]
    private bool _isExporting;

    [ObservableProperty]
    private int _exportProgressPercent;

    [ObservableProperty]
    private string _exportProgressText = string.Empty;

    private CancellationTokenSource? _exportCancellation;

    private bool CanExportFullScan()
    {
        return HasResult && CurrentRoot is not null && !IsBusy;
    }

    [RelayCommand(CanExecute = nameof(CanExportFullScan))]
    private async Task ExportFullScanAsync()
    {
        if (!CanExportFullScan() || CurrentRoot is not { } root)
        {
            return;
        }

        string? path = null;
        CancellationTokenSource? cancellation = null;
        try
        {
            var picker = new ScanExportDialogViewModel(Roots, SelectionTargets);
            if (Roots.Count == 1 && root.TotalDirectoryCount == 0)
            {
                picker.Roots[0].IsChecked = true;
            }
            else if (!await _dialogs.ShowAsync(picker))
            {
                return;
            }

            if (!ValidateSelection(picker))
            {
                return;
            }

            var folders = picker.SelectedFolders();
            path = _filePicker.SaveFile(
                new(Strings.Scan_Export_SaveTitle, Strings.Scan_Export_JsonFilter)
                {
                    DefaultExtension = ".json",
                    FileName = FullScanExport.CreateFileName(folders.Length == 1 ? folders[0].Root.AbsolutePath : "folders"),
                });

            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            if (!ValidateSelection(picker))
            {
                return;
            }

            var files = folders.Sum(static folder => (long)folder.Root.TotalFileCount);
            var directories = folders.Sum(static folder => (long)folder.Root.TotalDirectoryCount);
            var total = files + directories;
            path = Path.GetFullPath(path);
            var cancellationSource = new CancellationTokenSource();
            cancellation = cancellationSource;
            _exportCancellation = cancellationSource;
            ExportProgressPercent = 0;
            ExportProgressText = Strings.Format_Scan_Export_Preparing(total.ToString("N0"));
            StatusCaption = Strings.Format_Scan_Export_StatusWithProgress(ExportProgressText);
            IsExporting = true;

            var progress = new Progress<long>(completed =>
            {
                if (!ReferenceEquals(_exportCancellation, cancellationSource))
                {
                    return;
                }

                ExportProgressPercent = total == 0 ? 100 : (int)Math.Min(100L, completed * 100L / total);
                ExportProgressText = Strings.Format_Scan_Export_Processed(completed.ToString("N0"), total.ToString("N0"));
            });

            await Task.Run(
                () => FullScanExport.SaveFolders(
                    path,
                    folders,
                    AppInfo.Version,
                    progress,
                    cancellationSource.Token,
                    (exception, temporary) => _logger.ScanExportTemporaryFileCleanupFailed(exception, temporary)),
                cancellationSource.Token);

            ExportProgressPercent = 100;
            ExportProgressText = Strings.Format_Scan_Export_SavedSummary(files.ToString("N0"), directories.ToString("N0"));
            _logger.ScanExportCompleted(path, files, directories);
            _notifier.Notify(Strings.Format_Scan_Export_SavedToast(Path.GetFileName(path), files.ToString("N0")), StatusSeverity.Success);
        }
        catch (OperationCanceledException)
        {
            _notifier.Notify(Strings.Scan_Export_CancelledToast);
        }
        catch (Exception exception)
        {
            _logger.ScanExportFailed(exception, path ?? string.Empty);
            _dialogs.Error(Strings.Scan_Export_ErrorTitle, exception.Message);
        }
        finally
        {
            cancellation?.Dispose();
            _exportCancellation = null;

            if (IsExporting)
            {
                StatusCaption = null;
                IsExporting = false;
            }
        }
    }

    private bool ValidateSelection(ScanExportDialogViewModel picker)
    {
        if (CanExportFullScan() && picker.IsCurrent(Roots))
        {
            return true;
        }

        _notifier.Notify(Strings.Scan_Export_Changed, StatusSeverity.Warning);
        return false;
    }

    private bool CanCancelFullScanExport()
    {
        return IsExporting;
    }

    [RelayCommand(CanExecute = nameof(CanCancelFullScanExport))]
    private void CancelFullScanExport()
    {
        _exportCancellation?.Cancel();
    }

    partial void OnIsExportingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CancelCommand));
        OnPropertyChanged(nameof(IsIndeterminate));
        OnPropertyChanged(nameof(ProgressValue));
        CancelFullScanExportCommand.NotifyCanExecuteChanged();
        ExportFullScanCommand.NotifyCanExecuteChanged();
        StartCommand.NotifyCanExecuteChanged();
        BrowseCommand.NotifyCanExecuteChanged();
        RescanCancelledCommand.NotifyCanExecuteChanged();
        Marks.DeleteMarkedCommand.NotifyCanExecuteChanged();
        Duplicates.NotifyScanStateChanged();
    }

    partial void OnExportProgressPercentChanged(int value)
    {
        if (IsExporting)
        {
            OnPropertyChanged(nameof(IsIndeterminate));
            OnPropertyChanged(nameof(ProgressValue));
        }
    }

    partial void OnExportProgressTextChanged(string value)
    {
        if (IsExporting)
        {
            StatusCaption = string.IsNullOrEmpty(value)
                ? Strings.Scan_Export_StatusTitle
                : Strings.Format_Scan_Export_StatusWithProgress(value);
        }
    }
}
