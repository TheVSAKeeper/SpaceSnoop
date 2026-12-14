using KeepShell.Services;
using KeepShell.Localization;
using MahApps.Metro.IconPacks;
using System.IO;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;

namespace SpaceSnoop.Wpf.ViewModels.Cleanup;

public sealed partial class ProjectCleanupViewModel : ObservableObject
{
    private readonly ProjectCleanupService _service;
    private readonly IDialogService _dialogs;
    private readonly IFilePicker _picker;
    private readonly IShellLauncher _shell;
    private readonly IUiDispatcher _dispatcher;
    private readonly ISettingsStore _settings;
    private readonly ILogger<ProjectCleanupViewModel> _logger;
    private readonly CleanupOperation _operation = new();
    private readonly SelectionNotifications _selection;
    private readonly ListCollectionView _rows;
    private ProjectCleanupPlan? _plan;
    private string _query = string.Empty;
    private long _inputVersion;
    private bool _restoring;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyPropertyChangedFor(nameof(CanClean))]
    [NotifyCanExecuteChangedFor(nameof(FindCommand))]
    [NotifyCanExecuteChangedFor(nameof(BrowseCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddRootCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddCustomOutputCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveRootCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCustomOutputCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearRootsCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearCustomOutputsCommand))]
    [NotifyCanExecuteChangedFor(nameof(CleanCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearSelectionCommand))]
    [NotifyCanExecuteChangedFor(nameof(SelectBuildArtifactsCommand))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyPropertyChangedFor(nameof(CanClean))]
    [NotifyCanExecuteChangedFor(nameof(FindCommand))]
    [NotifyCanExecuteChangedFor(nameof(BrowseCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddRootCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddCustomOutputCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveRootCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCustomOutputCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearRootsCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearCustomOutputsCommand))]
    [NotifyCanExecuteChangedFor(nameof(CleanCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearSelectionCommand))]
    [NotifyCanExecuteChangedFor(nameof(SelectBuildArtifactsCommand))]
    private bool _isHostBusy;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FindCommand))]
    private string _rootPath = string.Empty;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private bool _largestFirst = true;

    [ObservableProperty]
    private string? _statusText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResult))]
    private string? _resultText;

    public ObservableCollection<string> AdditionalRoots { get; } = [];
    public ObservableCollection<string> CustomOutputs { get; } = [];
    public RangeObservableCollection<ProjectArtifactViewModel> Artifacts { get; } = [];
    public ICollectionView RowsView => _rows;
    public bool IsIdle => !IsBusy && !IsHostBusy;
    public bool HasArtifacts => Artifacts.Count > 0;
    public bool HasResult => !string.IsNullOrEmpty(ResultText);
    public bool CanClean => IsIdle && _plan is not null && Artifacts.Any(x => x.IsSelected && x.CanSelect);
    public string TotalText => SizeFormatter.Format(Artifacts.Sum(x => x.Bytes));
    public string SelectedText => SizeFormatter.Format(Artifacts.Where(x => x.IsSelected && x.CanSelect).Sum(x => x.Bytes));
    public string SelectionText => Strings.Format_Cleanup_Proj_Selection(Artifacts.Count(x => x.IsSelected && x.CanSelect), Artifacts.Count);
    public bool HasSelectedBytes => Artifacts.Any(x => x.IsSelected && x.CanSelect && x.Bytes > 0);

    public string HiddenSelectionText => HasHiddenSelection ? Strings.Cleanup_Proj_HiddenSelected : string.Empty;

    public bool HasHiddenSelection => _query.Length > 0 && Artifacts.Any(x => x.IsSelected && x.CanSelect && !x.Matches(_query));

    public ProjectCleanupViewModel(
        ProjectCleanupService service,
        IDialogService dialogs,
        IFilePicker picker,
        IShellLauncher shell,
        IUiDispatcher dispatcher,
        ISettingsStore settings,
        ILogger<ProjectCleanupViewModel> logger)
    {
        _service = service;
        _dialogs = dialogs;
        _picker = picker;
        _shell = shell;
        _dispatcher = dispatcher;
        _settings = settings;
        _logger = logger;
        _selection = new(NotifySelection);
        _rows = new(Artifacts)
        {
            IsDataInGroupOrder = true,
        };

        RowsView.GroupDescriptions.Add(new ProjectGroupDescription());
        ApplySort();
        RowsView.Filter = item => item is ProjectArtifactViewModel row && row.Matches(_query);
        AdditionalRoots.CollectionChanged += (_, _) => InputChanged();
        CustomOutputs.CollectionChanged += (_, _) => InputChanged();
        RestoreInputs();
    }

    partial void OnSearchTextChanged(string value)
    {
        var query = value.Trim();
        if (string.Equals(_query, query, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var changed = Artifacts.Any(row => row.Matches(_query) != row.Matches(query));
        _query = query;
        if (changed)
        {
            RowsView.Refresh();
            OnPropertyChanged(nameof(HiddenSelectionText));
            OnPropertyChanged(nameof(HasHiddenSelection));
        }
    }

    partial void OnLargestFirstChanged(bool value)
    {
        ApplySort();
    }

    private void ApplySort()
    {
        var direction = LargestFirst ? -1 : 1;
        var paths = StringComparer.CurrentCulture;
        _rows.CustomSort = Comparer<ProjectArtifactViewModel>.Create((left, right) =>
        {
            var total = left.ProjectBytes.CompareTo(right.ProjectBytes);
            if (total != 0)
            {
                return direction * total;
            }

            var project = paths.Compare(left.ProjectDirectory, right.ProjectDirectory);
            if (project == 0)
            {
                project = string.CompareOrdinal(left.ProjectDirectory, right.ProjectDirectory);
            }

            if (project != 0)
            {
                return project;
            }

            var bytes = left.Bytes.CompareTo(right.Bytes);
            return bytes == 0 ? paths.Compare(left.Path, right.Path) : direction * bytes;
        });
    }

    private bool CanFind()
    {
        return IsIdle && (ScopeRoots().Length + CustomOutputs.Count) > 0;
    }

    [RelayCommand(CanExecute = nameof(CanFind))]
    private async Task FindAsync()
    {
        if (!CanFind())
        {
            return;
        }

        _operation.Begin(value => IsBusy = value);
        ResultText = null;
        try
        {
            await ScanAsync(_operation.Token);
        }
        catch (OperationCanceledException)
        {
            StatusText = Strings.Cleanup_Proj_SearchCancelled;
        }
        catch (Exception exception)
        {
            StatusText = FailureMessage(exception);
        }
        finally
        {
            _operation.End();
        }
    }

    internal string FailureMessage(Exception exception, bool rescan = false)
    {
        var cause = exception.Unwrap();
        _logger.ProjectCleanupFailed(cause);
        var failure = cause switch
        {
            UnauthorizedAccessException => cause.WithDisplayMessage(Strings.Cleanup_Proj_AccessDenied),
            DirectoryNotFoundException or FileNotFoundException => cause.WithDisplayMessage(Strings.Cleanup_Proj_Missing),
            _ => cause,
        };
        var message = failure.GetDisplayMessage();
        return rescan ? Strings.Format_Cleanup_Proj_RescanFailed(message) : message;
    }

    private async Task ScanAsync(CancellationToken token)
    {
        _plan = null;
        ClearRows();
        var roots = ScopeRoots();
        var outputs = CustomOutputs.ToArray();
        var version = _inputVersion;
        StatusText = Strings.Cleanup_Proj_Searching;
        var plan = await _service.ScanAsync(roots, outputs, token);
        var rows = await Task.Run(() => BuildRows(plan), token);
        await _dispatcher.InvokeAsync(() =>
        {
            token.ThrowIfCancellationRequested();
            if (version != _inputVersion || !SameInputs(roots, outputs))
            {
                StatusText = Strings.Cleanup_Proj_PathsChanged;
                return;
            }

            _plan = plan;
            PublishRows(rows);
            StatusText = plan.Artifacts.Count == 0
                ? Strings.Cleanup_Proj_NoneFound
                : Strings.Cleanup_Proj_FoundReady;

            if (plan.Errors.Count > 0)
            {
                StatusText += Environment.NewLine + Strings.Cleanup_Proj_UnreadableHeader + Environment.NewLine + string.Join(Environment.NewLine, plan.Errors);
            }

            NotifySelection();
        });
    }

    private static ProjectArtifactViewModel[] BuildRows(ProjectCleanupPlan plan)
    {
        var totals = plan.Artifacts.GroupBy(x => x.ProjectDirectory, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.Sum(row => row.Bytes), StringComparer.OrdinalIgnoreCase);

        return plan.Artifacts.Select(x => new ProjectArtifactViewModel(x, totals[x.ProjectDirectory])).ToArray();
    }

    private void PublishRows(ProjectArtifactViewModel[] rows)
    {
        foreach (var row in rows)
        {
            row.PropertyChanged += OnSelectionChanged;
        }

        Artifacts.ReplaceAll(rows);
    }

    [RelayCommand(CanExecute = nameof(CanClean))]
    private async Task CleanAsync()
    {
        if (!CanClean || _plan is null)
        {
            return;
        }

        var plan = _plan;
        var version = _inputVersion;
        var roots = ScopeRoots();
        var outputs = CustomOutputs.ToArray();
        var selected = Artifacts.Where(x => x.IsSelected && x.CanSelect).ToArray();
        var selectedIds = selected.Select(x => x.Id).ToArray();
        var lines = new List<ConfirmLine>
        {
            new ConfirmTextLine(Strings.Cleanup_Proj_StopLine, ConfirmTextTone.Strong),
            new ConfirmTextLine(Strings.Cleanup_Proj_InspectLine),
            new ConfirmTextLine(Strings.Cleanup_Proj_ScopeLine),
            new ConfirmTextLine(Strings.Cleanup_Proj_RestoreNote),
            new ConfirmTextLine(Strings.Cleanup_Proj_ReportNote),
            new ConfirmTextLine(Strings.Cleanup_Proj_PackageNote),
        };

        foreach (var row in selected)
        {
            lines.Add(new ConfirmMetricLine(row.Name, row.FilesText, row.SizeText));
            lines.Add(new ConfirmTextLine(row.Path));
        }

        var confirmation = new ConfirmDialogViewModel(
            Strings.Cleanup_Proj_DialogTitle,
            PackIconLucideKind.Trash2,
            lines,
            [new(Strings.Cleanup_Confirm_Cancel, ConfirmChoiceKind.Dismissive), new(Strings.Cleanup_Proj_ToBin, ConfirmChoiceKind.Destructive)])
        {
            Warning = Strings.Cleanup_Proj_Warning,
        };

        _operation.Begin(value => IsBusy = value);
        try
        {
            if (!await _operation.ConfirmAsync(_dialogs, confirmation))
            {
                return;
            }

            var currentIds = Artifacts.Where(x => x.IsSelected && x.CanSelect).Select(x => x.Id).ToArray();
            if (!ReferenceEquals(_plan, plan)
                || version != _inputVersion
                || !SameInputs(roots, outputs)
                || !selectedIds.SequenceEqual(currentIds, StringComparer.Ordinal))
            {
                StatusText = Strings.Cleanup_Proj_PlanChanged;
                return;
            }

            _plan = null;
            StatusText = Strings.Cleanup_Proj_MovingToBin;
            var report = await _service.CleanAsync(plan, selectedIds, null, _operation.Token);
            var outcome = CleanupOutcomeText.For(report);

            ResultText = Strings.Format_Cleanup_Proj_Result(outcome, report.Deleted.ToString("N0"), SizeFormatter.Format(report.FreedBytes), report.Skipped.ToString("N0"))
                + (report.Errors.Count == 0 ? string.Empty : Environment.NewLine + string.Join(Environment.NewLine, report.Errors));

            _logger.ProjectCleanupFinished(report.Deleted, report.FreedBytes, report.Skipped, report.Cancelled);
            _operation.RestartCancellation();
            try
            {
                await ScanAsync(_operation.Token);
            }
            catch (OperationCanceledException)
            {
                StatusText = Strings.Cleanup_Proj_RescanCancelled;
            }
            catch (Exception exception)
            {
                StatusText = FailureMessage(exception, rescan: true);
            }
        }
        catch (Exception exception)
        {
            _plan = null;
            StatusText = FailureMessage(exception);
        }
        finally
        {
            _operation.End();
            OnPropertyChanged(nameof(CanClean));
            CleanCommand.NotifyCanExecuteChanged();
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        _operation.Cancel();
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void SelectBuildArtifacts()
    {
        if (!IsIdle)
        {
            return;
        }

        var visible = Artifacts.Where(row => row.CanSelect
            && row.Kind is ProjectArtifactKind.Bin or ProjectArtifactKind.Obj
            && row.Matches(_query));

        _selection.Apply(visible, static row => row.IsSelected = true);
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void ClearSelection()
    {
        if (!IsIdle)
        {
            return;
        }

        _selection.Apply(Artifacts, static row => row.IsSelected = false);
    }

    [RelayCommand]
    private void OpenFolder(ProjectArtifactViewModel? row)
    {
        if (row is not null)
        {
            _shell.Open(row.Path);
        }
    }

    private void ClearRows()
    {
        _dispatcher.Invoke(() =>
        {
            if (Artifacts.Count == 0)
            {
                return;
            }

            foreach (var row in Artifacts)
            {
                row.PropertyChanged -= OnSelectionChanged;
            }

            Artifacts.Clear();
            NotifySelection();
        });
    }

    private void OnSelectionChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ProjectArtifactViewModel.IsSelected))
        {
            _selection.Changed();
        }
    }

    private void NotifySelection()
    {
        OnPropertyChanged(nameof(HasArtifacts));
        OnPropertyChanged(nameof(TotalText));
        OnPropertyChanged(nameof(SelectedText));
        OnPropertyChanged(nameof(SelectionText));
        OnPropertyChanged(nameof(HasSelectedBytes));
        OnPropertyChanged(nameof(HiddenSelectionText));
        OnPropertyChanged(nameof(HasHiddenSelection));
        OnPropertyChanged(nameof(CanClean));
        CleanCommand.NotifyCanExecuteChanged();
    }

    private sealed class ProjectGroupDescription : GroupDescription
    {
        public override object GroupNameFromItem(object item, int level, CultureInfo culture)
        {
            return ((ProjectArtifactViewModel)item).ProjectDirectory;
        }
    }
}
