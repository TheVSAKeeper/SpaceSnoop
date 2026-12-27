using KeepShell.Services;

namespace SpaceSnoop.Wpf.ViewModels.Dialogs;

public enum CompletionAction
{
    None = 0,
    CloseDialog = 1,
    CloseApplication = 2,
    Sleep = 3,
    ShutDown = 4,
}

public sealed class DeletionCompletion
{
    private CompletionAction _pending;

    public IReadOnlyDictionary<CompletionAction, string> Choices { get; } = new Dictionary<CompletionAction, string>
    {
        [CompletionAction.None] = Strings.Dialog_After_Stay,
        [CompletionAction.CloseDialog] = Strings.Dialog_After_Close,
        [CompletionAction.CloseApplication] = Strings.Dialog_After_Exit,
        [CompletionAction.Sleep] = Strings.Dialog_After_Sleep,
        [CompletionAction.ShutDown] = Strings.Dialog_After_Shutdown,
    };

    public CompletionAction Selected { get; set; }

    internal void Finish(OperationDialogViewModelBase dialog, bool complete)
    {
        if (complete && dialog.IsFinished && !dialog.HasErrors && !dialog.CancelRequested && Selected != CompletionAction.None)
        {
            _pending = Selected;
            dialog.CloseCommand.Execute(null);
        }
    }

    internal CompletionAction Take()
    {
        var action = _pending;
        _pending = CompletionAction.None;
        return action;
    }

    internal void Apply(IDialogService dialogs, ILogger logger)
    {
        var action = Take();
        try
        {
            PowerControl.Apply(action);
        }
        catch (Exception exception)
        {
            logger.CompletionActionFailed(exception, action);
            dialogs.Info(Strings.Dialog_After_Label, Strings.Format_Dialog_After_Failed(Choices[action]));
        }
    }
}
