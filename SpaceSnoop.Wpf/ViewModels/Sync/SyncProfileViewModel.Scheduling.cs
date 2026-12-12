using System.Globalization;

namespace SpaceSnoop.Wpf.ViewModels.Sync;

public sealed partial class SyncProfileViewModel
{
    private bool _suppress;
    private bool _confirmedEnabled;

    internal int ProbeTimeoutMs { get; set; } = AppDefaults.PathProbeTimeoutMs;

    internal int EnableAttempt { get; private set; }

    internal Task PendingEnable { get; private set; } = Task.CompletedTask;

    internal bool HasConfirmedSchedule => _confirmedEnabled;

    internal int StatusVersion { get; private set; }

    public bool IsRemoving { get; private set; }

    internal string TaskName => SyncScheduler.TaskNameFor(Id);

    public void ApplyStatus(ScheduleStatus status)
    {
        StatusVersion++;
        IsScheduled = status.Exists;
        OsEnabled = !status.Exists || status.Enabled;
        NextRun = status.Exists ? status.NextRun : "–";
        LastRun = status.Exists ? status.LastRun : "–";
        LastResult = status.Exists ? status.LastResultText : "–";
        IsStale = status.Exists && SyncScheduler.IsStale(status.Action, Environment.ProcessPath ?? string.Empty);
    }

    internal async Task<bool> ValidateEnableAsync(bool value)
    {
        var attempt = EnableAttempt;
        if (!value || await RefuseSchedulingAsync() is not { } reason)
        {
            return true;
        }

        if (!IsRemoving && attempt == EnableAttempt)
        {
            Message = reason;
            CommitEnabled(false);
        }

        return false;
    }

    internal void CommitEnabled(bool value)
    {
        _suppress = true;
        Enabled = value;
        _confirmedEnabled = value;
        _suppress = false;
    }

    internal bool IsCurrent(int attempt)
    {
        return !IsRemoving && attempt == EnableAttempt && _parent.Profiles.Contains(this);
    }

    internal async Task<bool> ApplyScheduleAsync(bool? enabled = null)
    {
        if (IsRemoving || !_parent.Profiles.Contains(this))
        {
            return false;
        }

        var attempt = ++EnableAttempt;
        var request = BuildScheduleRequest(enabled);
        var outcome = await _parent.Scheduler.ApplyAsync(request);
        if (!IsCurrent(attempt))
        {
            return false;
        }

        if (outcome.Ok && enabled.HasValue)
        {
            CommitEnabled(enabled.Value);
        }

        ApplyScheduleOutcome(outcome);
        return outcome.Ok;
    }

    internal Task RemoveTaskAsync()
    {
        IsRemoving = true;
        OnPropertyChanged(nameof(IsRemoving));
        EnableAttempt++;
        _editSession++;
        return _parent.Scheduler.RemoveAsync(TaskName);
    }

    private ScheduleRequest BuildScheduleRequest(bool? enabled)
    {
        TimeSpan.TryParse(Time, CultureInfo.InvariantCulture, out var time);

        return new(enabled ?? _confirmedEnabled, TaskName, ToModel().Interval, time, $"{AppInfo.SyncArgument} {Id}");
    }

    private void ApplyScheduleOutcome(ScheduleOutcome outcome)
    {
        if (!outcome.Ok)
        {
            Message = Strings.Format_Schedule_Profile_ApplyFailed(outcome.Error);
            _parent.LogTaskFailed(DisplayName, outcome.Error);
            return;
        }

        Message = Enabled
            ? Strings.Schedule_Profile_Saved
            : Strings.Schedule_Profile_SavedDisabled;

        _parent.LogSaved(DisplayName, Enabled);
        ApplyStatus(outcome.Status);
    }

    partial void OnEnabledChanged(bool value)
    {
        if (_suppress)
        {
            return;
        }

        PendingEnable = ApplyEnabledAsync(value);
    }

    private async Task ApplyEnabledAsync(bool value)
    {
        var attempt = ++EnableAttempt;

        try
        {
            var reason = value ? await RefuseSchedulingAsync() : null;

            if (!IsCurrent(attempt) || Enabled != value)
            {
                return;
            }

            if (reason is null)
            {
                _confirmedEnabled = value;
                _parent.Persist();
                await ApplyScheduleAsync();
                return;
            }

            Message = reason;
            CommitEnabled(false);
            _parent.Persist();
        }
        catch (Exception exception)
        {
            Message = Strings.Format_Schedule_Profile_ApplyFailed(exception.Message);
            _parent.LogTaskFailed(DisplayName, exception.Message);
        }
    }

    private Task<string?> RefuseSchedulingAsync(CancellationToken cancellationToken = default)
    {
        return SyncProfileValidation.RefuseSchedulingAsync(CaptureSchedulingInput, ProbeTimeoutMs, cancellationToken);
    }

    private (string Left, string Right, bool TimeInvalid) CaptureSchedulingInput()
    {
        return (LeftPath.Trim(), RightPath.Trim(), TimeApplicable && !SyncProfile.IsValidTime(Time));
    }
}
