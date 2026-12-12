namespace SpaceSnoop.Wpf.ViewModels.Sync;

internal sealed record SyncComparisonSummary(
    Dictionary<ComparisonStatus, int> Files,
    Dictionary<ComparisonStatus, int> Directories,
    FreshnessSummary Freshness)
{
    internal (PlannedActions Actions, bool HasPending)? Plan { get; init; }

    internal Dictionary<DirectoryComparison, (long Left, long Right)>? DirectorySizes { get; init; }

    internal static SyncComparisonSummary Capture(ComparisonResult comparison)
    {
        return SyncFreshness.Summarize(comparison.Root);
    }
}
