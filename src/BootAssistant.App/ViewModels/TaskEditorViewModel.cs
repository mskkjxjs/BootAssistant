using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using BootAssistant.App.Services;
using BootAssistant.Core;
using BootAssistant.Core.Models;
using BootAssistant.Core.Services;
using BootAssistant.Scheduling;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentAvalonia.UI.Controls;

namespace BootAssistant.App.ViewModels;

public partial class EnvVarEntryViewModel : ViewModelBase
{
    private readonly Action _onChanged;

    public EnvVarEntryViewModel(string key, string value, Action<EnvVarEntryViewModel> onRemove, Action onChanged)
    {
        _key = key;
        _value = value;
        _onChanged = onChanged;
        RemoveCommand = new RelayCommand(() => onRemove(this));
    }

    [ObservableProperty]
    private string _key;

    [ObservableProperty]
    private string _value;

    public IRelayCommand RemoveCommand { get; }

    partial void OnKeyChanged(string value) => _onChanged();
    partial void OnValueChanged(string value) => _onChanged();
}

public partial class TagChoiceViewModel : ObservableObject
{
    private readonly Action _onChanged;

    public TagChoiceViewModel(TaskTag tag, bool isSelected, Action onChanged)
    {
        Id = tag.Id;
        Name = tag.Name;
        ColorHex = tag.ColorHex;
        _isSelected = isSelected;
        _onChanged = onChanged;
    }

    public string Id { get; }
    public string Name { get; }
    public string ColorHex { get; }

    [ObservableProperty]
    private bool _isSelected;

    partial void OnIsSelectedChanged(bool value) => _onChanged();
}

public sealed record ValidationIssueViewModel(
    FAInfoBarSeverity Severity,
    string Field,
    string Message);

public partial class TriggerItemEditorViewModel : ViewModelBase
{
    private readonly Action _onAnyChanged;

    public TriggerItemEditorViewModel(TriggerDefinition model, Action<TriggerItemEditorViewModel> onRemove, Action onAnyChanged)
    {
        _onAnyChanged = onAnyChanged;
        TriggerId = model.Id;
        KindKey = model.KindKey;
        _isEnabled = model.IsEnabled;
        _delaySeconds = model.DelaySeconds;
        _randomDelaySeconds = model.RandomDelaySeconds;
        _hasStartBoundary = model.StartBoundary is not null;
        _startDate = model.StartBoundary ?? DateTimeOffset.Now.Date;
        _hasEndBoundary = model.EndBoundary is not null;
        _endDate = model.EndBoundary ?? DateTimeOffset.Now.Date.AddMonths(1);

        switch (model)
        {
            case OneTimeTrigger once:
                _onceDate = once.RunAt.Date;
                _onceTime = once.RunAt.TimeOfDay;
                break;
            case IntervalTrigger interval:
                _intervalMinutes = interval.EveryMinutes;
                break;
            case DailyTrigger daily:
                _timeOfDay = daily.TimeOfDay.ToTimeSpan();
                _daysInterval = daily.DaysInterval;
                break;
            case WeeklyTrigger weekly:
                _timeOfDay = weekly.TimeOfDay.ToTimeSpan();
                _weeksInterval = weekly.WeeksInterval;
                _mon = weekly.DaysOfWeek.Contains(DayOfWeek.Monday);
                _tue = weekly.DaysOfWeek.Contains(DayOfWeek.Tuesday);
                _wed = weekly.DaysOfWeek.Contains(DayOfWeek.Wednesday);
                _thu = weekly.DaysOfWeek.Contains(DayOfWeek.Thursday);
                _fri = weekly.DaysOfWeek.Contains(DayOfWeek.Friday);
                _sat = weekly.DaysOfWeek.Contains(DayOfWeek.Saturday);
                _sun = weekly.DaysOfWeek.Contains(DayOfWeek.Sunday);
                break;
            case MonthlyTrigger monthly:
                _timeOfDay = monthly.TimeOfDay.ToTimeSpan();
                _monthlyDaysText = string.Join(", ", monthly.DaysOfMonth);
                _runOnLastDay = monthly.RunOnLastDay;
                break;
            case CronTrigger cron:
                _cronExpression = cron.Expression;
                _cronIncludeSeconds = cron.IncludeSeconds;
                break;
            case LogonTrigger logon:
                _currentUserOnly = logon.CurrentUserOnly;
                break;
            case SessionUnlockTrigger unlock:
                _currentUserOnly = unlock.CurrentUserOnly;
                break;
            case IdleTrigger idle:
                _idleMinutes = idle.IdleDurationMinutes;
                break;
            case NetworkConnectedTrigger net:
                _networkNameFilter = net.NetworkNameFilter ?? string.Empty;
                break;
        }

        RemoveCommand = new RelayCommand(() => onRemove(this));
        ApplyCronPresetCommand = new RelayCommand<string>(expr =>
        {
            if (!string.IsNullOrWhiteSpace(expr))
            {
                CronExpression = expr;
            }
        });

        UpdateComputedPreview();
    }

    public string TriggerId { get; }
    public string KindKey { get; }
    public IRelayCommand RemoveCommand { get; }
    public IRelayCommand<string> ApplyCronPresetCommand { get; }

    public bool IsOnce => KindKey == "once";
    public bool IsInterval => KindKey == "interval";
    public bool IsDaily => KindKey == "daily";
    public bool IsWeekly => KindKey == "weekly";
    public bool IsMonthly => KindKey == "monthly";
    public bool IsCron => KindKey == "cron";
    public bool IsLogon => KindKey == "logon";
    public bool IsBoot => KindKey == "boot";
    public bool IsUnlock => KindKey == "unlock";
    public bool IsIdle => KindKey == "idle";
    public bool IsNetwork => KindKey == "network";
    public bool HasTimeOfDay => IsDaily || IsWeekly || IsMonthly;
    public bool HasUserScopeOption => IsLogon || IsUnlock;

    [ObservableProperty] private bool _isEnabled = true;
    [ObservableProperty] private decimal _delaySeconds;
    [ObservableProperty] private decimal _randomDelaySeconds;
    [ObservableProperty] private bool _hasStartBoundary;
    [ObservableProperty] private DateTimeOffset? _startDate;
    [ObservableProperty] private bool _hasEndBoundary;
    [ObservableProperty] private DateTimeOffset? _endDate;

    [ObservableProperty] private DateTimeOffset? _onceDate = DateTimeOffset.Now.Date;
    [ObservableProperty] private TimeSpan _onceTime = new(12, 0, 0);
    [ObservableProperty] private decimal _intervalMinutes = 30;
    [ObservableProperty] private TimeSpan _timeOfDay = new(9, 0, 0);
    [ObservableProperty] private decimal _daysInterval = 1;
    [ObservableProperty] private decimal _weeksInterval = 1;
    [ObservableProperty] private bool _mon = true;
    [ObservableProperty] private bool _tue;
    [ObservableProperty] private bool _wed;
    [ObservableProperty] private bool _thu;
    [ObservableProperty] private bool _fri;
    [ObservableProperty] private bool _sat;
    [ObservableProperty] private bool _sun;
    [ObservableProperty] private string _monthlyDaysText = "1";
    [ObservableProperty] private bool _runOnLastDay;
    [ObservableProperty] private string _cronExpression = "0 9 * * 1-5";
    [ObservableProperty] private bool _cronIncludeSeconds;
    [ObservableProperty] private bool _currentUserOnly = true;
    [ObservableProperty] private decimal _idleMinutes = 10;
    [ObservableProperty] private string _networkNameFilter = string.Empty;

    [ObservableProperty] private string _summaryText = string.Empty;
    [ObservableProperty] private string _nextRunPreviewText = string.Empty;
    [ObservableProperty] private string _cronNext5Text = string.Empty;

    partial void OnIsEnabledChanged(bool value) => NotifyChanged();
    partial void OnDelaySecondsChanged(decimal value) => NotifyChanged();
    partial void OnRandomDelaySecondsChanged(decimal value) => NotifyChanged();
    partial void OnHasStartBoundaryChanged(bool value) => NotifyChanged();
    partial void OnStartDateChanged(DateTimeOffset? value) => NotifyChanged();
    partial void OnHasEndBoundaryChanged(bool value) => NotifyChanged();
    partial void OnEndDateChanged(DateTimeOffset? value) => NotifyChanged();
    partial void OnOnceDateChanged(DateTimeOffset? value) => NotifyChanged();
    partial void OnOnceTimeChanged(TimeSpan value) => NotifyChanged();
    partial void OnIntervalMinutesChanged(decimal value) => NotifyChanged();
    partial void OnTimeOfDayChanged(TimeSpan value) => NotifyChanged();
    partial void OnDaysIntervalChanged(decimal value) => NotifyChanged();
    partial void OnWeeksIntervalChanged(decimal value) => NotifyChanged();
    partial void OnMonChanged(bool value) => NotifyChanged();
    partial void OnTueChanged(bool value) => NotifyChanged();
    partial void OnWedChanged(bool value) => NotifyChanged();
    partial void OnThuChanged(bool value) => NotifyChanged();
    partial void OnFriChanged(bool value) => NotifyChanged();
    partial void OnSatChanged(bool value) => NotifyChanged();
    partial void OnSunChanged(bool value) => NotifyChanged();
    partial void OnMonthlyDaysTextChanged(string value) => NotifyChanged();
    partial void OnRunOnLastDayChanged(bool value) => NotifyChanged();
    partial void OnCronExpressionChanged(string value) => NotifyChanged();
    partial void OnCronIncludeSecondsChanged(bool value) => NotifyChanged();
    partial void OnCurrentUserOnlyChanged(bool value) => NotifyChanged();
    partial void OnIdleMinutesChanged(decimal value) => NotifyChanged();
    partial void OnNetworkNameFilterChanged(string value) => NotifyChanged();

    public TriggerDefinition ToModel()
    {
        TimeOnly tod = TimeOnly.FromTimeSpan(ClampTimeOfDay(TimeOfDay));
        TriggerDefinition built = KindKey switch
        {
            "once" => new OneTimeTrigger
            {
                RunAt = CombineDateAndTime(OnceDate ?? DateTimeOffset.Now, OnceTime),
            },
            "interval" => new IntervalTrigger
            {
                EveryMinutes = Math.Max(1, (int)IntervalMinutes),
            },
            "daily" => new DailyTrigger
            {
                TimeOfDay = tod,
                DaysInterval = Math.Max(1, (int)DaysInterval),
            },
            "weekly" => new WeeklyTrigger
            {
                TimeOfDay = tod,
                WeeksInterval = Math.Max(1, (int)WeeksInterval),
                DaysOfWeek = CollectWeekDays(),
            },
            "monthly" => new MonthlyTrigger
            {
                TimeOfDay = tod,
                DaysOfMonth = ParseMonthDays(MonthlyDaysText),
                RunOnLastDay = RunOnLastDay,
            },
            "cron" => new CronTrigger
            {
                Expression = CronExpression.Trim(),
                IncludeSeconds = CronIncludeSeconds,
            },
            "logon" => new LogonTrigger { CurrentUserOnly = CurrentUserOnly },
            "boot" => new BootTrigger(),
            "unlock" => new SessionUnlockTrigger { CurrentUserOnly = CurrentUserOnly },
            "idle" => new IdleTrigger { IdleDurationMinutes = Math.Max(1, (int)IdleMinutes) },
            "network" => new NetworkConnectedTrigger
            {
                NetworkNameFilter = string.IsNullOrWhiteSpace(NetworkNameFilter) ? null : NetworkNameFilter.Trim(),
            },
            _ => new LogonTrigger(),
        };

        built.Id = TriggerId;
        built.IsEnabled = IsEnabled;
        built.DelaySeconds = Math.Max(0, (int)DelaySeconds);
        built.RandomDelaySeconds = Math.Max(0, (int)RandomDelaySeconds);
        built.StartBoundary = HasStartBoundary && StartDate is { } s
            ? new DateTimeOffset(s.Year, s.Month, s.Day, 0, 0, 0, DateTimeOffset.Now.Offset)
            : null;
        built.EndBoundary = HasEndBoundary && EndDate is { } e
            ? new DateTimeOffset(e.Year, e.Month, e.Day, 23, 59, 59, DateTimeOffset.Now.Offset)
            : null;

        return built;
    }

    public void UpdateComputedPreview()
    {
        bool isEn = L.IsEnglish;
        TriggerDefinition model = ToModel();
        SummaryText = CronHelper.SummarizeTrigger(model, isEn);

        DateTimeOffset now = DateTimeOffset.Now;
        DateTimeOffset? next = CronHelper.ComputeNextTriggerTime(model, now);
        NextRunPreviewText = next is not null
            ? (isEn ? $"Next run: {next:yyyy-MM-dd HH:mm:ss}" : $"预计下次运行：{next:yyyy-MM-dd HH:mm:ss}")
            : (isEn ? "Fires when system event occurs" : "当对应系统事件发生时触发");

        if (IsCron)
        {
            IReadOnlyList<DateTimeOffset> next5 = CronHelper.GetNextOccurrences(CronExpression, CronIncludeSeconds, now, 5);
            CronNext5Text = next5.Count > 0
                ? (isEn ? "Upcoming 5 runs:\n" : "接下来 5 次运行时间预览：\n") +
                  string.Join("\n", next5.Select(static (t, idx) => $"  {idx + 1}. {t:yyyy-MM-dd HH:mm:ss}"))
                : CronHelper.DescribeCron(CronExpression, CronIncludeSeconds, isEn);
        }
    }

    private void NotifyChanged()
    {
        UpdateComputedPreview();
        _onAnyChanged();
    }

    private List<DayOfWeek> CollectWeekDays()
    {
        List<DayOfWeek> list = [];
        if (Mon) list.Add(DayOfWeek.Monday);
        if (Tue) list.Add(DayOfWeek.Tuesday);
        if (Wed) list.Add(DayOfWeek.Wednesday);
        if (Thu) list.Add(DayOfWeek.Thursday);
        if (Fri) list.Add(DayOfWeek.Friday);
        if (Sat) list.Add(DayOfWeek.Saturday);
        if (Sun) list.Add(DayOfWeek.Sunday);
        return list;
    }

    private static List<int> ParseMonthDays(string text)
    {
        List<int> days = [];
        if (string.IsNullOrWhiteSpace(text))
        {
            return days;
        }

        foreach (string part in text.Split([',', '，', ' ', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (int.TryParse(part.Trim(), out int d))
            {
                days.Add(d);
            }
        }

        return days;
    }

    private static TimeSpan ClampTimeOfDay(TimeSpan ts)
    {
        if (ts < TimeSpan.Zero) return TimeSpan.Zero;
        if (ts >= TimeSpan.FromHours(24)) return new TimeSpan(23, 59, 59);
        return ts;
    }

    private static DateTimeOffset CombineDateAndTime(DateTimeOffset date, TimeSpan time)
    {
        TimeSpan clamped = ClampTimeOfDay(time);
        return new DateTimeOffset(date.Year, date.Month, date.Day,
            clamped.Hours, clamped.Minutes, clamped.Seconds, DateTimeOffset.Now.Offset);
    }
}

public partial class TaskEditorViewModel : ViewModelBase
{
    private readonly AppStateService _state;
    private readonly Action _onSavedCallback;
    private string _editingTaskId = string.Empty;
    private DateTimeOffset _createdAt = DateTimeOffset.Now;
    private bool _loading;

    public TaskEditorViewModel(AppStateService state, Action onSavedCallback)
    {
        _state = state;
        _onSavedCallback = onSavedCallback;
        Localizer.Instance.LanguageChanged += RebuildOptionLists;
        RebuildOptionLists();
    }

    public ObservableCollection<FilterChoice<ScriptType>> ScriptTypeChoices { get; } = [];
    public ObservableCollection<FilterChoice<PowerShellEdition>> PsEditionChoices { get; } = [];
    public ObservableCollection<FilterChoice<TaskWindowStyle>> WindowStyleChoices { get; } = [];
    public ObservableCollection<FilterChoice<MultiInstancePolicy>> MultiInstanceChoices { get; } = [];
    public ObservableCollection<FilterChoice<string>> TriggerKindChoices { get; } = [];
    public ObservableCollection<FilterChoice<string?>> GroupChoices { get; } = [];
    public ObservableCollection<TagChoiceViewModel> TagChoices { get; } = [];

    public ObservableCollection<EnvVarEntryViewModel> EnvironmentEntries { get; } = [];
    public ObservableCollection<TriggerItemEditorViewModel> Triggers { get; } = [];
    public ObservableCollection<ValidationIssueViewModel> ValidationIssues { get; } = [];

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private bool _isNewTask;
    [ObservableProperty] private string _editorHeader = string.Empty;
    [ObservableProperty] private int _selectedTabIndex;
    [ObservableProperty] private bool _isDirty;
    [ObservableProperty] private bool _showDiscardConfirm;

    // General
    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _description = string.Empty;
    [ObservableProperty] private string _scriptPath = string.Empty;
    [ObservableProperty] private decimal _delaySeconds;
    [ObservableProperty] private bool _copyIntoManagedScripts;
    [ObservableProperty] private FilterChoice<ScriptType>? _selectedScriptType;
    [ObservableProperty] private FilterChoice<PowerShellEdition>? _selectedPsEdition;
    [ObservableProperty] private string _interpreterOverride = string.Empty;
    [ObservableProperty] private string _arguments = string.Empty;
    [ObservableProperty] private string _workingDirectory = string.Empty;

    // Triggers
    [ObservableProperty] private FilterChoice<string>? _selectedTriggerKindToAdd;

    // Options
    [ObservableProperty] private bool _isTaskEnabled = true;
    [ObservableProperty] private FilterChoice<TaskWindowStyle>? _selectedWindowStyle;
    [ObservableProperty] private bool _captureOutput = true;
    [ObservableProperty] private decimal _timeoutSeconds;
    [ObservableProperty] private FilterChoice<MultiInstancePolicy>? _selectedMultiInstance;
    [ObservableProperty] private bool _onlyOnAcPower;
    [ObservableProperty] private bool _stopOnBattery;
    [ObservableProperty] private bool _startWhenAvailable = true;
    [ObservableProperty] private bool _runWithHighestPrivileges;

    // Organize
    [ObservableProperty] private FilterChoice<string?>? _selectedGroup;
    [ObservableProperty] private string _quickNewGroupName = string.Empty;
    [ObservableProperty] private string _quickNewTagName = string.Empty;
    [ObservableProperty] private string _quickNewTagColor = "#3B82F6";

    [ObservableProperty] private bool _hasBlockingErrors;

    partial void OnNameChanged(string value) => MarkDirtyAndValidate();
    partial void OnDescriptionChanged(string value) => MarkDirtyAndValidate();
    partial void OnScriptPathChanged(string value) => MarkDirtyAndValidate();
    partial void OnDelaySecondsChanged(decimal value) => MarkDirtyAndValidate();
    partial void OnSelectedScriptTypeChanged(FilterChoice<ScriptType>? value) => MarkDirtyAndValidate();
    partial void OnSelectedPsEditionChanged(FilterChoice<PowerShellEdition>? value) => MarkDirtyAndValidate();
    partial void OnInterpreterOverrideChanged(string value) => MarkDirtyAndValidate();
    partial void OnArgumentsChanged(string value) => MarkDirtyAndValidate();
    partial void OnWorkingDirectoryChanged(string value) => MarkDirtyAndValidate();
    partial void OnIsTaskEnabledChanged(bool value) => MarkDirtyAndValidate();
    partial void OnSelectedWindowStyleChanged(FilterChoice<TaskWindowStyle>? value) => MarkDirtyAndValidate();
    partial void OnCaptureOutputChanged(bool value) => MarkDirtyAndValidate();
    partial void OnTimeoutSecondsChanged(decimal value) => MarkDirtyAndValidate();
    partial void OnSelectedMultiInstanceChanged(FilterChoice<MultiInstancePolicy>? value) => MarkDirtyAndValidate();
    partial void OnOnlyOnAcPowerChanged(bool value) => MarkDirtyAndValidate();
    partial void OnStopOnBatteryChanged(bool value) => MarkDirtyAndValidate();
    partial void OnStartWhenAvailableChanged(bool value) => MarkDirtyAndValidate();
    partial void OnRunWithHighestPrivilegesChanged(bool value) => MarkDirtyAndValidate();
    partial void OnSelectedGroupChanged(FilterChoice<string?>? value) => MarkDirtyAndValidate();

    public void OpenForTask(TaskDefinition source, bool isNew)
    {
        _loading = true;
        ShowDiscardConfirm = false;
        SelectedTabIndex = 0;
        IsNewTask = isNew;
        EditorHeader = isNew ? L["Editor_NewTitle"] : L["Editor_EditTitle"];

        _editingTaskId = isNew && string.IsNullOrWhiteSpace(source.Id) ? TaskDefinition.NewTaskId() : source.Id;
        _createdAt = source.CreatedAt;

        RebuildOptionLists();
        RebuildGroupAndTagChoices(source.GroupId, source.TagIds);

        Name = source.Name;
        Description = source.Description;
        ScriptPath = source.ScriptPath;
        DelaySeconds = source.DelaySeconds;
        CopyIntoManagedScripts = isNew && !string.IsNullOrWhiteSpace(source.ScriptPath) && !_state.Paths.IsInsideBaseDirectory(source.ScriptPath);

        SelectedScriptType = ScriptTypeChoices.FirstOrDefault(x => x.Value == source.ScriptType) ?? ScriptTypeChoices[0];
        SelectedPsEdition = PsEditionChoices.FirstOrDefault(x => x.Value == source.PowerShellEdition) ?? PsEditionChoices[0];
        InterpreterOverride = source.InterpreterOverride ?? string.Empty;
        Arguments = source.Arguments;
        WorkingDirectory = source.WorkingDirectory ?? string.Empty;

        EnvironmentEntries.Clear();
        foreach ((string k, string v) in source.EnvironmentVariables)
        {
            EnvironmentEntries.Add(new EnvVarEntryViewModel(k, v, RemoveEnvVar, MarkDirtyAndValidate));
        }

        Triggers.Clear();
        foreach (TriggerDefinition t in source.Triggers)
        {
            Triggers.Add(new TriggerItemEditorViewModel(t, RemoveTrigger, MarkDirtyAndValidate));
        }

        if (isNew && Triggers.Count == 0)
        {
            Triggers.Add(new TriggerItemEditorViewModel(new LogonTrigger(), RemoveTrigger, MarkDirtyAndValidate));
        }

        IsTaskEnabled = source.IsEnabled;
        SelectedWindowStyle = WindowStyleChoices.FirstOrDefault(x => x.Value == source.Options.WindowStyle) ?? WindowStyleChoices[0];
        CaptureOutput = source.Options.CaptureOutput;
        TimeoutSeconds = source.Options.TimeoutSeconds;
        SelectedMultiInstance = MultiInstanceChoices.FirstOrDefault(x => x.Value == source.Options.MultiInstancePolicy) ?? MultiInstanceChoices[0];
        OnlyOnAcPower = source.Options.OnlyOnAcPower;
        StopOnBattery = source.Options.StopOnBattery;
        StartWhenAvailable = source.Options.StartWhenAvailable;
        RunWithHighestPrivileges = source.Options.RunWithHighestPrivileges;

        _loading = false;
        IsDirty = false;
        RunValidation();
        IsOpen = true;
    }

    [RelayCommand]
    private async Task BrowseScriptFileAsync()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } win })
        {
            return;
        }

        IReadOnlyList<IStorageFile> picked = await win.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = L["Editor_ScriptPath"],
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Scripts & Executables")
                {
                    Patterns = ["*.ps1", "*.bat", "*.cmd", "*.py", "*.pyw", "*.js", "*.vbs", "*.exe"],
                },
                FilePickerFileTypes.All,
            ],
        });

        if (picked.Count > 0 && picked[0].TryGetLocalPath() is { } localPath)
        {
            ApplyPickedScriptFile(localPath);
        }
    }

    public void ApplyPickedScriptFile(string fullPath)
    {
        ScriptPath = _state.Paths.ToPortablePath(fullPath);
        if (string.IsNullOrWhiteSpace(Name))
        {
            Name = Path.GetFileNameWithoutExtension(fullPath);
        }

        if (string.IsNullOrWhiteSpace(Description))
        {
            Description = ScriptMetadataScanner.ExtractDescription(fullPath);
        }

        if (InterpreterResolver.IsPeGuiSubsystem(fullPath))
        {
            SelectedWindowStyle = WindowStyleChoices.FirstOrDefault(x => x.Value == TaskWindowStyle.Normal) ?? SelectedWindowStyle;
        }
        else if (Ps1DelaySynchronizer.TryReadEmbeddedDelaySeconds(fullPath) is { } embeddedDelay)
        {
            DelaySeconds = embeddedDelay;
        }

        CopyIntoManagedScripts = !_state.Paths.IsInsideBaseDirectory(fullPath);
    }

    [RelayCommand]
    private void AddEnvVar()
    {
        EnvironmentEntries.Add(new EnvVarEntryViewModel(string.Empty, string.Empty, RemoveEnvVar, MarkDirtyAndValidate));
        MarkDirtyAndValidate();
    }

    [RelayCommand]
    private void AddTrigger()
    {
        string kind = SelectedTriggerKindToAdd?.Value ?? "logon";
        TriggerDefinition newTrigger = kind switch
        {
            "once" => new OneTimeTrigger(),
            "interval" => new IntervalTrigger(),
            "daily" => new DailyTrigger(),
            "weekly" => new WeeklyTrigger(),
            "monthly" => new MonthlyTrigger(),
            "cron" => new CronTrigger(),
            "boot" => new BootTrigger(),
            "unlock" => new SessionUnlockTrigger(),
            "idle" => new IdleTrigger(),
            "network" => new NetworkConnectedTrigger(),
            _ => new LogonTrigger(),
        };

        Triggers.Add(new TriggerItemEditorViewModel(newTrigger, RemoveTrigger, MarkDirtyAndValidate));
        MarkDirtyAndValidate();
    }

    [RelayCommand]
    private void QuickCreateGroup()
    {
        string gName = QuickNewGroupName.Trim();
        if (string.IsNullOrWhiteSpace(gName))
        {
            return;
        }

        TaskGroup group = new()
        {
            Name = gName,
            SortOrder = _state.Config.Groups.Count,
        };
        _state.Config.Groups.Add(group);
        _state.SaveConfig();

        QuickNewGroupName = string.Empty;
        FilterChoice<string?> choice = new(group.Id, group.Name);
        GroupChoices.Add(choice);
        SelectedGroup = choice;
    }

    [RelayCommand]
    private void QuickCreateTag()
    {
        string tName = QuickNewTagName.Trim();
        if (string.IsNullOrWhiteSpace(tName))
        {
            return;
        }

        TaskTag tag = new()
        {
            Name = tName,
            ColorHex = string.IsNullOrWhiteSpace(QuickNewTagColor) ? "#3B82F6" : QuickNewTagColor.Trim(),
        };
        _state.Config.Tags.Add(tag);
        _state.SaveConfig();

        QuickNewTagName = string.Empty;
        TagChoices.Add(new TagChoiceViewModel(tag, isSelected: true, MarkDirtyAndValidate));
        MarkDirtyAndValidate();
    }

    [RelayCommand]
    private void Save()
    {
        TaskDefinition candidate = BuildTaskModel();

        // Optional import/copy into data\scripts
        if (CopyIntoManagedScripts)
        {
            string sourceFull = _state.Paths.ResolvePath(candidate.ScriptPath);
            if (File.Exists(sourceFull) && !_state.Paths.IsInsideBaseDirectory(sourceFull))
            {
                _state.Paths.EnsureDirectories();
                string fileName = Path.GetFileName(sourceFull);
                string destFull = Path.Combine(_state.Paths.ScriptsDirectory, fileName);
                if (!string.Equals(sourceFull, destFull, StringComparison.OrdinalIgnoreCase))
                {
                    if (File.Exists(destFull))
                    {
                        string stem = Path.GetFileNameWithoutExtension(fileName);
                        string ext = Path.GetExtension(fileName);
                        destFull = Path.Combine(_state.Paths.ScriptsDirectory, $"{stem}_{candidate.ShortId}{ext}");
                    }

                    File.Copy(sourceFull, destFull, overwrite: true);
                }

                candidate.ScriptPath = _state.Paths.ToPortablePath(destFull, forceRelative: true);
                ScriptPath = candidate.ScriptPath;
                CopyIntoManagedScripts = false;
            }
        }

        // Write/update/remove Start-Sleep -Seconds N directly inside managed .ps1 scripts
        Ps1DelaySynchronizer.TrySyncPs1File(_state.Paths, candidate.ScriptPath, candidate.DelaySeconds);

        IReadOnlyList<ValidationIssue> issues = _state.TaskValidator.Validate(candidate, _state.Config.Settings, L.IsEnglish);
        PopulateValidationIssues(issues);

        if (issues.Any(static i => i.Severity == ValidationSeverity.Error))
        {
            _state.Toast.Warn(L.Bi("存在未解决的配置错误，请修正后再保存。", "Please fix validation errors before saving."));
            return;
        }

        // Persist to config.json first so elevated Runner helper (if needed) reads the updated task definition
        int existingIdx = _state.Config.Tasks.FindIndex(t => string.Equals(t.Id, candidate.Id, StringComparison.OrdinalIgnoreCase));
        if (existingIdx >= 0)
        {
            _state.Config.Tasks[existingIdx] = candidate;
        }
        else
        {
            _state.Config.Tasks.Add(candidate);
        }

        _state.SaveConfig();

        try
        {
            _state.SyncService.SyncSingleTask(_state.Config, candidate, allowElevationPrompt: true);
            _state.Toast.Success(L.Bi(
                $"任务「{candidate.Name}」已保存并同步至 Windows 计划任务。",
                $"Task '{candidate.Name}' saved and synced to Windows Task Scheduler."));
        }
        catch (Exception ex)
        {
            _state.Toast.Error(SchedulerErrorMapper.FormatFriendlyMessage(ex, L.IsEnglish));
        }

        IsDirty = false;
        IsOpen = false;
        _onSavedCallback();
        _state.NotifyStateChanged();
    }

    [RelayCommand]
    public void RequestClose()
    {
        if (IsDirty)
        {
            ShowDiscardConfirm = true;
            return;
        }

        IsOpen = false;
    }

    [RelayCommand]
    private void ConfirmDiscard()
    {
        ShowDiscardConfirm = false;
        IsDirty = false;
        IsOpen = false;
    }

    [RelayCommand]
    private void CancelDiscard() => ShowDiscardConfirm = false;

    private void RemoveEnvVar(EnvVarEntryViewModel entry)
    {
        EnvironmentEntries.Remove(entry);
        MarkDirtyAndValidate();
    }

    private void RemoveTrigger(TriggerItemEditorViewModel trigger)
    {
        Triggers.Remove(trigger);
        MarkDirtyAndValidate();
    }

    private void MarkDirtyAndValidate()
    {
        if (_loading)
        {
            return;
        }

        IsDirty = true;
        RunValidation();
    }

    private void RunValidation()
    {
        TaskDefinition draft = BuildTaskModel();
        IReadOnlyList<ValidationIssue> issues = _state.TaskValidator.Validate(draft, _state.Config.Settings, L.IsEnglish);
        PopulateValidationIssues(issues);
    }

    private void PopulateValidationIssues(IReadOnlyList<ValidationIssue> issues)
    {
        ValidationIssues.Clear();
        bool hasErrors = false;
        foreach (ValidationIssue issue in issues)
        {
            FAInfoBarSeverity sev = issue.Severity switch
            {
                ValidationSeverity.Error => FAInfoBarSeverity.Error,
                ValidationSeverity.Warning => FAInfoBarSeverity.Warning,
                _ => FAInfoBarSeverity.Informational,
            };

            if (issue.Severity == ValidationSeverity.Error)
            {
                hasErrors = true;
            }

            ValidationIssues.Add(new ValidationIssueViewModel(sev, issue.Field, issue.Message));
        }

        HasBlockingErrors = hasErrors;
    }

    private TaskDefinition BuildTaskModel()
    {
        Dictionary<string, string> env = new(StringComparer.OrdinalIgnoreCase);
        foreach (EnvVarEntryViewModel item in EnvironmentEntries)
        {
            if (!string.IsNullOrWhiteSpace(item.Key))
            {
                env[item.Key.Trim()] = item.Value;
            }
        }

        return new TaskDefinition
        {
            Id = string.IsNullOrWhiteSpace(_editingTaskId) ? TaskDefinition.NewTaskId() : _editingTaskId,
            Name = Name.Trim(),
            Description = Description.Trim(),
            IsEnabled = IsTaskEnabled,
            GroupId = SelectedGroup?.Value,
            TagIds = TagChoices.Where(static t => t.IsSelected).Select(static t => t.Id).ToList(),
            CreatedAt = _createdAt,
            UpdatedAt = DateTimeOffset.Now,
            ScriptPath = ScriptPath.Trim(),
            DelaySeconds = Math.Max(0, (int)DelaySeconds),
            ScriptType = SelectedScriptType?.Value ?? ScriptType.Auto,
            PowerShellEdition = SelectedPsEdition?.Value ?? PowerShellEdition.Default,
            InterpreterOverride = string.IsNullOrWhiteSpace(InterpreterOverride) ? null : InterpreterOverride.Trim(),
            Arguments = Arguments.Trim(),
            WorkingDirectory = string.IsNullOrWhiteSpace(WorkingDirectory) ? null : WorkingDirectory.Trim(),
            EnvironmentVariables = env,
            Options = new TaskExecutionOptions
            {
                WindowStyle = SelectedWindowStyle?.Value ?? TaskWindowStyle.Hidden,
                CaptureOutput = CaptureOutput,
                TimeoutSeconds = Math.Max(0, (int)TimeoutSeconds),
                MultiInstancePolicy = SelectedMultiInstance?.Value ?? MultiInstancePolicy.IgnoreNew,
                OnlyOnAcPower = OnlyOnAcPower,
                StopOnBattery = StopOnBattery,
                StartWhenAvailable = StartWhenAvailable,
                RunWithHighestPrivileges = RunWithHighestPrivileges,
            },
            Triggers = Triggers.Select(static t => t.ToModel()).ToList(),
        };
    }

    private void RebuildGroupAndTagChoices(string? selectedGroupId, IReadOnlyCollection<string> selectedTagIds)
    {
        GroupChoices.Clear();
        GroupChoices.Add(new FilterChoice<string?>(null, L["Tasks_Ungrouped"]));
        foreach (TaskGroup g in _state.Config.Groups.OrderBy(static g => g.SortOrder))
        {
            GroupChoices.Add(new FilterChoice<string?>(g.Id, g.Name));
        }
        SelectedGroup = GroupChoices.FirstOrDefault(g => g.Value == selectedGroupId) ?? GroupChoices[0];

        TagChoices.Clear();
        foreach (TaskTag tag in _state.Config.Tags)
        {
            TagChoices.Add(new TagChoiceViewModel(tag, selectedTagIds.Contains(tag.Id), MarkDirtyAndValidate));
        }
    }

    private void RebuildOptionLists()
    {
        bool isEn = L.IsEnglish;
        ScriptType prevType = SelectedScriptType?.Value ?? ScriptType.Auto;
        PowerShellEdition prevPs = SelectedPsEdition?.Value ?? PowerShellEdition.Default;
        TaskWindowStyle prevWs = SelectedWindowStyle?.Value ?? TaskWindowStyle.Hidden;
        MultiInstancePolicy prevMulti = SelectedMultiInstance?.Value ?? MultiInstancePolicy.IgnoreNew;
        string prevTrig = SelectedTriggerKindToAdd?.Value ?? "logon";

        ScriptTypeChoices.Clear();
        ScriptTypeChoices.Add(new(ScriptType.Auto, isEn ? "Auto Detect" : "自动识别"));
        ScriptTypeChoices.Add(new(ScriptType.PowerShell, "PowerShell (.ps1)"));
        ScriptTypeChoices.Add(new(ScriptType.Batch, "Batch (.bat / .cmd)"));
        ScriptTypeChoices.Add(new(ScriptType.Python, "Python (.py / .pyw)"));
        ScriptTypeChoices.Add(new(ScriptType.JavaScript, "JavaScript (.js)"));
        ScriptTypeChoices.Add(new(ScriptType.VBScript, "VBScript (.vbs)"));
        ScriptTypeChoices.Add(new(ScriptType.Executable, isEn ? "Executable (.exe)" : "可执行程序 (.exe)"));
        ScriptTypeChoices.Add(new(ScriptType.Custom, isEn ? "Custom Interpreter" : "自定义解释器"));
        SelectedScriptType = ScriptTypeChoices.FirstOrDefault(x => x.Value == prevType) ?? ScriptTypeChoices[0];

        PsEditionChoices.Clear();
        PsEditionChoices.Add(new(PowerShellEdition.Default, isEn ? "Follow Global Default" : "跟随全局默认"));
        PsEditionChoices.Add(new(PowerShellEdition.WindowsPowerShell51, "Windows PowerShell 5.1 (powershell.exe)"));
        PsEditionChoices.Add(new(PowerShellEdition.PowerShell7, "PowerShell 7+ (pwsh.exe)"));
        SelectedPsEdition = PsEditionChoices.FirstOrDefault(x => x.Value == prevPs) ?? PsEditionChoices[0];

        WindowStyleChoices.Clear();
        WindowStyleChoices.Add(new(TaskWindowStyle.Hidden, L["WinStyle_Hidden"]));
        WindowStyleChoices.Add(new(TaskWindowStyle.Minimized, L["WinStyle_Minimized"]));
        WindowStyleChoices.Add(new(TaskWindowStyle.Normal, L["WinStyle_Normal"]));
        WindowStyleChoices.Add(new(TaskWindowStyle.Maximized, L["WinStyle_Maximized"]));
        SelectedWindowStyle = WindowStyleChoices.FirstOrDefault(x => x.Value == prevWs) ?? WindowStyleChoices[0];

        MultiInstanceChoices.Clear();
        MultiInstanceChoices.Add(new(MultiInstancePolicy.IgnoreNew, isEn ? "Ignore New Instance" : "忽略新实例（防重入）"));
        MultiInstanceChoices.Add(new(MultiInstancePolicy.Queue, isEn ? "Queue Sequentially" : "排队依次运行"));
        MultiInstanceChoices.Add(new(MultiInstancePolicy.Parallel, isEn ? "Run in Parallel" : "并行同时运行"));
        MultiInstanceChoices.Add(new(MultiInstancePolicy.StopExisting, isEn ? "Terminate Existing & Run New" : "终止旧实例并运行新实例"));
        SelectedMultiInstance = MultiInstanceChoices.FirstOrDefault(x => x.Value == prevMulti) ?? MultiInstanceChoices[0];

        TriggerKindChoices.Clear();
        TriggerKindChoices.Add(new("logon", isEn ? "At User Logon" : "用户登录时"));
        TriggerKindChoices.Add(new("interval", isEn ? "Repeat Every N Minutes/Hours" : "每隔 N 分钟/小时重复"));
        TriggerKindChoices.Add(new("daily", isEn ? "Daily" : "每日定时"));
        TriggerKindChoices.Add(new("weekly", isEn ? "Weekly" : "每周指定星期"));
        TriggerKindChoices.Add(new("monthly", isEn ? "Monthly" : "每月指定日期"));
        TriggerKindChoices.Add(new("cron", isEn ? "Cron Expression" : "Cron 表达式"));
        TriggerKindChoices.Add(new("once", isEn ? "One Time" : "一次性（指定时间）"));
        TriggerKindChoices.Add(new("network", isEn ? "On Network Connected" : "网络连接成功时"));
        TriggerKindChoices.Add(new("idle", isEn ? "When Computer Is Idle" : "计算机空闲时"));
        TriggerKindChoices.Add(new("unlock", isEn ? "On Workstation Unlock (UAC)" : "工作站解锁时（需 UAC）"));
        TriggerKindChoices.Add(new("boot", isEn ? "At System Startup / Boot (UAC)" : "系统开机启动时（需 UAC）"));
        SelectedTriggerKindToAdd = TriggerKindChoices.FirstOrDefault(x => x.Value == prevTrig) ?? TriggerKindChoices[0];

        foreach (TriggerItemEditorViewModel t in Triggers)
        {
            t.UpdateComputedPreview();
        }
    }
}
