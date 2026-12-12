using MahApps.Metro.IconPacks;

namespace SpaceSnoop.Wpf.ViewModels.Sync;

public sealed partial class SyncNodeViewModel : ObservableObject
{
    private readonly DirectoryComparison? _dir;
    private readonly FileComparison? _file;
    private readonly ISyncRowHost _owner;
    private readonly bool _flat;
    private readonly string? _groupKey;
    private readonly long? _leftSize;
    private readonly long? _rightSize;
    private (bool Actionable, SyncAction? Uniform)? _subtree;

    public int Indent { get; }

    public bool IsExpanded { get; }

    public bool IsGroupHeader { get; }

    public string GroupHeaderText { get; } = string.Empty;

    public SyncOutcome Outcome { get; init; }

    public bool IsDirectory => _dir is not null;

    public bool IsFile => _file is not null;

    public bool TreeExpansionActionsVisible => IsDirectory && !_flat;

    public string Name => _dir?.Name ?? _file?.Name ?? string.Empty;

    public string DisplayName => _flat ? _file?.RelativePath ?? _dir?.RelativePath ?? Name : Name;

    public ComparisonStatus Status => _dir?.Status ?? _file?.Status ?? ComparisonStatus.Identical;

    public Thickness IndentMargin => new(Indent * AppDefaults.SyncIndentStep, 0, 0, 0);

    public bool LeftAbsent => Status == ComparisonStatus.RightOnly;

    public bool RightAbsent => Status == ComparisonStatus.LeftOnly;

    public string LeftSizeText => _leftSize is { } size ? SizeFormatter.Format(size) : string.Empty;

    public string RightSizeText => _rightSize is { } size ? SizeFormatter.Format(size) : string.Empty;

    public string LeftModifiedText => SyncNodeText.FormatModified(_file?.LeftModified ?? (LeftAbsent ? null : _dir?.LeftModified));

    public string RightModifiedText => SyncNodeText.FormatModified(_file?.RightModified ?? (RightAbsent ? null : _dir?.RightModified));

    public bool LeftIsNewer { get; }

    public bool RightIsNewer { get; }

    public PackIconLucideKind ExpandIconKind => IsExpanded ? PackIconLucideKind.ChevronDown : PackIconLucideKind.ChevronRight;

    public PackIconLucideKind ActionIconKind
    {
        get
        {
            if (_file is not null)
            {
                return Status == ComparisonStatus.Identical
                    ? PackIconLucideKind.Equal
                    : SyncNodeText.IconFor(_file.Action);
            }

            if (IsOneSidedDir)
            {
                return SyncNodeText.IconFor(_dir!.Action);
            }

            if (!Subtree.Actionable)
            {
                return PackIconLucideKind.None;
            }

            return Subtree.Uniform is { } action ? SyncNodeText.IconFor(action) : PackIconLucideKind.Minus;
        }
    }

    public SyncAction? Action => _file?.Action ?? (IsOneSidedDir ? _dir!.Action : Subtree.Uniform);

    public string DiffReason => _file is null ? string.Empty : SyncNodeText.DescribeDiff(_file);

    public bool CanCycle => _file is not null ? Status != ComparisonStatus.Identical : IsOneSidedDir || Subtree.Actionable;

    public bool ShowAction => IsFile || IsOneSidedDir || Subtree.Actionable;

    public bool LeftContentVisible => !(LeftAbsent && _owner.BlankAbsent);

    public bool RightContentVisible => !(RightAbsent && _owner.BlankAbsent);

    public bool LeftExpanderVisible => IsDirectory && LeftContentVisible && !_flat;

    public bool RightExpanderVisible => IsDirectory && RightContentVisible && !_flat;

    public GridLength ExpanderColumnWidth => _flat ? new(0) : new GridLength(14);

    public bool CanCompareContent => _file is not null;

    public bool CanAskAgent => !IsGroupHeader && _owner.ChatEnabled;

    public string RelativePath => _file?.RelativePath ?? _dir?.RelativePath ?? Name;

    public string CompareContentHeader => Status is ComparisonStatus.LeftOnly or ComparisonStatus.RightOnly
        ? Strings.Sync_Node_ShowContent
        : Strings.Sync_Node_CompareContent;

    public bool CanCopyRight => IsFile && Status is ComparisonStatus.LeftOnly or ComparisonStatus.Modified or ComparisonStatus.Conflict;

    public bool CanCopyLeft => IsFile && Status is ComparisonStatus.RightOnly or ComparisonStatus.Modified or ComparisonStatus.Conflict;

    public bool CanDirCopyRight => IsDirectory && Status != ComparisonStatus.RightOnly;

    public bool CanDirCopyLeft => IsDirectory && Status != ComparisonStatus.LeftOnly;

    public bool CanDeleteFile => IsFile && Status is ComparisonStatus.LeftOnly or ComparisonStatus.RightOnly;

    public string FileDeleteHeader => Status == ComparisonStatus.LeftOnly ? Strings.Sync_Node_DeleteLeftBin : Strings.Sync_Node_DeleteRightBin;

    public bool CanDirDelete => IsDirectory && Status is ComparisonStatus.LeftOnly or ComparisonStatus.RightOnly;

    public string DirDeleteHeader => Status == ComparisonStatus.RightOnly ? Strings.Sync_Node_DeleteAllRightBin : Strings.Sync_Node_DeleteAllLeftBin;

    public bool HasTypeConflict => _file is { TypeConflict: not FileTypeConflict.None };

    public bool CopyAllowed => !HasTypeConflict;

    public string CopyHint => CopyAllowed
        ? string.Empty
        : Strings.Sync_Node_CopyBlocked;

    public bool DeleteAllowed => !HasTypeConflict && !DeleteBlocked(Status == ComparisonStatus.RightOnly ? SyncAction.DeleteRight : SyncAction.DeleteLeft);

    public string DeleteHint => DeleteAllowed
        ? string.Empty
        : HasTypeConflict
            ? CopyHint
            : Strings.Sync_Node_DeleteBlocked;

    public string ActionHint
    {
        get
        {
            if (_file is null)
            {
                if (IsOneSidedDir)
                {
                    return SyncNodeText.OneSidedDirectoryHint(_dir!.Action);
                }

                return Subtree.Actionable ? SyncNodeText.SubtreeHint(Subtree.Uniform) : Strings.Sync_Node_FolderKind;
            }

            if (Status == ComparisonStatus.Identical)
            {
                return Strings.Sync_Node_FilesIdentical;
            }

            var actionText = SyncNodeText.FileActionHint(_file.Action);
            var reason = DiffReason;

            return reason.Length == 0 ? actionText : Strings.Format_Sync_Node_ActionWithReason(actionText, reason);
        }
    }

    private bool IsOneSidedDir => _dir is { Status: ComparisonStatus.LeftOnly or ComparisonStatus.RightOnly };

    private (bool Actionable, SyncAction? Uniform) Subtree => _dir is null
        ? default
        : _subtree ??= SyncActionCycles.ComputeSubtree(_dir);

    private bool CanEditPlan => _owner.CanEditPlan;

    internal SyncNodeViewModel(DirectoryComparison dir, int indent, bool isExpanded, long leftSize, long rightSize, ISyncRowHost owner, bool flat = false)
    {
        _dir = dir;
        _owner = owner;
        _flat = flat;
        Indent = indent;
        IsExpanded = isExpanded;

        _leftSize = LeftAbsent ? null : leftSize;
        _rightSize = RightAbsent ? null : rightSize;

        if (dir is { LeftModified: { } leftTime, RightModified: { } rightTime })
        {
            LeftIsNewer = leftTime > rightTime;
            RightIsNewer = rightTime > leftTime;
        }
    }

    internal SyncNodeViewModel(FileComparison file, int indent, ISyncRowHost owner, bool flat = false)
    {
        _file = file;
        _owner = owner;
        _flat = flat;
        Indent = indent;

        _leftSize = file.LeftSize;
        _rightSize = file.RightSize;

        if (file is { LeftModified: { } leftTime, RightModified: { } rightTime })
        {
            LeftIsNewer = leftTime > rightTime;
            RightIsNewer = rightTime > leftTime;
        }
    }

    private SyncNodeViewModel(ISyncRowHost owner, string? groupKey, string headerText, int indent, bool expanded)
    {
        _owner = owner;
        _flat = true;
        _groupKey = groupKey;
        IsGroupHeader = true;
        IsExpanded = expanded;
        Indent = indent;
        GroupHeaderText = headerText;
    }

    public void RefreshSubtreeAction()
    {
        if (_dir is null || _subtree is not { } previous)
        {
            return;
        }

        _subtree = SyncActionCycles.ComputeSubtree(_dir);

        if (_subtree == previous)
        {
            return;
        }

        NotifyActionChanged();
    }

    internal void RefreshAction()
    {
        if (IsOneSidedDir || (IsFile && Status != ComparisonStatus.Identical))
        {
            NotifyActionChanged();
        }
        else
        {
            RefreshSubtreeAction();
        }
    }

    internal static SyncNodeViewModel CreateGroupHeader(int groupedCount, bool expanded, ISyncRowHost owner)
    {
        return new(owner, null, Strings.Format_Sync_Node_ServiceFilesHeader(groupedCount), 0, expanded);
    }

    internal static SyncNodeViewModel CreateSubGroupHeader(string folder, int count, bool expanded, ISyncRowHost owner)
    {
        return new(owner, folder, $"{folder} ({count})", 1, expanded);
    }

    internal void RefreshPlanAccess()
    {
        cycleActionCommand?.NotifyCanExecuteChanged();
        copyToRightCommand?.NotifyCanExecuteChanged();
        copyToLeftCommand?.NotifyCanExecuteChanged();
        skipCommand?.NotifyCanExecuteChanged();
        deleteCommand?.NotifyCanExecuteChanged();
        dirCopyToRightCommand?.NotifyCanExecuteChanged();
        dirCopyToLeftCommand?.NotifyCanExecuteChanged();
        dirSkipCommand?.NotifyCanExecuteChanged();
        dirDeleteCommand?.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void ToggleExpand()
    {
        if (_dir is not null)
        {
            _owner.ToggleExpand(_dir);
        }
    }

    [RelayCommand]
    private void ToggleGroup()
    {
        _owner.ToggleGroup(_groupKey);
    }

    [RelayCommand]
    private void ExpandSubtree()
    {
        if (_dir is not null)
        {
            _owner.ExpandSubtree(_dir);
        }
    }

    [RelayCommand]
    private void CollapseSubtree()
    {
        if (_dir is not null)
        {
            _owner.CollapseSubtree(_dir);
        }
    }

    [RelayCommand(CanExecute = nameof(CanCompareContent))]
    private Task CompareContentAsync()
    {
        if (_file is not null)
        {
            return _owner.CompareContentAsync(_file);
        }

        return Task.CompletedTask;
    }

    [RelayCommand(CanExecute = nameof(CanAskAgent))]
    private void AskAgent()
    {
        _owner.AskAgentAbout(this);
    }

    [RelayCommand(CanExecute = nameof(CanEditPlan))]
    private void CycleAction()
    {
        if (_file is not null)
        {
            CycleFileAction();
            return;
        }

        if (_dir is null)
        {
            return;
        }

        CycleDirectoryAction();
    }

    private void CycleFileAction()
    {
        if (Status == ComparisonStatus.Identical)
        {
            return;
        }

        SetAction(SyncActionCycles.Next(SyncActionCycles.ForFile(Status, DeleteAllowed, HasTypeConflict), _file!.Action));
    }

    private void CycleDirectoryAction()
    {
        if (IsOneSidedDir)
        {
            ApplyToSubtree(SyncActionCycles.Next(SyncActionCycles.ForOneSidedDirectory(_dir!.Status), _dir.Action));
            return;
        }

        if (Subtree.Actionable)
        {
            ApplyToSubtree(SyncActionCycles.Next(SyncActionCycles.Directory, Subtree.Uniform));
        }
    }

    [RelayCommand(CanExecute = nameof(CanEditPlan))]
    private void CopyToRight()
    {
        SetAction(SyncAction.CopyToRight);
    }

    [RelayCommand(CanExecute = nameof(CanEditPlan))]
    private void CopyToLeft()
    {
        SetAction(SyncAction.CopyToLeft);
    }

    [RelayCommand(CanExecute = nameof(CanEditPlan))]
    private void Skip()
    {
        SetAction(SyncAction.Skip);
    }

    [RelayCommand(CanExecute = nameof(CanEditPlan))]
    private void Delete()
    {
        if (_file is null)
        {
            return;
        }

        SetAction(Status == ComparisonStatus.LeftOnly ? SyncAction.DeleteLeft : SyncAction.DeleteRight);
    }

    [RelayCommand(CanExecute = nameof(CanEditPlan))]
    private void DirCopyToRight()
    {
        ApplyToSubtree(SyncAction.CopyToRight);
    }

    [RelayCommand(CanExecute = nameof(CanEditPlan))]
    private void DirCopyToLeft()
    {
        ApplyToSubtree(SyncAction.CopyToLeft);
    }

    [RelayCommand(CanExecute = nameof(CanEditPlan))]
    private void DirSkip()
    {
        ApplyToSubtree(SyncAction.Skip);
    }

    [RelayCommand(CanExecute = nameof(CanEditPlan))]
    private void DirDelete()
    {
        ApplyToSubtree(Status == ComparisonStatus.RightOnly ? SyncAction.DeleteRight : SyncAction.DeleteLeft);
    }

    private void ApplyToSubtree(SyncAction action)
    {
        if (!CanEditPlan || DeleteBlocked(action))
        {
            return;
        }

        if (_dir is not null)
        {
            _owner.ApplyToSubtree(_dir, action);
        }
    }

    private bool DeleteBlocked(SyncAction action)
    {
        return action switch
        {
            SyncAction.DeleteLeft => _file?.DeleteLeftBlocked ?? _dir?.DeleteLeftBlocked ?? false,
            SyncAction.DeleteRight => _file?.DeleteRightBlocked ?? _dir?.DeleteRightBlocked ?? false,
            _ => false,
        };
    }

    private void SetAction(SyncAction action)
    {
        if (!CanEditPlan || _file is null || Status == ComparisonStatus.Identical || DeleteBlocked(action))
        {
            return;
        }

        if (HasTypeConflict && action != SyncAction.Skip)
        {
            return;
        }

        _file.Action = action;
        NotifyActionChanged();
        _owner.NotifyActionsChanged();
    }

    private void NotifyActionChanged()
    {
        OnPropertyChanged(nameof(ActionIconKind));
        OnPropertyChanged(nameof(Action));
        OnPropertyChanged(nameof(ActionHint));
    }
}
