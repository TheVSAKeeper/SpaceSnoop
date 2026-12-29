using KeepShell.Services;
using SpaceSnoop.Core.Git;
using System.ComponentModel;
using System.Windows.Input;

namespace SpaceSnoop.Wpf.ViewModels.Sync;

public sealed partial class SyncViewModel : ObservableObject, IPageHeader, IPageStatus
{
    private readonly ISettingsStore _settings;
    private readonly IAppNavigator _navigator;

    [ObservableProperty]
    private string _summaryText = Strings.Sync_NotCompared;

    public event Action<SyncProfileRun>? ProfileRunCompleted;

    public SyncGitViewModel Git { get; }

    public SyncSessionViewModel Session { get; }

    public SyncSetupViewModel Setup { get; }

    public SyncOperationsViewModel Operations { get; }

    public SyncExportViewModel Export { get; }

    public SyncRowsViewModel Rows { get; }

    public SyncLedgerViewModel Ledger { get; }

    public string PageTitle => Strings.Settings_Section_Sync;

    public string PageDescription => Strings.Sync_PageDescription;

    public bool IsBusy => Session.IsBusy;

    public string? StatusCaption => Session.StatusCaption;

    public bool IsIndeterminate => Session.IsIndeterminate;

    public double ProgressValue => Session.ProgressValue;

    public double ProgressMax => Session.ProgressMax;

    public ICommand CancelCommand => Session.CancelCommand;

    internal Task PendingProfile { get; private set; } = Task.CompletedTask;

    public SyncViewModel(
        ISettingsStore settings,
        IDialogService dialogs,
        OperationPreferences operations,
        AgentPreferences agent,
        ILogger<SyncViewModel> logger,
        CompareDirectoriesUseCase compare,
        ExecuteSyncUseCase sync,
        ToastNotifier notifier,
        PerformanceOperations performance,
        IFilePicker filePicker,
        IUiDispatcher uiDispatcher,
        IAppNavigator navigator,
        Action<SyncProfileRun>? onProfileRunCompleted = null,
        IScheduleRunner? scheduler = null,
        IGitService? git = null)
    {
        _settings = settings;
        _navigator = navigator;
        ProfileRunCompleted += onProfileRunCompleted;

        Session = new(dialogs, logger, notifier, performance, uiDispatcher, summary => SummaryText = summary);
        Session.PropertyChanged += OnSessionPropertyChanged;

        Git = new(settings, dialogs, logger, git);

        Setup = new(settings, dialogs, operations, filePicker, () => !IsBusy, message => Session.StatusCaption = message, uiDispatcher, scheduler);
        Setup.ProfileSelected += ApplyProfile;

        Ledger = new(Git, () => new(Setup.DirectionIconKind, Setup.DirectionText(), Setup.CurrentMode == SyncMode.Bidirectional));
        Ledger.PropertyChanged += OnLedgerPropertyChanged;

        Operations = new(
            settings,
            dialogs,
            logger,
            compare,
            sync,
            notifier,
            Setup,
            Session,
            Git,
            Ledger,
            summary => SummaryText = summary);

        Operations.ComparisonChanged += OnComparisonChanged;
        Operations.ProfileRunCompleted += RaiseProfileRun;

        Setup.InputChanged += Operations.DiscardComparisonIfInputChanged;
        Setup.ModeChanged += Operations.ReapplyMode;

        Export = new(
            dialogs,
            logger,
            notifier,
            filePicker,
            Setup,
            Session,
            Git,
            () => Operations.Result,
            () => Operations.LastReport);

        Rows = new(settings, operations, agent, Operations.CompareContentAsync, AskAgentAbout, uiDispatcher);
        Rows.RebuildFailed += exception =>
        {
            logger.SyncOperationFailed(exception, SyncOperationsViewModel.CompareCaption);
            dialogs.Error(Strings.Sync_Op_CompareTitle, exception.Message);
        };

        Rows.ActionsChanged += OnActionsChanged;

        _settings.Changed += OnSettingsChanged;
    }

    public void ApplyProfile(SyncProfile profile)
    {
        ApplyProfile(profile, null);
    }

    public void ApplyProfile(SyncProfile profile, ComparisonResult? comparison)
    {
        if (comparison is not null && ReferenceEquals(comparison.Root, Session.ExecutingPlan?.Root))
        {
            return;
        }

        Operations.ClearComparison();
        Setup.Apply(profile);

        Session.StatusCaption = Strings.Format_Sync_ProfileApplied(profile.Name);
        PendingProfile = comparison is null
            ? Task.CompletedTask
            : Operations.AdoptProfileAsync(profile.Name, comparison, Rows.FlatView);
    }

    private void OnSettingsChanged(object? sender, string key)
    {
        if (key == SettingsKeys.ScheduleProfiles)
        {
            Setup.Profiles.Load();
        }
        else if (key == SettingsKeys.SyncGroupFolders && Operations.Result is not null && Rows.FlatView)
        {
            Rows.Rebuild();
        }
    }

    private void AskAgentAbout(SyncNodeViewModel node)
    {
        _navigator.AskAgent(
            ChatQuestion.ForSyncNode(
                node.RelativePath,
                node.Status,
                node.IsDirectory,
                node.LeftSizeText,
                node.RightSizeText,
                node.DiffReason));
    }

    private void RaiseProfileRun(SyncProfileRun run)
    {
        ProfileRunCompleted?.Invoke(run);
    }

    private void OnComparisonChanged(SyncComparisonChange change, SyncComparisonSummary? summary)
    {
        Export.ExportComparisonCommand.Cancel();
        switch (change)
        {
            case SyncComparisonChange.Reloaded:
                Rows.Update(Operations.Result, Operations.Outcomes, true, summary?.DirectorySizes);
                UpdateSummary(summary);
                break;

            case SyncComparisonChange.Recomputed:
                Rows.Update(Operations.Result, Operations.Outcomes);
                UpdateSummary(summary);
                break;

            case SyncComparisonChange.Rebuilt:
                Rows.Rebuild();
                UpdateSummary();
                break;

            case SyncComparisonChange.ActionsChanged:
                Rows.RefreshActions();
                break;

            case SyncComparisonChange.Applied:
                Rows.Update(Operations.Result, Operations.Outcomes);
                Ledger.RefreshAfterSync(Operations.Outcomes);
                UpdateSummaryText();
                break;
        }
    }

    private void OnSessionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(IsBusy):
                if (IsBusy)
                {
                    Export.ExportComparisonCommand.Cancel();
                }

                Rows.SetPlanEditable(Session.CanEditPlan);
                OnPropertyChanged(nameof(IsBusy));
                Setup.NotifyBusyChanged(Session.CanEditPlan);
                Operations.NotifyBusyChanged();
                Export.ExportComparisonCommand.NotifyCanExecuteChanged();
                break;

            case nameof(StatusCaption):
            case nameof(IsIndeterminate):
            case nameof(ProgressValue):
            case nameof(ProgressMax):
                OnPropertyChanged(e.PropertyName);
                break;
        }
    }

    private void OnLedgerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SyncLedgerViewModel.SyncIsPrimary))
        {
            Operations.NotifyPlanChanged();
            Export.ExportComparisonCommand.NotifyCanExecuteChanged();
        }
    }

    private void OnActionsChanged()
    {
        Export.ExportComparisonCommand.Cancel();
        Ledger.RefreshActions();
    }

    private void UpdateSummary(SyncComparisonSummary? summary = null)
    {
        Ledger.Update(Operations.Result, Operations.HashesCompared, summary);

        UpdateSummaryText();
    }

    private void UpdateSummaryText()
    {
        SummaryText = Operations.Result is null
            ? Strings.Sync_NotCompared
            : Strings.Format_Sync_Ledger_Tally(Ledger.IdenticalCount, Ledger.LeftOnlyCount, Ledger.RightOnlyCount, Ledger.ModifiedCount, Ledger.ConflictCount);
    }
}
