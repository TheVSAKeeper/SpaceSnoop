namespace SpaceSnoop.Wpf.ViewModels.Sync;

public sealed partial class SyncOperationsViewModel
{
    internal async Task AdoptProfileAsync(string name, ComparisonResult comparison, bool flatView)
    {
        if (_session.IsBusy)
        {
            AdoptComparison(comparison);
            _session.StatusCaption = Strings.Format_Sync_ProfileAppliedWithComparison(name);
            return;
        }

        var version = _statusVersion;
        var id = _setup.ActiveProfileId;
        var exclusions = _setup.Exclusions.Trim();

        while (IsCurrent())
        {
            var mode = (_setup.CurrentMode, _setup.Mirror, _setup.CurrentWinner);
            comparison.ApplyMode(mode.CurrentMode, mode.Mirror, mode.CurrentWinner);
            SyncComparisonSummary summary;

            try
            {
                summary = await PrepareProfileAsync(comparison, flatView);
            }
            catch (Exception exception)
            {
                _logger.SyncOperationFailed(exception, CompareCaption);

                if (IsCurrent())
                {
                    _dialogs.Error(Strings.Sync_Op_CompareTitle, exception.Message);
                }

                return;
            }

            if (!IsCurrent())
            {
                return;
            }

            if (mode == (_setup.CurrentMode, _setup.Mirror, _setup.CurrentWinner))
            {
                PublishAdopted(comparison, summary);
                _session.StatusCaption = Strings.Format_Sync_ProfileAppliedWithComparison(name);
                return;
            }
        }

        bool IsCurrent()
        {
            return version == _statusVersion
                && !_session.IsBusy
                && id == _setup.ActiveProfileId
                && comparison.LeftPath == _setup.LeftPath.Trim()
                && comparison.RightPath == _setup.RightPath.Trim()
                && exclusions == _setup.Exclusions.Trim();
        }
    }

    private static async Task<SyncComparisonSummary> PrepareProfileAsync(ComparisonResult comparison, bool flatView)
    {
        var statistics = Task.Run(() => SyncComparisonSummary.Capture(comparison));
        var plan = Task.Run(() =>
        {
            var actions = comparison.CountPlannedActions(out var pending);
            return (actions, pending);
        });

        var sizes = flatView ? null : Task.Run(() => SyncRowsProjector.BuildDirSizeCache(comparison.Root));
        await Task.WhenAll(statistics, plan, sizes ?? Task.CompletedTask).ConfigureAwait(false);

        return statistics.Result with
        {
            Plan = plan.Result,
            DirectorySizes = sizes?.Result,
        };
    }

    private void PublishAdopted(ComparisonResult comparison, SyncComparisonSummary? summary)
    {
        Result = comparison;
        LastReport = null;
        _comparedExclusions = _setup.Exclusions.Trim();
        Outcomes = [];
        HashesCompared = false;
        ApplyPlanState(_planState.AfterComparison());
        RaiseComparisonChanged(SyncComparisonChange.Reloaded, summary);
        _reportSummary(Strings.Sync_Op_CarriedOver);
        _ = ReadGitStateAsync();
    }
}
