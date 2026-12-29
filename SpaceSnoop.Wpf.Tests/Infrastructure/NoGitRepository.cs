using SpaceSnoop.Core.Git;

namespace SpaceSnoop.Wpf.Tests;

internal sealed class NoGitRepository : IGitService
{
    public Task<GitRepoState?> ReadAsync(string path, CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        return Task.FromResult<GitRepoState?>(null);
    }

    public Task<IReadOnlyList<GitCommit>> ReadHistoryAsync(string path, int count, CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<GitCommit>>([]);
    }
}
