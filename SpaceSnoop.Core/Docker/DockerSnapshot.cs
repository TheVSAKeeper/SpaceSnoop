namespace SpaceSnoop.Core.Docker;

public sealed record DockerSnapshot(bool Available, IReadOnlyList<DockerUsage> Buckets, string? Error)
{
    public DockerFailureKind FailureKind { get; init; }

    public static DockerSnapshot Unavailable(string error, DockerFailureKind kind = DockerFailureKind.Unknown)
    {
        return new(false, [], error) { FailureKind = kind };
    }

    public static DockerSnapshot Ok(IReadOnlyList<DockerUsage> buckets)
    {
        return new(true, buckets, null);
    }
}
