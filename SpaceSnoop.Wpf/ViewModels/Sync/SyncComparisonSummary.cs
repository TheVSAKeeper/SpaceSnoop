namespace SpaceSnoop.Wpf.ViewModels.Sync;

internal sealed record SyncComparisonSummary(
    Dictionary<ComparisonStatus, int> Files,
    Dictionary<ComparisonStatus, int> Directories,
    FreshnessSummary Freshness)
{
    internal static SyncComparisonSummary Capture(ComparisonResult comparison)
    {
        return SyncFreshness.Summarize(comparison.Root);
    }
}
