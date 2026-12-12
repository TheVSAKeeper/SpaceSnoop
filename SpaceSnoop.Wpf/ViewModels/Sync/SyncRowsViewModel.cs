using MahApps.Metro.IconPacks;

namespace SpaceSnoop.Wpf.ViewModels.Sync;

public sealed partial class SyncRowsViewModel : ObservableObject, ISyncRowHost
{
    private readonly ISettingsStore _settings;
    private readonly OperationPreferences _operations;
    private readonly AgentPreferences _agent;
    private readonly Func<FileComparison, Task> _compareContent;
    private readonly Action<SyncNodeViewModel> _askAgent;
    private readonly IUiDispatcher _dispatcher;
    private readonly HashSet<string> _collapsedSubGroups = new(StringComparer.OrdinalIgnoreCase);

    private ComparisonResult? _result;
    private HashSet<DirectoryComparison> _expansionOverrides = [];
    private bool _expandedByDefault = true;
    private volatile SyncRowsRequest? _latest;
    private Dictionary<object, SyncOutcome> _outcomes = [];
    private Dictionary<DirectoryComparison, (long Left, long Right)>? _dirSizeCache;
    private bool _suppressPersist;
    private bool _gitGroupExpanded;

    [ObservableProperty]
    private bool _hasResult;

    [ObservableProperty]
    private bool _showIdentical;

    [ObservableProperty]
    private bool _showSizes = AppDefaults.SyncShowSizesDefault;

    [ObservableProperty]
    private bool _showModified = AppDefaults.SyncShowModifiedDefault;

    [ObservableProperty]
    private bool _blankAbsent;

    [ObservableProperty]
    private bool _hideApplied;

    [ObservableProperty]
    private bool _flatView;

    private SyncSortField _rowSort = AppDefaults.SyncFlatSortDefault;
    private bool _rowSortDescending;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private SyncNodeViewModel? _selectedRow;

    public event Action? ActionsChanged;

    internal event Action<Exception>? RebuildFailed;

    internal Task PendingRebuild { get; private set; } = Task.CompletedTask;

    public SyncRowList Rows { get; }

    public bool ChatEnabled => _agent.Enabled;

    public bool ShowApplied
    {
        get => !HideApplied;
        set => HideApplied = !value;
    }

    public bool SearchTextEmpty => string.IsNullOrWhiteSpace(SearchText);

    public SyncSortField RowSort
    {
        get => _rowSort;
        set => SetSort(value, RowSortDescending);
    }

    public bool RowSortDescending
    {
        get => _rowSortDescending;
        set => SetSort(RowSort, value);
    }

    public bool SortByPath => RowSort is SyncSortField.Path or SyncSortField.None;

    public bool SortBySize => RowSort == SyncSortField.Size;

    public bool SortByModified => RowSort == SyncSortField.Modified;

    public PackIconLucideKind SortDirectionIconKind => RowSortDescending
        ? PackIconLucideKind.ArrowDown
        : PackIconLucideKind.ArrowUp;

    public SyncRowsViewModel(
        ISettingsStore settings,
        OperationPreferences operations,
        AgentPreferences agent,
        Func<FileComparison, Task> compareContent,
        Action<SyncNodeViewModel> askAgent,
        IUiDispatcher dispatcher)
    {
        _settings = settings;
        _operations = operations;
        _agent = agent;
        _compareContent = compareContent;
        _askAgent = askAgent;
        _dispatcher = dispatcher;
        Rows = new(this);
        LoadSettings();
    }

    public void ToggleExpand(DirectoryComparison dir)
    {
        if (!_expansionOverrides.Remove(dir))
        {
            _expansionOverrides.Add(dir);
        }

        Rebuild();
    }

    public void ToggleGroup(string? key)
    {
        if (key is null)
        {
            _gitGroupExpanded = !_gitGroupExpanded;
        }
        else if (!_collapsedSubGroups.Remove(key))
        {
            _collapsedSubGroups.Add(key);
        }

        Rebuild();
    }

    public void CollapseSubtree(DirectoryComparison dir)
    {
        SetSubtreeExpanded(dir, false);
        Rebuild();
    }

    public void ExpandSubtree(DirectoryComparison dir)
    {
        SetSubtreeExpanded(dir, true);
        Rebuild();
    }

    private void SetSubtreeExpanded(DirectoryComparison dir, bool expanded)
    {
        if (expanded == _expandedByDefault)
        {
            _expansionOverrides.Remove(dir);
        }
        else
        {
            _expansionOverrides.Add(dir);
        }

        foreach (var child in dir.SubDirectories)
        {
            SetSubtreeExpanded(child, expanded);
        }
    }

    public void ApplyToSubtree(DirectoryComparison dir, SyncAction action)
    {
        ApplyActionRecursive(dir, action);
        RefreshActions();
    }

    public void NotifyActionsChanged()
    {
        Rows.RefreshSubtreeActions();
        ActionsChanged?.Invoke();
    }

    public Task CompareContentAsync(FileComparison file)
    {
        return _compareContent(file);
    }

    public void AskAgentAbout(SyncNodeViewModel node)
    {
        _askAgent(node);
    }

    [RelayCommand]
    public void CollapseAll()
    {
        SetAllExpanded(false);
    }

    [RelayCommand]
    public void ExpandAll()
    {
        SetAllExpanded(true);
    }

    private void SetAllExpanded(bool expanded)
    {
        if (_result is null)
        {
            return;
        }

        _expandedByDefault = expanded;
        _expansionOverrides = [];
        Rebuild();
    }

    internal void RefreshActions()
    {
        Rows.RefreshActions();
        ActionsChanged?.Invoke();
    }

    internal void Update(
        ComparisonResult? result,
        Dictionary<object, SyncOutcome> outcomes,
        bool collapseAll = false,
        Dictionary<DirectoryComparison, (long Left, long Right)>? directorySizes = null)
    {
        if (Rows.Count > 0 && result is not null)
        {
            ClearRows(awaitingReplacement: true);
        }

        if (collapseAll || result is null || !ReferenceEquals(result, _result))
        {
            _expandedByDefault = !collapseAll;
            _expansionOverrides = [];
            _dirSizeCache = directorySizes;
        }

        _result = result;
        _outcomes = outcomes;
        HasResult = result is not null;

        Rebuild();
    }

    internal void Rebuild()
    {
        var result = _result;

        if (result is null)
        {
            ClearRows();
            return;
        }

        var request = new SyncRowsRequest
        {
            Result = result,
            FlatView = FlatView,
            SearchText = SearchText,
            ShowIdentical = ShowIdentical,
            HideApplied = HideApplied,
            RowSort = RowSort,
            RowSortDescending = RowSortDescending,
            Outcomes = _outcomes,
            DirSizeCache = _dirSizeCache,
            ExpandedByDefault = _expandedByDefault,
            ExpansionOverrides = FlatView || !SearchTextEmpty ? [] : new(_expansionOverrides),
            CollapsedSubGroups = new(_collapsedSubGroups, StringComparer.OrdinalIgnoreCase),
            GitGroupExpanded = _gitGroupExpanded,
            GroupFolders = _operations.GroupFolders,
        };

        _latest = request;
        PendingRebuild = RebuildAsync(request, PendingRebuild);
    }

    private void ClearRows(bool awaitingReplacement = false)
    {
        _latest = null;
        SelectedRow = null;
        Rows.Replace(null, [], awaitingReplacement);
    }

    private async Task RebuildAsync(SyncRowsRequest request, Task previous)
    {
        await previous.ConfigureAwait(false);

        if (!ReferenceEquals(request, _latest))
        {
            return;
        }

        (SyncRowsRequest Prepared, List<SyncRowItem> Items) projection;

        try
        {
            projection = await Task.Run(() => SyncRowsProjector.Build(request, this)).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            await _dispatcher.InvokeAsync(() =>
            {
                if (ReferenceEquals(request, _latest))
                {
                    ClearRows();
                    RebuildFailed?.Invoke(exception);
                }
            }).ConfigureAwait(false);
            return;
        }

        if (!ReferenceEquals(request, _latest))
        {
            return;
        }

        await _dispatcher.InvokeAsync(() =>
        {
            if (ReferenceEquals(request, _latest))
            {
                SelectedRow = null;
                _dirSizeCache = projection.Prepared.DirSizeCache;
                Rows.Replace(projection.Prepared, projection.Items);
            }
        }).ConfigureAwait(false);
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

    [RelayCommand]
    private void SortByColumn(SyncSortField field)
    {
        var descending = RowSort == field ? !RowSortDescending : field is SyncSortField.Size or SyncSortField.Modified;
        SetSort(field, descending);
    }

    partial void OnShowIdenticalChanged(bool value)
    {
        Persist(SettingsKeys.SyncShowIdentical, value);
        RebuildIfResult();
    }

    partial void OnShowSizesChanged(bool value)
    {
        Persist(SettingsKeys.SyncShowSizes, value);
    }

    partial void OnShowModifiedChanged(bool value)
    {
        Persist(SettingsKeys.SyncShowModified, value);
    }

    partial void OnBlankAbsentChanged(bool value)
    {
        Persist(SettingsKeys.SyncBlankAbsent, value);
        RebuildIfResult();
    }

    partial void OnHideAppliedChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowApplied));
        Persist(SettingsKeys.SyncHideApplied, value);
        RebuildIfResult();
    }

    partial void OnFlatViewChanged(bool value)
    {
        Persist(SettingsKeys.SyncFlatView, value);
        RebuildIfResult();
    }

    private void SetSort(SyncSortField field, bool descending)
    {
        if (field == RowSort && descending == RowSortDescending)
        {
            return;
        }

        if (SetProperty(ref _rowSort, field, nameof(RowSort)))
        {
            Persist(SettingsKeys.SyncFlatSort, field.ToString());
        }

        if (SetProperty(ref _rowSortDescending, descending, nameof(RowSortDescending)))
        {
            Persist(SettingsKeys.SyncFlatSortDesc, descending);
        }

        NotifySortChanged();
        RebuildIfResult();
    }

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(SearchTextEmpty));
        RebuildIfResult();
    }

    private void RebuildIfResult()
    {
        if (_result is not null)
        {
            Rebuild();
        }
    }

    private void NotifySortChanged()
    {
        OnPropertyChanged(nameof(SortByPath));
        OnPropertyChanged(nameof(SortBySize));
        OnPropertyChanged(nameof(SortByModified));
        OnPropertyChanged(nameof(SortDirectionIconKind));
    }

    private void LoadSettings()
    {
        _suppressPersist = true;

        ShowIdentical = _settings.GetBool(SettingsKeys.SyncShowIdentical);
        ShowSizes = _settings.GetBool(SettingsKeys.SyncShowSizes, AppDefaults.SyncShowSizesDefault);
        ShowModified = _settings.GetBool(SettingsKeys.SyncShowModified);
        BlankAbsent = _settings.GetBool(SettingsKeys.SyncBlankAbsent);
        HideApplied = _settings.GetBool(SettingsKeys.SyncHideApplied);
        FlatView = _settings.GetBool(SettingsKeys.SyncFlatView);
        SetSort(
            _settings.GetEnum(SettingsKeys.SyncFlatSort, AppDefaults.SyncFlatSortDefault),
            _settings.GetBool(SettingsKeys.SyncFlatSortDesc));

        _suppressPersist = false;
    }

    private void Persist(string key, bool value)
    {
        Persist(key, value ? bool.TrueString.ToLowerInvariant() : bool.FalseString.ToLowerInvariant());
    }

    private void Persist(string key, string value)
    {
        if (_suppressPersist)
        {
            return;
        }

        _settings.SetValue(key, value);
    }
}
