namespace SpaceSnoop.Wpf.Bootstrap.Schedule;

public readonly record struct ScheduleRequest(bool Enabled, string TaskName, ScheduleInterval Interval, TimeSpan Time, string Argument);

public readonly record struct ScheduleOutcome(bool Ok, string Error, ScheduleStatus Status);

public interface IScheduleRunner
{
    bool Exists(string taskName);

    ScheduleStatus Query(string taskName);

    ScheduleOutcome Apply(ScheduleRequest request);

    void Remove(string taskName);
}

public sealed class ScheduleRunner : IScheduleRunner
{
    public bool Exists(string taskName)
    {
        return SyncScheduler.Exists(taskName);
    }

    public ScheduleStatus Query(string taskName)
    {
        return SyncScheduler.Query(taskName);
    }

    public ScheduleOutcome Apply(ScheduleRequest request)
    {
        if (request.Enabled)
        {
            if (!SyncScheduler.Create(request.TaskName, request.Interval, request.Time, request.Argument, out var error))
            {
                return new(false, error, ScheduleStatus.Missing);
            }
        }
        else if (Exists(request.TaskName) && !SyncScheduler.Disable(request.TaskName, out var failure))
        {
            return new(false, failure, ScheduleStatus.Missing);
        }

        return new(true, string.Empty, Query(request.TaskName));
    }

    public void Remove(string taskName)
    {
        SyncScheduler.Remove(taskName, out _);
    }
}
