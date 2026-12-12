namespace SpaceSnoop.Wpf.ViewModels.Sync;

public sealed partial class SyncRowsViewModel
{
    public event Action? ActionsChanged;

    public bool CanEditPlan { get; private set; } = true;

    public void ApplyToSubtree(DirectoryComparison dir, SyncAction action)
    {
        if (!CanEditPlan)
        {
            return;
        }

        ApplyActionRecursive(dir, action);
        RefreshActions();
    }

    public void NotifyActionsChanged()
    {
        Rows.RefreshSubtreeActions();
        ActionsChanged?.Invoke();
    }

    internal void SetPlanEditable(bool value)
    {
        if (CanEditPlan == value)
        {
            return;
        }

        CanEditPlan = value;
        Rows.RefreshPlanAccess();
    }

    internal void RefreshActions()
    {
        Rows.RefreshActions();
        ActionsChanged?.Invoke();
    }

    private static void ApplyActionRecursive(DirectoryComparison dir, SyncAction action)
    {
        if (dir.Status is ComparisonStatus.LeftOnly or ComparisonStatus.RightOnly && !DeleteBlocked(action, dir.DeleteLeftBlocked, dir.DeleteRightBlocked))
        {
            dir.Action = DirActionFor(dir, action);
        }

        foreach (var file in dir.Files)
        {
            if (file.Status == ComparisonStatus.Identical || DeleteBlocked(action, file.DeleteLeftBlocked, file.DeleteRightBlocked))
            {
                continue;
            }

            if (file.TypeConflict != FileTypeConflict.None && action != SyncAction.Skip)
            {
                continue;
            }

            file.Action = action;
        }

        foreach (var sub in dir.SubDirectories)
        {
            ApplyActionRecursive(sub, action);
        }
    }

    private static bool DeleteBlocked(SyncAction action, bool leftBlocked, bool rightBlocked)
    {
        return action switch
        {
            SyncAction.DeleteLeft => leftBlocked,
            SyncAction.DeleteRight => rightBlocked,
            _ => false,
        };
    }

    private static SyncAction DirActionFor(DirectoryComparison dir, SyncAction requested)
    {
        return dir.Status == ComparisonStatus.LeftOnly
            ? requested switch
            {
                SyncAction.CopyToRight => SyncAction.CopyToRight,
                SyncAction.DeleteLeft => SyncAction.DeleteLeft,
                _ => SyncAction.Skip,
            }
            : requested switch
            {
                SyncAction.CopyToLeft => SyncAction.CopyToLeft,
                SyncAction.DeleteRight => SyncAction.DeleteRight,
                _ => SyncAction.Skip,
            };
    }
}
