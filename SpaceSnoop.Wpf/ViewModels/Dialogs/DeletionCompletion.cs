using KeepShell.Services;
using MahApps.Metro.IconPacks;

namespace SpaceSnoop.Wpf.ViewModels.Dialogs;

public enum CompletionAction
{
    None = 0,
    CloseDialog = 1,
    CloseApplication = 2,
    Sleep = 3,
    ShutDown = 4,
}

public sealed partial class DeletionCompletion : ObservableObject
{
    private CompletionAction _pending;

    public IReadOnlyList<EnumOption<CompletionAction>> Choices { get; } =
    [
        new(CompletionAction.None, Strings.Dialog_After_Stay, PackIconLucideKind.FileText, Tooltip: Strings.Dialog_After_Stay),
        new(CompletionAction.CloseDialog, Strings.Dialog_After_Close, PackIconLucideKind.X, Tooltip: Strings.Dialog_After_Close),
        new(CompletionAction.CloseApplication, Strings.Dialog_After_Exit, PackIconLucideKind.LogOut, Tooltip: Strings.Dialog_After_Exit),
        new(CompletionAction.Sleep, Strings.Dialog_After_Sleep, PackIconLucideKind.Moon, Tooltip: Strings.Dialog_After_Sleep),
        new(CompletionAction.ShutDown, Strings.Dialog_After_Shutdown, PackIconLucideKind.Power, Tooltip: Strings.Dialog_After_Shutdown),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedChoice))]
    private CompletionAction _selected;

    public EnumOption<CompletionAction>? SelectedChoice
    {
        get => Choices.Single(choice => choice.Value == Selected);
        set
        {
            if (value is null)
            {
                OnPropertyChanged();
                return;
            }

            Selected = value.Value;
        }
    }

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
            dialogs.Info(Strings.Dialog_After_Label, Strings.Format_Dialog_After_Failed(Choices.Single(choice => choice.Value == action).Label));
        }
    }
}
