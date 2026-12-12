using KeepShell.Services;
using System.Diagnostics;
using System.IO;

namespace SpaceSnoop.Wpf.ViewModels.Sync;

public sealed partial class SyncOperationsViewModel : ObservableObject
{
    private readonly ISettingsStore _settings;
    private readonly IDialogService _dialogs;
    private readonly ILogger _logger;
    private readonly CompareDirectoriesUseCase _compare;
    private readonly ExecuteSyncUseCase _sync;
    private readonly ToastNotifier _notifier;
    private readonly SyncSetupViewModel _setup;
    private readonly SyncSessionViewModel _session;
    private readonly SyncGitViewModel _git;
    private readonly SyncLedgerViewModel _ledger;
    private readonly Action<string> _reportSummary;

    private string _comparedExclusions = string.Empty;
    private int _statusVersion;

    private SyncPlanFreshnessState _planState = new(SyncPlanFreshness.Fresh);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ResolveAllToRightCommand))]
    [NotifyCanExecuteChangedFor(nameof(ResolveAllToLeftCommand))]
    [NotifyCanExecuteChangedFor(nameof(ResolveAllSkipCommand))]
    private bool _hasPending;

    internal event Action<SyncComparisonChange, SyncComparisonSummary?>? ComparisonChanged;

    internal event Action<SyncProfileRun>? ProfileRunCompleted;
    internal static string CompareCaption => Strings.Sync_Op_CompareCaption;

    internal ComparisonResult? Result { get; private set; }

    internal SyncReport? LastReport { get; private set; }

    internal Dictionary<object, SyncOutcome> Outcomes { get; private set; } = [];

    internal bool HashesCompared { get; private set; }

    internal SyncPlanFreshness PlanFreshness => _planState.Freshness;

    internal TimeSpan LastSyncElapsed { get; private set; }

    internal SyncVerifyState LastVerifyState { get; private set; }

    internal SyncOperationsViewModel(
        ISettingsStore settings,
        IDialogService dialogs,
        ILogger logger,
        CompareDirectoriesUseCase compare,
        ExecuteSyncUseCase sync,
        ToastNotifier notifier,
        SyncSetupViewModel setup,
        SyncSessionViewModel session,
        SyncGitViewModel git,
        SyncLedgerViewModel ledger,
        Action<string> reportSummary)
    {
        _settings = settings;
        _dialogs = dialogs;
        _logger = logger;
        _compare = compare;
        _sync = sync;
        _notifier = notifier;
        _setup = setup;
        _session = session;
        _git = git;
        _ledger = ledger;
        _reportSummary = reportSummary;
    }

    public void NotifyBusyChanged()
    {
        CompareCommand.NotifyCanExecuteChanged();
        HashCommand.NotifyCanExecuteChanged();
        SyncCommand.NotifyCanExecuteChanged();
    }

    public void NotifyPlanChanged()
    {
        HasPending = _ledger.HasPending;
        SyncCommand.NotifyCanExecuteChanged();
        HashCommand.NotifyCanExecuteChanged();
    }

    public void ReapplyMode()
    {
        if (Result is null || ReferenceEquals(Result.Root, _session.ExecutingPlan?.Root))
        {
            return;
        }

        var statusChanged = Result.ApplyModeAndCheckStatusChanges(_setup.CurrentMode, _setup.Mirror, _setup.CurrentWinner);
        RaiseComparisonChanged(statusChanged ? SyncComparisonChange.Rebuilt : SyncComparisonChange.ActionsChanged);
    }

    public void DiscardComparisonIfInputChanged()
    {
        if (Result is null || _session.IsBusy)
        {
            return;
        }

        if (!string.Equals(_setup.LeftPath.Trim(), Result.LeftPath, StringComparison.Ordinal)
            || !string.Equals(_setup.RightPath.Trim(), Result.RightPath, StringComparison.Ordinal)
            || !string.Equals(_setup.Exclusions.Trim(), _comparedExclusions, StringComparison.Ordinal))
        {
            ClearComparison();
        }
    }

    internal void ClearComparison()
    {
        Result = null;
        LastReport = null;
        Outcomes = [];
        HashesCompared = false;
        ApplyPlanState(_planState.AfterComparison());
        _git.Clear();
        RaiseComparisonChanged(SyncComparisonChange.Reloaded);
    }

    internal void AdoptComparison(ComparisonResult comparison)
    {
        if (ReferenceEquals(comparison.Root, _session.ExecutingPlan?.Root))
        {
            return;
        }

        comparison.ApplyMode(_setup.CurrentMode, _setup.Mirror, _setup.CurrentWinner);
        PublishAdopted(comparison, null);
    }

    internal Task CompareFromAutomationAsync(CancellationToken cancellationToken)
    {
        return ExecuteCompareAsync(cancellationToken);
    }

    internal Task<SyncRunResult?> SyncFromAutomationAsync(CancellationToken cancellationToken)
    {
        var recycleOverwritten = _settings.GetBool(SettingsKeys.SyncRecycleOverwritten, AppDefaults.SyncRecycleOverwrittenDefault);
        return ExecuteSyncAsync(false, recycleOverwritten, false, cancellationToken);
    }

    internal async Task CompareContentAsync(FileComparison file)
    {
        if (Result is null)
        {
            return;
        }

        var leftPath = Path.Combine(Result.LeftPath, file.RelativePath);
        var rightPath = Path.Combine(Result.RightPath, file.RelativePath);

        FileDiffResult built;

        try
        {
            built = await Task.Run(() => SyncContentDiff.Build(leftPath, rightPath), CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.ContentCompareFailed(ex, file.RelativePath);
            _dialogs.Error(Strings.Sync_Op_ContentCompareTitle, FormatUncError(ex, leftPath, rightPath));
            return;
        }

        _logger.ContentCompareOpened(file.RelativePath, built.Added, built.Removed);

        var dialog = new FileDiffDialogViewModel(_settings, file, leftPath, rightPath, built.Lines, built.Added, built.Removed, built.Unavailable);
        await _dialogs.ShowAsync(dialog);
    }

    private bool CanRun()
    {
        return !_session.IsBusy;
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task CompareAsync()
    {
        return ExecuteCompareAsync(CancellationToken.None);
    }

    private async Task ExecuteCompareAsync(CancellationToken external)
    {
        if (_session.IsBusy)
        {
            return;
        }

        _statusVersion++;
        var left = _setup.LeftPath.Trim();
        var right = _setup.RightPath.Trim();

        if (string.IsNullOrEmpty(left) || string.IsNullOrEmpty(right))
        {
            _dialogs.Warning(Strings.Sync_Op_CompareTitle, Strings.Sync_Op_SpecifyBoth);
            return;
        }

        var stopwatch = Stopwatch.StartNew();

        var request = new CompareDirectoriesRequest(left, right, _setup.Exclusions, _setup.CurrentMode, _setup.CurrentWinner, _setup.Mirror);
        var previous = Result;

        var outcome = await _session.RunAsync<object>(
            CompareCaption,
            "Comparing folders:",
            (token, progress) =>
            {
                if (!Directory.Exists(left) || !Directory.Exists(right))
                {
                    return new CompareRefused(Strings.Sync_Op_FolderMissingDisk);
                }

                if (SyncRoots.Refusal(left, right) is { } refusal)
                {
                    return new CompareRefused(refusal);
                }

                _logger.CompareStarted(left, right);

                var compared = _compare.Execute(request, token, progress);
                return new ComparePreparation(
                    compared,
                    SyncComparisonSummary.Capture(compared),
                    compared.IncompleteDirectories(),
                    compared.SkippedLinks());
            },
            external: external,
            formatError: ex => FormatUncError(ex, left, right));

        stopwatch.Stop();

        if (outcome is CompareRefused refused)
        {
            DiscardComparisonIfInputChanged();
            _dialogs.Warning(Strings.Sync_Op_CompareTitle, refused.Text);
            return;
        }

        if (outcome is not ComparePreparation prepared)
        {
            DiscardComparisonIfInputChanged();
            return;
        }

        if (!ReferenceEquals(Result, previous))
        {
            ReportSuperseded();
            return;
        }

        if (!string.Equals(_setup.LeftPath.Trim(), request.LeftPath, StringComparison.Ordinal)
            || !string.Equals(_setup.RightPath.Trim(), request.RightPath, StringComparison.Ordinal)
            || !string.Equals(_setup.Exclusions.Trim(), request.Exclusions.Trim(), StringComparison.Ordinal))
        {
            ClearComparison();
            Report(Strings.Sync_Op_InputsChanged);
            return;
        }

        var summary = prepared.Summary;
        var modeChanged = request.Mode != _setup.CurrentMode || request.Mirror != _setup.Mirror || request.Winner != _setup.CurrentWinner;
        if (modeChanged && prepared.Result.ApplyModeAndCheckStatusChanges(_setup.CurrentMode, _setup.Mirror, _setup.CurrentWinner))
        {
            summary = SyncComparisonSummary.Capture(prepared.Result);
        }

        Result = prepared.Result;
        _comparedExclusions = request.Exclusions.Trim();
        Outcomes = [];
        HashesCompared = false;
        ApplyPlanState(_planState.AfterComparison());
        RaiseComparisonChanged(SyncComparisonChange.Reloaded, summary);
        var unreadable = prepared.Unreadable;
        var incomplete = SyncPlanNarrative.DescribeIncomplete(unreadable);
        Report(Strings.Format_Sync_Op_CompareFinished(stopwatch.Elapsed.TotalSeconds.ToString("F2"), incomplete is null ? string.Empty : $". {incomplete}"));

        if (incomplete is not null)
        {
            _logger.CompareIncomplete(unreadable.Count, unreadable[0]);
            _notifier.Notify(incomplete, StatusSeverity.Warning);
        }

        ReportSkippedLinks(prepared.SkippedLinks);

        _logger.CompareFinished(_ledger.Total, (long)stopwatch.Elapsed.TotalMilliseconds);
        RaiseProfileRun(_setup.ActiveProfileId, Result, null, (long)stopwatch.Elapsed.TotalMilliseconds, summary: summary);

        var compared = Result;

        await ReadGitStateAsync();

        if (ReferenceEquals(Result, compared) && await _git.OfferToSkipAsync(compared, () => _setup.Exclusions) is { } exclusions)
        {
            _setup.Exclusions = exclusions;
            await CompareAsync();
        }
    }

    private void ReportSkippedLinks(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            return;
        }

        _logger.CompareLinksSkipped(paths.Count, paths[0]);
        _notifier.Notify(SyncPlanNarrative.DescribeSkippedLinks(paths));
    }

    private Task ReadGitStateAsync()
    {
        return Result is null
            ? Task.CompletedTask
            : _git.ReadAsync(Result.LeftPath, Result.RightPath, CancellationToken.None);
    }

    private bool CanHash()
    {
        return !_session.IsBusy && Result is not null;
    }

    [RelayCommand(CanExecute = nameof(CanHash))]
    private async Task HashAsync()
    {
        if (_session.IsBusy || Result is null)
        {
            return;
        }

        var result = Result;
        var statusVersion = _statusVersion;
        var stopwatch = Stopwatch.StartNew();

        _logger.HashStarted();

        var summary = await _session.RunAsync(
            Strings.Sync_Op_HashCaption,
            "Computing hashes:",
            (token, progress) =>
            {
                var done = 0;
                SyncHasher.HashModified(result.Root, result.LeftPath, result.RightPath, progress, ref done, token, _logger);
                return SyncComparisonSummary.Capture(result);
            },
            _ledger.ModifiedCount,
            CancellationToken.None);

        stopwatch.Stop();

        if (summary is null)
        {
            DiscardComparisonIfInputChanged();
            return;
        }

        if (!ReferenceEquals(Result, result))
        {
            ReportSuperseded();
            return;
        }

        Outcomes = [];
        HashesCompared = true;
        RaiseComparisonChanged(SyncComparisonChange.Recomputed, statusVersion == _statusVersion ? summary : null);
        Report(Strings.Format_Sync_Op_HashesFinished(stopwatch.Elapsed.TotalSeconds.ToString("F2")));

        _logger.HashFinished((long)stopwatch.Elapsed.TotalMilliseconds);
        DiscardComparisonIfInputChanged();
    }

    private bool CanSync()
    {
        return !_session.IsBusy
            && Result is not null
            && _planState.IsExecutable
            && !HasPending
            && _ledger.SyncIsPrimary;
    }

    [RelayCommand(CanExecute = nameof(HasPending))]
    private void ResolveAllToRight()
    {
        ResolveAll(SyncAction.CopyToRight);
    }

    [RelayCommand(CanExecute = nameof(HasPending))]
    private void ResolveAllToLeft()
    {
        ResolveAll(SyncAction.CopyToLeft);
    }

    [RelayCommand(CanExecute = nameof(HasPending))]
    private void ResolveAllSkip()
    {
        ResolveAll(SyncAction.Skip);
    }

    private void ResolveAll(SyncAction action)
    {
        if (!_session.CanEditPlan || Result is null)
        {
            return;
        }

        var count = Result.ResolveAllConflicts(action);
        RaiseComparisonChanged(SyncComparisonChange.ActionsChanged);
        _session.StatusCaption = Strings.Format_Sync_Op_ResolvedCount(count);
    }

    private void RaiseProfileRun(
        string? profileId,
        ComparisonResult? comparison,
        SyncReport? report,
        long elapsedMs,
        SyncVerifyState verify = SyncVerifyState.None,
        SyncComparisonSummary? summary = null)
    {
        if (profileId is not null)
        {
            ProfileRunCompleted?.Invoke(
                new(profileId, comparison, report, elapsedMs, verify)
                {
                    Summary = summary,
                });
        }
    }

    private void RaiseComparisonChanged(SyncComparisonChange change, SyncComparisonSummary? summary = null)
    {
        if (change is SyncComparisonChange.Reloaded or SyncComparisonChange.Rebuilt or SyncComparisonChange.Recomputed)
        {
            _statusVersion++;
        }

        ComparisonChanged?.Invoke(change, summary);
    }

    private void ApplyPlanState(SyncPlanFreshnessState state)
    {
        _planState = state;
        _ledger.SetPlanState(state);
        SyncCommand.NotifyCanExecuteChanged();
    }

    private void Report(string summary)
    {
        _reportSummary(summary);
        _session.StatusCaption = summary;
    }

    private void ReportSuperseded()
    {
        _session.StatusCaption = Strings.Sync_Op_Superseded;
        DiscardComparisonIfInputChanged();
    }

    private sealed record ComparePreparation(
        ComparisonResult Result,
        SyncComparisonSummary Summary,
        IReadOnlyList<string> Unreadable,
        IReadOnlyList<string> SkippedLinks);

    private sealed record CompareRefused(string Text);
}
