using MahApps.Metro.IconPacks;

namespace SpaceSnoop.Wpf.ViewModels.Sync;

public sealed partial class SyncProfileViewModel : ObservableObject
{
    private readonly ScheduleViewModel _parent;

    private int _editSession;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    private string _name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    [NotifyPropertyChangedFor(nameof(MirrorTargetWithoutRecycleBin))]
    [NotifyPropertyChangedFor(nameof(MirrorWarningText))]
    [NotifyPropertyChangedFor(nameof(CanAllowPermanentNetworkDelete), nameof(AllowPermanentNetworkDelete))]
    private string _leftPath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    [NotifyPropertyChangedFor(nameof(MirrorTargetWithoutRecycleBin))]
    [NotifyPropertyChangedFor(nameof(MirrorWarningText))]
    [NotifyPropertyChangedFor(nameof(CanAllowPermanentNetworkDelete), nameof(AllowPermanentNetworkDelete))]
    private string _rightPath;

    [ObservableProperty]
    private string _exclusions;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    [NotifyPropertyChangedFor(nameof(MirrorApplicable))]
    [NotifyPropertyChangedFor(nameof(MirrorWarning))]
    [NotifyPropertyChangedFor(nameof(MirrorTargetWithoutRecycleBin))]
    [NotifyPropertyChangedFor(nameof(MirrorWarningText))]
    [NotifyPropertyChangedFor(nameof(CanAllowPermanentNetworkDelete), nameof(AllowPermanentNetworkDelete))]
    [NotifyPropertyChangedFor(nameof(WinnerApplicable))]
    private int _selectedModeIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MirrorApplicable))]
    [NotifyPropertyChangedFor(nameof(MirrorWarning))]
    [NotifyPropertyChangedFor(nameof(MirrorTargetWithoutRecycleBin))]
    [NotifyPropertyChangedFor(nameof(MirrorWarningText))]
    [NotifyPropertyChangedFor(nameof(CanAllowPermanentNetworkDelete), nameof(AllowPermanentNetworkDelete))]
    private int _selectedWinnerIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MirrorWarning))]
    [NotifyPropertyChangedFor(nameof(MirrorTargetWithoutRecycleBin))]
    [NotifyPropertyChangedFor(nameof(MirrorWarningText))]
    [NotifyPropertyChangedFor(nameof(CanAllowPermanentNetworkDelete), nameof(AllowPermanentNetworkDelete))]
    private bool _mirror;

    private int _selectedIntervalIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScheduleSummary))]
    private string _time;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusIconKind))]
    private bool _enabled;

    [ObservableProperty]
    private bool _isEditing;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _confirmingDelete;

    [ObservableProperty]
    private string _message = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusIconKind))]
    private bool _isScheduled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusIconKind))]
    private bool _osEnabled = true;

    [ObservableProperty]
    private string _nextRun = "–";

    [ObservableProperty]
    private string _lastRun = "–";

    [ObservableProperty]
    private string _lastResult = "–";

    [ObservableProperty]
    private bool _isStale;

    public string Id { get; }

    public IReadOnlyList<SegmentOption> Modes => _parent.Modes;

    public IReadOnlyList<SegmentOption> Winners => _parent.Winners;

    public IReadOnlyList<SegmentOption> IntervalOptions => _parent.IntervalOptions;

    public int SelectedIntervalIndex
    {
        get => _selectedIntervalIndex;
        set
        {
            if (value < 0)
            {
                OnPropertyChanged();
                return;
            }

            if (SetProperty(ref _selectedIntervalIndex, value))
            {
                OnPropertyChanged(nameof(TimeApplicable));
                OnPropertyChanged(nameof(ScheduleSummary));
            }
        }
    }

    public bool PathSuggest => _parent.PathSuggest;

    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Strings.Sync_Quick_Untitled : Name;

    public bool TimeApplicable => SelectedIntervalIndex != 2;

    public bool WinnerApplicable => SelectedModeIndex == 2;

    public bool MirrorApplicable => SelectedModeIndex != 2 || SelectedWinnerIndex is 1 or 2;

    public bool MirrorWarning => Mirror && MirrorApplicable;

    public PackIconLucideKind StatusIconKind =>
        Enabled && IsScheduled && OsEnabled ? PackIconLucideKind.CalendarCheck : PackIconLucideKind.CalendarOff;

    public string Summary
    {
        get
        {
            if (string.IsNullOrWhiteSpace(LeftPath) || string.IsNullOrWhiteSpace(RightPath))
            {
                return Strings.Schedule_Profile_NoFolders;
            }

            var arrow = SelectedModeIndex switch
            {
                1 => "←",
                2 => "↔",
                _ => "→",
            };

            return $"{LeftPath}   {arrow}   {RightPath}";
        }
    }

    public string ScheduleSummary => SelectedIntervalIndex switch
    {
        1 => Strings.Format_Schedule_Profile_HourlySummary(Time),
        2 => Strings.Schedule_Interval_AtLogon,
        _ => Strings.Format_Schedule_Profile_DailySummary(Time),
    };

    public SyncProfileViewModel(ScheduleViewModel parent, SyncProfile model)
    {
        _parent = parent;
        Id = model.Id;

        _suppress = true;
        _name = model.Name;
        _leftPath = model.Left;
        _rightPath = model.Right;
        _exclusions = model.Exclusions;
        _selectedModeIndex = Math.Clamp(model.Mode, 0, 2);
        _selectedWinnerIndex = SyncProfile.IndexOfWinner(model.Winner);
        _mirror = model.Mirror;
        _savedPermanentNetworkDeleteTarget = model.PermanentNetworkDeleteTarget;
        _draftPermanentNetworkDeleteTarget = _savedPermanentNetworkDeleteTarget;
        _selectedIntervalIndex = model.Interval switch
        {
            ScheduleInterval.Hourly => 1,
            ScheduleInterval.OnLogon => 2,
            _ => 0,
        };

        _time = model.Time;
        _enabled = model.Enabled;
        HasConfirmedSchedule = model.Enabled;
        _suppress = false;
    }

    public SyncProfile ToModel()
    {
        return new()
        {
            Id = Id,
            Name = Name.Trim(),
            Left = LeftPath.Trim(),
            Right = RightPath.Trim(),
            Mode = SelectedModeIndex,
            Winner = SyncProfile.WinnerFromIndex(SelectedWinnerIndex),
            Mirror = Mirror,
            PermanentNetworkDeleteTarget = string.Equals(_savedPermanentNetworkDeleteTarget, MirrorTarget, StringComparison.Ordinal)
                ? _savedPermanentNetworkDeleteTarget
                : null,
            Exclusions = Exclusions.Trim(),
            Interval = SelectedIntervalIndex switch
            {
                1 => ScheduleInterval.Hourly,
                2 => ScheduleInterval.OnLogon,
                _ => ScheduleInterval.Daily,
            },
            Time = Time.Trim(),
            Enabled = HasConfirmedSchedule,
        };
    }

    internal void NotifyPathSuggestChanged()
    {
        OnPropertyChanged(nameof(PathSuggest));
    }

    private void Browse(Action<string> assign)
    {
        if (_parent.FilePicker.PickFolder(Strings.Sync_Setup_PickFolder) is { } path)
        {
            assign(path);
        }
    }

    partial void OnIsSelectedChanged(bool value)
    {
        _parent.Bulk.NotifySelectionChanged();
    }

    [RelayCommand]
    private void BrowseLeft()
    {
        Browse(path => LeftPath = path);
    }

    [RelayCommand]
    private void BrowseRight()
    {
        Browse(path => RightPath = path);
    }

    [RelayCommand]
    private void Edit()
    {
        _editSession++;
        Message = string.Empty;
        ConfirmingDelete = false;
        IsSelected = false;
        IsEditing = true;
    }

    [RelayCommand]
    private void Cancel()
    {
        EnableAttempt++;
        _editSession++;
        var model = SyncProfileStore.Find(_parent.Settings, Id);

        if (model is not null)
        {
            _suppress = true;
            Name = model.Name;
            LeftPath = model.Left;
            RightPath = model.Right;
            Exclusions = model.Exclusions;
            SelectedModeIndex = Math.Clamp(model.Mode, 0, 2);
            SelectedWinnerIndex = SyncProfile.IndexOfWinner(model.Winner);
            Mirror = model.Mirror;
            _savedPermanentNetworkDeleteTarget = model.PermanentNetworkDeleteTarget;
            if (SetProperty(ref _draftPermanentNetworkDeleteTarget, _savedPermanentNetworkDeleteTarget, nameof(AllowPermanentNetworkDelete)))
            {
                OnPropertyChanged(nameof(MirrorWarningText));
            }

            SelectedIntervalIndex = model.Interval switch
            {
                ScheduleInterval.Hourly => 1,
                ScheduleInterval.OnLogon => 2,
                _ => 0,
            };

            Time = model.Time;
            Enabled = model.Enabled;
            HasConfirmedSchedule = model.Enabled;
            _suppress = false;
        }

        Message = string.Empty;
        IsEditing = false;
    }

    [RelayCommand]
    private async Task Save()
    {
        var session = _editSession;
        var reason = Enabled ? await RefuseSchedulingAsync() : null;

        if (session != _editSession || IsRemoving || !_parent.Profiles.Contains(this))
        {
            return;
        }

        if (Enabled && reason is not null)
        {
            Message = reason;
            return;
        }

        HasConfirmedSchedule = Enabled;
        _savedPermanentNetworkDeleteTarget = AllowPermanentNetworkDelete ? MirrorTarget : null;
        _draftPermanentNetworkDeleteTarget = _savedPermanentNetworkDeleteTarget;
        NetworkDiscovery.Remember(LeftPath);
        NetworkDiscovery.Remember(RightPath);
        _parent.Persist();
        IsEditing = false;
        await ApplyScheduleAsync();
    }

    [RelayCommand]
    private void ArmDelete()
    {
        ConfirmingDelete = true;
    }

    [RelayCommand]
    private void CancelDelete()
    {
        ConfirmingDelete = false;
    }

    [RelayCommand]
    private async Task Delete()
    {
        if (IsRemoving || !_parent.Profiles.Contains(this))
        {
            return;
        }

        var removal = RemoveTaskAsync();
        _parent.RemoveProfile(this);
        await removal;
    }

    [RelayCommand]
    private async Task RunNow()
    {
        var session = _editSession;
        _parent.Persist();
        await Task.Run(_parent.Settings.Flush);
        if (session != _editSession || IsRemoving || !_parent.Profiles.Contains(this))
        {
            return;
        }

        var exe = Environment.ProcessPath;

        if (string.IsNullOrEmpty(exe))
        {
            Message = Strings.Schedule_AppPathFailed;
            return;
        }

        if (_parent.Shell.Start(exe, AppInfo.SyncArgument, Id))
        {
            _parent.LogRunNow(DisplayName);
            Message = Strings.Schedule_Profile_StartedBackground;
        }
        else
        {
            Message = Strings.Schedule_Profile_StartFailed;
        }
    }
}
