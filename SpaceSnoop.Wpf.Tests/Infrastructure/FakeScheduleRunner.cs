using SpaceSnoop.Wpf.Bootstrap.Schedule;

namespace SpaceSnoop.Wpf.Tests;

internal sealed class FakeScheduleRunner : IScheduleRunner
{
    public List<ScheduleRequest> Applied { get; } = [];

    public List<string> Removed { get; } = [];

    public Action<int>? OnCall { get; set; }

    public Func<ScheduleRequest, bool>? Fails { get; set; }

    public Func<string, ScheduleStatus>? OnQuery { get; set; }

    public bool Exists(string taskName)
    {
        return Query(taskName).Exists;
    }

    public ScheduleStatus Query(string taskName)
    {
        return OnQuery?.Invoke(taskName) ?? ScheduleStatus.Missing;
    }

    public ScheduleOutcome Apply(ScheduleRequest request)
    {
        Applied.Add(request);
        OnCall?.Invoke(Applied.Count + Removed.Count);

        return Fails?.Invoke(request) == true
            ? new(false, "планировщик отказал", ScheduleStatus.Missing)
            : new(true, string.Empty, ScheduleStatus.Missing);
    }

    public void Remove(string taskName)
    {
        Removed.Add(taskName);
        OnCall?.Invoke(Applied.Count + Removed.Count);
    }
}
