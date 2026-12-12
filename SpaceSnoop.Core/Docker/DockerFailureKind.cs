namespace SpaceSnoop.Core.Docker;

public enum DockerFailureKind
{
    None = 0,
    Unknown = 1,
    CommandNotFound = 2,
    AccessDenied = 3,
    TimedOut = 4,
}
