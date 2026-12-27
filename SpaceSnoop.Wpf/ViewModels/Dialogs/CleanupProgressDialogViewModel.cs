using System.Diagnostics;

namespace SpaceSnoop.Wpf.ViewModels.Dialogs;

public readonly record struct CleanupRequest(
    IReadOnlyList<CleanupTarget> Targets,
    long EstimatedBytes,
    int EstimatedFiles,
    CancellationToken External = default);

public sealed partial class CleanupProgressDialogViewModel : OperationDialogViewModelBase
{
    private readonly CleanupRequest _request;
    private readonly CleanupService _service;
    private readonly ILogger _logger;
    private readonly OperationProgressState _progress = new();
    private readonly UiProgressPoller _progressPoller;
    private readonly PerformanceOperations _operations;
    private readonly List<string> _reportedErrors = [];
    private PerformanceOperation? _reported;
    private long _started;
    private DateTime _startedAtUtc;

    private bool _cancelMissedIndivisible;
    private int _startedTargets;
    private string? _incompleteWalk;

    public DeletionStop Stop { get; }

    public DeletionCompletion Completion { get; } = new();

    public string CancelCaption => Stop.CanAsk ? Strings.Overview_Stop : Strings.Dialog_Delete_CancelRequested;

    public string CancelHint => Strings.Dialog_Delete_CancelHintPerm;

    public bool RetryRequested { get; private set; }

    public bool CanRetry => IsFinished && (HasErrors || Cancelled);

    public string? IncompleteText { get; private set; }

    public bool HasMore => Issues.Count < _reportedErrors.Count;

    [ObservableProperty]
    private string _targetName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCancelStep))]
    private bool _isStepIndivisible;

    [ObservableProperty]
    private bool _isDetailsExpanded;

    [ObservableProperty]
    private bool _isFailureExpanded;

    public override string Title => Strings.Cleanup_Confirm_Title;

    public string ActionText => Strings.Dialog_Cleanup_Action;

    public string PlanText { get; }

    public string FateText => Strings.Dialog_Cleanup_Fate;

    public long FreedBytes { get; private set; }

    public int Deleted { get; private set; }

    public int Skipped { get; private set; }

    public string FirstError { get; private set; } = string.Empty;

    public string ResultText => Failure is not null
        ? StatusText
        : Summarize(Deleted, FreedBytes, Cancelled, _cancelMissedIndivisible, Skipped, FirstError, false);

    public string ResultHeading => Failure is not null
        ? Strings.Dialog_Cleanup_FailedEnd
        : CleanupOutcomeText.For(new CleanupReport(FreedBytes, Deleted, Skipped, _reportedErrors, Cancelled));

    public string FreedText => SizeFormatter.Format(FreedBytes);

    public string DeletedText => Deleted.ToString("N0");

    public string SkippedText => Skipped.ToString("N0");

    public bool HasSkipped => Skipped > 0;

    public bool ShowIndivisibleResult => IsFinished && _cancelMissedIndivisible;

    public string FailureText => Failure?.Message ?? string.Empty;

    public IReadOnlyList<CleanupIssue> Issues { get; private set; } = [];

    public bool HasErrorDetails => IsFinished && _reportedErrors.Count > 0;

    public string ErrorDetailsText => string.Join(Environment.NewLine, _reportedErrors);

    public string ErrorDetailsCaption => FormatErrorDetails(_reportedErrors.Count, Skipped);

    public bool WasCancelled => Cancelled;

    public bool HasFailure => Failure is not null;

    public bool IsIndeterminate => _request.EstimatedFiles == 0;

    public bool CanCancelStep => !IsStepIndivisible;

    public string IndivisibleText => Strings.Dialog_Cleanup_Indivisible;

    protected override string RunningStatus => Strings.Dialog_Cleanup_Running;

    protected override bool CloseResult => FreedBytes > 0;

    protected override bool HasFailedItems => Skipped > 0 || FirstError.Length > 0;

    public CleanupProgressDialogViewModel(CleanupRequest request, CleanupService service, IUiDispatcher uiDispatcher, ILogger logger, PerformanceOperations operations)
    {
        _request = request;
        Stop = new(this);
        Stop.PropertyChanged += (_, _) => OnPropertyChanged(nameof(CancelCaption));
        _operations = operations;
        _service = service;
        _logger = logger;
        _progressPoller = new(uiDispatcher, OnProgressTick);

        TargetName = request.Targets.Count == 1
            ? CleanupText.Name(request.Targets[0])
            : Strings.Format_Dialog_Cleanup_TargetSelected(request.Targets.Count);

        PlanText = Strings.Format_Dialog_Cleanup_PlanFormat(SizeFormatter.Format(request.EstimatedBytes), request.EstimatedFiles.ToString("N0"));
    }

    [RelayCommand]
    private void Retry()
    {
        if (CanRetry)
        {
            RetryRequested = true;
            CloseCommand.Execute(null);
        }
    }

    [RelayCommand]
    private void ShowMore()
    {
        Issues = _reportedErrors.Take(Issues.Count + AppDefaults.CleanupReportedErrorsLimit).Select(CleanupIssue.From).ToArray();
        OnPropertyChanged(nameof(Issues));
        OnPropertyChanged(nameof(HasMore));
    }

    internal static string FormatErrorDetails(int shown, int skipped)
    {
        var text = Strings.Format_Dialog_Cleanup_ReasonsLine(shown.ToString("N0"), Strings.Format_Dialog_Cleanup_ReasonWord(shown));
        var omitted = Math.Max(0, skipped - shown);
        if (omitted > 0)
        {
            text += Strings.Format_Dialog_Cleanup_SkippedOmitted(omitted.ToString("N0"), Strings.Format_Dialog_Cleanup_SkipWord(omitted));
        }

        return text;
    }

    internal string DescribeAutomationOutcome()
    {
        return McpCleanupText.Summarize(Deleted, FreedBytes, Cancelled, _cancelMissedIndivisible, Skipped, FirstError.Length > 0);
    }

    internal static string Summarize(int deleted, long freed, bool cancelled, bool binClearedDespiteCancel, int skipped, string firstError, bool includeFirstError = true)
    {
        var outcome = CleanupOutcomeText.For(CleanupOutcomeText.Classify(deleted, skipped, firstError.Length > 0, cancelled));
        var text = Strings.Format_Dialog_Cleanup_Summary(outcome, deleted.ToString("N0"), SizeFormatter.Format(freed));
        if (skipped > 0)
        {
            text += Strings.Format_Dialog_Cleanup_SummarySkipped(skipped.ToString("N0"));
        }

        if (includeFirstError && firstError.Length > 0)
        {
            text += skipped > 0 ? $" – {firstError}" : $". {firstError}";
        }
        else
        {
            text += ".";
        }

        if (!binClearedDespiteCancel)
        {
            return text;
        }

        return Strings.Format_Dialog_Cleanup_RecycleNotStopped(text.TrimEnd('.'));
    }

    internal static bool ClearedDespiteCancel(CleanupTarget target, CleanupReport report, bool cancelRequested)
    {
        return target.IsIndivisible && cancelRequested && !report.Cancelled && report.Deleted > 0;
    }

    protected override async Task ExecuteAsync(CancellationToken token)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _request.External);

        _progress.Reset();
        _progressPoller.Start();

        try
        {
            foreach (var target in _request.Targets)
            {
                await Stop.WaitAsync(linked.Token);
                linked.Token.ThrowIfCancellationRequested();

                IsStepIndivisible = target.IsIndivisible;
                ReportOperation(
                    Strings.Format_Dialog_Cleanup_CleaningTarget(CleanupText.Name(target)),
                    $"Cleaning: {target.Id}",
                    Deleted,
                    FreedBytes);

                var progress = new OffsetProgress(_progress, Deleted, FreedBytes);
                var report = await Task.Run(() => _service.Clean(target, progress, linked.Token, Stop.Wait), linked.Token);
                _startedTargets++;
                if (report.IncompleteWalk)
                {
                    _incompleteWalk = Strings.Format_Dialog_Cleanup_Incomplete(CleanupText.Name(target));
                }

                IsStepIndivisible = false;
                Tally(target, report, linked.Token.IsCancellationRequested);

                if (report.Cancelled)
                {
                    throw new OperationCanceledException(linked.Token);
                }
            }
        }
        finally
        {
            IsStepIndivisible = false;
            await _progressPoller.StopAsync();
        }
    }

    protected override void OnStarting()
    {
        _started = Stopwatch.GetTimestamp();
        _startedAtUtc = DateTime.UtcNow;
        ReportOperation(Strings.Dialog_Cleanup_Preparing, "Preparing cleanup", 0, 0);
        _logger.CleanupRunStarted(_request.Targets.Count, _request.EstimatedBytes);
    }

    protected override void OnFinished()
    {
        Stop.Finish(Completion);
        IsDetailsExpanded = HasErrorDetails;
        IncompleteText = _incompleteWalk;
        if (Cancelled && _startedTargets < _request.Targets.Count)
        {
            var remaining = string.Join(", ", _request.Targets.Skip(_startedTargets).Select(CleanupText.Name));
            IncompleteText = $"{IncompleteText} {Strings.Format_Dialog_Cleanup_NotStarted(remaining)}".Trim();
        }

        ShowMore();
        OnPropertyChanged(nameof(CanRetry));
        OnPropertyChanged(nameof(IncompleteText));
        OnPropertyChanged(nameof(ResultText));
        OnPropertyChanged(nameof(ResultHeading));
        OnPropertyChanged(nameof(FreedText));
        OnPropertyChanged(nameof(DeletedText));
        OnPropertyChanged(nameof(SkippedText));
        OnPropertyChanged(nameof(HasSkipped));
        OnPropertyChanged(nameof(ShowIndivisibleResult));
        OnPropertyChanged(nameof(HasFailure));
        OnPropertyChanged(nameof(FailureText));
        OnPropertyChanged(nameof(HasErrorDetails));
        OnPropertyChanged(nameof(ErrorDetailsText));
        OnPropertyChanged(nameof(ErrorDetailsCaption));
        _operations.ReportCleanup(new(_startedAtUtc, DateTime.UtcNow, Deleted, Skipped, FreedBytes, Cancelled, Failure?.Message,
            _reportedErrors.Take(AppDefaults.CleanupReportedErrorsLimit).ToArray()));
        _operations.Release(_reported);
        _reported = null;
        if (Cancelled)
        {
            _logger.CleanupRunCancelled(Deleted, FreedBytes);
            return;
        }

        if (Failure is { } failure)
        {
            _logger.CleanupRunFailed(failure);
            return;
        }

        _logger.CleanupRunFinished(Deleted, FreedBytes, Skipped);
        Completion.Finish(this, Deleted > 0 && !_cancelMissedIndivisible && !_request.External.IsCancellationRequested);
    }

    protected override string BuildSummary()
    {
        if (Failure is { } failure)
        {
            return Strings.Format_Settings_Update_StatusFailed(failure.Message);
        }

        return Summarize(Deleted, FreedBytes, Cancelled, _cancelMissedIndivisible, Skipped, FirstError);
    }

    private void Tally(CleanupTarget target, CleanupReport report, bool cancelRequested)
    {
        _cancelMissedIndivisible |= ClearedDespiteCancel(target, report, cancelRequested);

        FreedBytes += report.FreedBytes;
        Deleted += report.Deleted;
        Skipped += report.Skipped;
        var errors = report.UnavailableReason == CleanupAvailability.None
            ? report.Errors
            : [$"«{CleanupText.Name(target)}»: {CleanupText.Availability(report.UnavailableReason)}"];

        _reportedErrors.AddRange(errors);

        if (FirstError.Length == 0 && errors.Count > 0)
        {
            FirstError = errors[0];
        }
    }

    private void OnProgressTick()
    {
        Apply(_progress.CreateSnapshot());
    }

    private void Apply(OperationProgress update)
    {
        if (IsFinished)
        {
            return;
        }

        var done = update.Completed;
        var total = _request.EstimatedFiles;

        CurrentPath = update.Current;
        CountText = total > 0 ? $"{done:N0} / {total:N0}" : done.ToString("N0");
        ProgressValue = total > 0 ? Math.Clamp((double)done / total, 0d, 1d) : 0d;
        ReportOperation(
            _reported?.Name ?? Strings.Cleanup_Confirm_Title,
            _reported?.EnglishName ?? "Disk cleanup",
            done,
            update.Bytes);
    }

    private void ReportOperation(string name, string englishName, int completed, long bytes)
    {
        var operation = new PerformanceOperation(name, completed, bytes, Stopwatch.GetElapsedTime(_started), LogicalBytes: true)
        {
            EnglishName = englishName,
        };

        if (_operations.TryReport(operation, _reported))
        {
            _reported = operation;
        }
    }

    private sealed class OffsetProgress(OperationProgressState state, int completed, long bytes) : IProgress<OperationProgress>
    {
        public void Report(OperationProgress value)
        {
            state.Report(new(completed + value.Completed, value.Current, bytes + value.Bytes));
        }
    }
}
