namespace SpaceSnoop.Wpf.Bootstrap.Schedule;

internal static class ScheduleWork
{
    private static readonly ConcurrentExclusiveSchedulerPair Queue = new(TaskScheduler.Default);

    private static readonly TaskFactory Writes = new(
        CancellationToken.None,
        TaskCreationOptions.DenyChildAttach | TaskCreationOptions.HideScheduler,
        TaskContinuationOptions.None,
        Queue.ExclusiveScheduler);

    internal static Task<ScheduleOutcome> ApplyAsync(this IScheduleRunner scheduler, ScheduleRequest request)
    {
        return Writes.StartNew(() => scheduler.Apply(request), CancellationToken.None);
    }

    internal static Task RemoveAsync(this IScheduleRunner scheduler, string taskName)
    {
        return Writes.StartNew(() => scheduler.Remove(taskName), CancellationToken.None);
    }

    internal static Task<ScheduleOutcome> ReplaceLegacyAsync(this IScheduleRunner scheduler, ScheduleRequest replacement)
    {
        return Writes.StartNew(
            () =>
            {
                var outcome = scheduler.Apply(replacement);
                if (outcome.Ok)
                {
                    scheduler.Remove(SyncScheduler.LegacyTaskName);
                }

                return outcome;
            },
            CancellationToken.None);
    }

    internal static void FinishPendingWrites()
    {
        Queue.Complete();
        Queue.Completion.GetAwaiter().GetResult();
    }
}
