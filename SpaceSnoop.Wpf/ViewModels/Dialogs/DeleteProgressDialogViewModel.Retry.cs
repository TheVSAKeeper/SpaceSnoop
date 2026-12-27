using System.IO;

namespace SpaceSnoop.Wpf.ViewModels.Dialogs;

public sealed partial class DeleteProgressDialogViewModel
{
    internal DeleteRowViewModel[]? RetryRows { get; private set; }

    public bool CanRetry => IsFinished && (Cancelled || HasErrors) && Items.Any(row => row.State != DeleteRowState.Done);

    [RelayCommand]
    private async Task RetryAsync(CancellationToken token)
    {
        if (!CanRetry)
        {
            return;
        }

        var remaining = Items.Where(row => row.State != DeleteRowState.Done).ToArray();
        try
        {
            var rows = await Task.Run(() => remaining.Select(row => Recheck(row, token)).ToArray(), token);
            if (!token.IsCancellationRequested)
            {
                RetryRows = rows;
                CloseCommand.Execute(null);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
    }

    private DeleteRowViewModel Recheck(DeleteRowViewModel previous, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            var path = previous.Path;
            var attributes = File.GetAttributes(path);
            if (previous.Space.AbsolutePath != path || previous.IsDirectory != attributes.HasFlag(FileAttributes.Directory)
                || attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new IOException(Strings.Dialog_Delete_Changed);
            }

            if (Deferred is { } saved)
            {
                DeferredDeletion.Verify(saved[path], token);
                return new(previous.Space, _basePermanent, ScanMarksViewModel.SupportsRecycleBin);
            }

            var size = previous.IsDirectory
                ? new DiskSpaceCalculator().Calculate(new DirectoryInfo(path), token).TotalSize
                : new FileInfo(path).Length;
            return new(previous.Space, _basePermanent, ScanMarksViewModel.SupportsRecycleBin, size);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.DeleteItemFailed(exception, previous.Path);
            return new(previous.Space, _basePermanent, previous.IsWithoutRecycleBin)
            {
                Error = Strings.Dialog_Delete_RecheckFailed,
                State = DeleteRowState.Failed,
            };
        }
    }
}
