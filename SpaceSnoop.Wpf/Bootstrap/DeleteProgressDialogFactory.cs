using KeepShell.Diagnostics;

namespace SpaceSnoop.Wpf.Bootstrap;

public sealed class DeleteProgressDialogFactory(
    PerformanceMonitor monitor,
    PerformanceOperations operations,
    ShellPreferences preferences,
    IUiDispatcher uiDispatcher,
    ILogger<DeleteProgressDialogViewModel> logger)
{
    public DeleteProgressDialogViewModel Create(
        IReadOnlyList<SpaceBase> items,
        bool permanent,
        Action<SpaceBase>? unmark = null,
        IReadOnlySet<SpaceBase>? withoutRecycleBin = null)
    {
        return new(
            items,
            permanent,
            monitor,
            operations,
            preferences,
            uiDispatcher,
            logger,
            unmark,
            withoutRecycleBin);
    }

    internal DeleteProgressDialogViewModel CreatePrepared(bool permanent, DeleteRowViewModel[] rows, Action<SpaceBase> unmark)
    {
        return new(permanent, rows, monitor, operations, preferences, uiDispatcher, logger, unmark);
    }
}
