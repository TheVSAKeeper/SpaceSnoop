namespace SpaceSnoop.Wpf.ViewModels.Dialogs;

public sealed partial class DeletionStop(OperationDialogViewModelBase operation) : ObservableObject
{
    private volatile TaskCompletionSource? _decision;

    [ObservableProperty]
    private bool _isConfirming;

    [ObservableProperty]
    private bool _canAsk = true;

    internal void Wait(CancellationToken token)
    {
        try
        {
            _decision?.Task.Wait(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
    }

    internal Task WaitAsync(CancellationToken token)
    {
        return _decision?.Task.WaitAsync(token) ?? Task.CompletedTask;
    }

    [RelayCommand]
    private void Ask()
    {
        if (!operation.IsRunning || operation.CancelRequested || IsConfirming)
        {
            return;
        }

        _decision = new(TaskCreationOptions.RunContinuationsAsynchronously);
        IsConfirming = true;
    }

    [RelayCommand]
    private void Confirm()
    {
        if (IsConfirming && operation.IsRunning)
        {
            CanAsk = false;
            operation.CancelRunCommand.Execute(null);
        }

        Continue();
    }

    internal void Finish(DeletionCompletion completion)
    {
        if (IsConfirming)
        {
            completion.Selected = CompletionAction.None;
        }

        Continue();
    }

    [RelayCommand]
    private void Continue()
    {
        var pending = _decision;
        _decision = null;
        IsConfirming = false;
        pending?.TrySetResult();
    }
}
