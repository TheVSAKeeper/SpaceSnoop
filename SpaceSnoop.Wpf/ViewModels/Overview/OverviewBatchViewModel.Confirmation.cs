using MahApps.Metro.IconPacks;

namespace SpaceSnoop.Wpf.ViewModels.Overview;

public sealed partial class OverviewBatchViewModel
{
    private sealed record ConfirmedSync(CompareDirectoriesRequest Request, bool RecycleOverwritten, bool AllowPermanentNetworkDelete);

    private async Task<Dictionary<OverviewRowViewModel, ConfirmedSync>?> ConfirmSyncAsync(IReadOnlyList<OverviewRowViewModel> targets, bool batch)
    {
        var excluded = _rows.Rows.Count - targets.Count;
        var requests = targets.ToDictionary(row => row, row => (Request: BuildCompareRequest(row.Profile), row.Comparison, row.Name));
        var recycleOverwritten = _settings.GetBool(SettingsKeys.SyncRecycleOverwritten, AppDefaults.SyncRecycleOverwrittenDefault);

        bool IsCurrent()
        {
            var sameTargets = batch
                ? _rows.Rows.Count == targets.Count + excluded && targets.SequenceEqual(BatchTargets())
                : _rows.Rows.Contains(targets[0]);

            return !IsBusy && sameTargets
                && recycleOverwritten == _settings.GetBool(SettingsKeys.SyncRecycleOverwritten, AppDefaults.SyncRecycleOverwrittenDefault)
                && requests.All(item => ReferenceEquals(item.Key.Comparison, item.Value.Comparison)
                    && item.Key.Name == item.Value.Name
                    && BuildCompareRequest(item.Key.Profile) == item.Value.Request);
        }

        var (planned, affected, prepared) = await Task.Run(
            () =>
            {
                var plans = OverviewNarrative.SumPlans(requests.Values.Select(static value => value.Comparison));
                var incomplete = requests.Values
                    .Where(static value => value.Comparison?.IncompleteDirectories().Count > 0)
                    .Select(static value => value.Name)
                    .ToList();
                var actions = requests.ToDictionary(
                    static item => item.Key,
                    item => new ConfirmedSync(
                        item.Value.Request,
                        recycleOverwritten,
                        OverviewNarrative.HasNetworkDeleteOrOverwrite(item.Value.Request, item.Value.Comparison, recycleOverwritten)));

                return (plans, incomplete, actions);
            },
            CancellationToken.None);

        if (!IsCurrent())
        {
            return null;
        }

        var permanentNetwork = prepared.Values.Any(static action => action.AllowPermanentNetworkDelete);
        var destructive = permanentNetwork || planned is null || (planned.Deletes + planned.DirDeletes) > 0;
        var confirm = new ConfirmDialogViewModel(
            batch ? Strings.Overview_Batch_SyncAllTitle : Strings.Overview_Batch_SyncOneTitle,
            PackIconLucideKind.ArrowRightLeft,
            batch
                ? OverviewNarrative.BuildBatchLines(targets.Count, excluded, planned, permanentNetwork)
                : OverviewNarrative.BuildRowLines(targets[0], planned, permanentNetwork),
            [
                new(Strings.Settings_Storage_Cancel, ConfirmChoiceKind.Dismissive),
                new(Strings.Settings_Option_Git_Keep, destructive ? ConfirmChoiceKind.Destructive : ConfirmChoiceKind.Primary),
            ])
        {
            Summary = planned is null ? null : SyncPlanNarrative.DescribePlanVolume(planned, permanentNetwork),
            Warning = OverviewNarrative.BuildSyncWarning(affected, permanentNetwork),
        };

        return await _dialogs.ShowAsync(confirm) && IsCurrent() ? prepared : null;
    }
}
