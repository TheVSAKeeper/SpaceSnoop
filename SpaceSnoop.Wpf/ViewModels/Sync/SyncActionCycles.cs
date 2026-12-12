namespace SpaceSnoop.Wpf.ViewModels.Sync;

internal static class SyncActionCycles
{
    private static readonly SyncAction[] LeftOnlyActions = [SyncAction.CopyToRight, SyncAction.Skip, SyncAction.DeleteLeft];
    private static readonly SyncAction[] RightOnlyActions = [SyncAction.CopyToLeft, SyncAction.Skip, SyncAction.DeleteRight];
    private static readonly SyncAction[] LeftOnlyActionsNoDelete = [SyncAction.CopyToRight, SyncAction.Skip];
    private static readonly SyncAction[] RightOnlyActionsNoDelete = [SyncAction.CopyToLeft, SyncAction.Skip];
    private static readonly SyncAction[] BothSidesActions = [SyncAction.CopyToRight, SyncAction.CopyToLeft, SyncAction.Skip];

    private static readonly SyncAction[] ConflictActions = [SyncAction.Skip];

    private static readonly SyncAction[] OneSidedLeftCycle = [SyncAction.CopyToRight, SyncAction.Skip];
    private static readonly SyncAction[] OneSidedRightCycle = [SyncAction.CopyToLeft, SyncAction.Skip];

    internal static SyncAction[] Directory { get; } =
    [
        SyncAction.CopyToRight,
        SyncAction.CopyToLeft,
        SyncAction.Skip,
    ];

    internal static SyncAction[] ForFile(ComparisonStatus status, bool deleteAllowed = true, bool typeConflict = false)
    {
        if (typeConflict)
        {
            return ConflictActions;
        }

        return status switch
        {
            ComparisonStatus.LeftOnly => deleteAllowed ? LeftOnlyActions : LeftOnlyActionsNoDelete,
            ComparisonStatus.RightOnly => deleteAllowed ? RightOnlyActions : RightOnlyActionsNoDelete,
            _ => BothSidesActions,
        };
    }

    internal static SyncAction[] ForOneSidedDirectory(ComparisonStatus status)
    {
        return status == ComparisonStatus.LeftOnly ? OneSidedLeftCycle : OneSidedRightCycle;
    }

    internal static SyncAction Next(SyncAction[] cycle, SyncAction? current)
    {
        var index = current is { } action ? Array.IndexOf(cycle, action) : -1;
        return index < 0 ? cycle[0] : cycle[(index + 1) % cycle.Length];
    }

    internal static (bool Actionable, SyncAction? Uniform) ComputeSubtree(DirectoryComparison root)
    {
        SyncAction? uniform = null;
        return IsUniform(root, ref uniform) ? (uniform.HasValue, uniform) : (true, null);
    }

    private static bool IsUniform(DirectoryComparison dir, ref SyncAction? uniform)
    {
        foreach (var file in dir.Files)
        {
            if (file.Status == ComparisonStatus.Identical)
            {
                continue;
            }

            if (uniform is null)
            {
                uniform = file.Action;
            }
            else if (file.Action != uniform)
            {
                return false;
            }
        }

        foreach (var sub in dir.SubDirectories)
        {
            if (!IsUniform(sub, ref uniform))
            {
                return false;
            }
        }

        return true;
    }
}
