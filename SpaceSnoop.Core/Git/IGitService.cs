namespace SpaceSnoop.Core.Git;

public interface IGitService
{
    Task<GitRepoState?> ReadAsync(string path, CancellationToken cancel = default);

    Task<IReadOnlyList<GitCommit>> ReadHistoryAsync(string path, int count, CancellationToken cancel = default);
}
