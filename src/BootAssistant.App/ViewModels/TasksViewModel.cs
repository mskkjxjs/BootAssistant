using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.Json;
using BootAssistant.App.Services;
using BootAssistant.Core.Models;
using BootAssistant.Core.Services;
using BootAssistant.Scheduling;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BootAssistant.App.ViewModels;

public partial class TaskRowViewModel : ViewModelBase
{
    private readonly Action<TaskRowViewModel, bool> _onToggleEnabled;
    private readonly Action _onSelectionChanged;
    private bool _suppressEvents;

    public TaskRowViewModel(
        TaskDefinition model,
        string groupName,
        IReadOnlyList<TaskTag> tags,
        string typeBadge,
        string typeColor,
        string windowStyleBadge,
        string delayBadge,
        bool hasDelay,
        string triggerSummary,
        string nextRunText,
        string lastResultText,
        string lastStatusColor,
        bool isRunningNow,
        Action<TaskRowViewModel, bool> onToggleEnabled,
        Action onSelectionChanged,
        IRelayCommand runNowCommand,
        IRelayCommand editCommand,
        IRelayCommand duplicateCommand,
        IRelayCommand saveAsTemplateCommand,
        IRelayCommand openLocationCommand,
        IRelayCommand openExternalEditorCommand,
        IRelayCommand viewHistoryCommand,
        IRelayCommand deleteCommand,
        IRelayCommand<string> setWindowStyleCommand)
    {
        Model = model;
        GroupName = groupName;
        Tags = tags;
        TypeBadge = typeBadge;
        TypeColor = typeColor;
        WindowStyleBadge = windowStyleBadge;
        DelayBadge = delayBadge;
        HasDelay = hasDelay;
        TriggerSummary = triggerSummary;
        NextRunText = nextRunText;
        LastResultText = lastResultText;
        LastStatusColor = lastStatusColor;
        IsRunningNow = isRunningNow;
        _onToggleEnabled = onToggleEnabled;
        _onSelectionChanged = onSelectionChanged;

        _suppressEvents = true;
        _isEnabled = model.IsEnabled;
        _suppressEvents = false;

        RunNowCommand = runNowCommand;
        EditCommand = editCommand;
        DuplicateCommand = duplicateCommand;
        SaveAsTemplateCommand = saveAsTemplateCommand;
        OpenLocationCommand = openLocationCommand;
        OpenExternalEditorCommand = openExternalEditorCommand;
        ViewHistoryCommand = viewHistoryCommand;
        DeleteCommand = deleteCommand;
        SetWindowStyleCommand = setWindowStyleCommand;
    }

    public TaskDefinition Model { get; }
    public string Id => Model.Id;
    public string Name => Model.Name;
    public string Description => Model.Description;
    public string ScriptPath => Model.ScriptPath;
    public bool RequiresElevation => Model.RequiresElevation;
    public string GroupName { get; }
    public IReadOnlyList<TaskTag> Tags { get; }
    public string TypeBadge { get; }
    public string TypeColor { get; }
    public string WindowStyleBadge { get; }
    public string DelayBadge { get; }
    public bool HasDelay { get; }
    public string TriggerSummary { get; }
    public string NextRunText { get; }
    public string LastResultText { get; }
    public string LastStatusColor { get; }
    public bool IsRunningNow { get; }

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isEnabled;

    public IRelayCommand RunNowCommand { get; }
    public IRelayCommand EditCommand { get; }
    public IRelayCommand DuplicateCommand { get; }
    public IRelayCommand SaveAsTemplateCommand { get; }
    public IRelayCommand OpenLocationCommand { get; }
    public IRelayCommand OpenExternalEditorCommand { get; }
    public IRelayCommand ViewHistoryCommand { get; }
    public IRelayCommand DeleteCommand { get; }
    public IRelayCommand<string> SetWindowStyleCommand { get; }

    partial void OnIsSelectedChanged(bool value)
    {
        if (!_suppressEvents)
        {
            _onSelectionChanged();
        }
    }

    partial void OnIsEnabledChanged(bool value)
    {
        if (!_suppressEvents)
        {
            _onToggleEnabled(this, value);
        }
    }

    public void SetEnabledSilently(bool value)
    {
        _suppressEvents = true;
        IsEnabled = value;
        _suppressEvents = false;
    }
}

public partial class TaskGroupSectionViewModel : ObservableObject
{
    private readonly TaskGroup? _backingGroup;
    private readonly Action _onPersistCollapse;

    public TaskGroupSectionViewModel(TaskGroup? backingGroup, string title, IReadOnlyList<TaskRowViewModel> items, Action onPersistCollapse)
    {
        _backingGroup = backingGroup;
        Title = title;
        Items = items;
        _isCollapsed = backingGroup?.IsCollapsed ?? false;
        _onPersistCollapse = onPersistCollapse;
    }

    public string? GroupId => _backingGroup?.Id;
    public string Title { get; }
    public IReadOnlyList<TaskRowViewModel> Items { get; }
    public int Count => Items.Count;

    [ObservableProperty]
    private bool _isCollapsed;

    partial void OnIsCollapsedChanged(bool value)
    {
        if (_backingGroup is not null)
        {
            _backingGroup.IsCollapsed = value;
            _onPersistCollapse();
        }
    }
}

public partial class EditableGroupItemViewModel : ObservableObject
{
    public EditableGroupItemViewModel(TaskGroup model, Action<EditableGroupItemViewModel> onDelete)
    {
        Model = model;
        _name = model.Name;
        DeleteCommand = new RelayCommand(() => onDelete(this));
    }

    public TaskGroup Model { get; }

    [ObservableProperty]
    private string _name;

    public IRelayCommand DeleteCommand { get; }

    partial void OnNameChanged(string value) => Model.Name = value.Trim();
}

public partial class EditableTagItemViewModel : ObservableObject
{
    public EditableTagItemViewModel(TaskTag model, Action<EditableTagItemViewModel> onDelete)
    {
        Model = model;
        _name = model.Name;
        _colorHex = model.ColorHex;
        DeleteCommand = new RelayCommand(() => onDelete(this));
    }

    public TaskTag Model { get; }

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    private string _colorHex;

    public IRelayCommand DeleteCommand { get; }

    partial void OnNameChanged(string value) => Model.Name = value.Trim();
    partial void OnColorHexChanged(string value) => Model.ColorHex = value.Trim();
}

public partial class TasksViewModel : ViewModelBase
{
    private readonly AppStateService _state;
    private bool _suppressFilterReload;
    private TaskDefinition? _templateSourceTask;

    public TasksViewModel(AppStateService state)
    {
        _state = state;
        Editor = new TaskEditorViewModel(state, RefreshTasks);

        _state.StateChanged += OnStateChanged;
        _state.OpenEditorRequested += (task, isNew) => Editor.OpenForTask(task, isNew);
        Localizer.Instance.LanguageChanged += RebuildFiltersAndRefresh;

        RebuildFiltersAndRefresh();
    }

    public TaskEditorViewModel Editor { get; }

    public ObservableCollection<FilterChoice<string?>> GroupFilters { get; } = [];
    public ObservableCollection<FilterChoice<string?>> TagFilters { get; } = [];
    public ObservableCollection<FilterChoice<string>> StatusFilters { get; } = [];
    public ObservableCollection<FilterChoice<ScriptType?>> TypeFilters { get; } = [];

    public ObservableCollection<FilterChoice<string?>> BatchTargetGroups { get; } = [];
    public ObservableCollection<TaskTag> BatchTargetTags { get; } = [];

    public ObservableCollection<TaskRowViewModel> FilteredTasks { get; } = [];
    public ObservableCollection<TaskGroupSectionViewModel> GroupedSections { get; } = [];

    public ObservableCollection<EditableGroupItemViewModel> OrganizerGroups { get; } = [];
    public ObservableCollection<EditableTagItemViewModel> OrganizerTags { get; } = [];

    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private FilterChoice<string?>? _selectedGroupFilter;
    [ObservableProperty] private FilterChoice<string?>? _selectedTagFilter;
    [ObservableProperty] private FilterChoice<string>? _selectedStatusFilter;
    [ObservableProperty] private FilterChoice<ScriptType?>? _selectedTypeFilter;

    [ObservableProperty] private bool _isCardView;
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private int _selectedCount;
    [ObservableProperty] private bool _hasSelection;
    [ObservableProperty] private string _batchSelectionText = string.Empty;
    [ObservableProperty] private FilterChoice<string?>? _selectedBatchGroup;
    [ObservableProperty] private TaskTag? _selectedBatchTag;

    // Group & Tag Organizer Drawer
    [ObservableProperty] private bool _isOrganizerOpen;
    [ObservableProperty] private string _newOrganizerGroupName = string.Empty;
    [ObservableProperty] private string _newOrganizerTagName = string.Empty;
    [ObservableProperty] private string _newOrganizerTagColor = "#10B981";

    // Save As Template Dialog
    [ObservableProperty] private bool _isSaveTemplateOpen;
    [ObservableProperty] private string _saveTemplateName = string.Empty;
    [ObservableProperty] private string _saveTemplateCategory = string.Empty;
    [ObservableProperty] private string _saveTemplateDescription = string.Empty;

    partial void OnSearchTextChanged(string value) { if (!_suppressFilterReload) RefreshTasks(); }
    partial void OnSelectedGroupFilterChanged(FilterChoice<string?>? value) { if (!_suppressFilterReload) RefreshTasks(); }
    partial void OnSelectedTagFilterChanged(FilterChoice<string?>? value) { if (!_suppressFilterReload) RefreshTasks(); }
    partial void OnSelectedStatusFilterChanged(FilterChoice<string>? value) { if (!_suppressFilterReload) RefreshTasks(); }
    partial void OnSelectedTypeFilterChanged(FilterChoice<ScriptType?>? value) { if (!_suppressFilterReload) RefreshTasks(); }

    [RelayCommand]
    private void ToggleViewMode() => IsCardView = !IsCardView;

    [RelayCommand]
    public void CreateNewTask()
    {
        Editor.OpenForTask(new TaskDefinition(), isNew: true);
    }

    public void HandleDroppedFiles(IEnumerable<string> filePaths)
    {
        string? first = filePaths.FirstOrDefault(File.Exists);
        if (string.IsNullOrWhiteSpace(first))
        {
            return;
        }

        TaskDefinition draft = new()
        {
            Name = Path.GetFileNameWithoutExtension(first),
            Description = ScriptMetadataScanner.ExtractDescription(first),
            ScriptPath = _state.Paths.ToPortablePath(first),
            DelaySeconds = Ps1DelaySynchronizer.TryReadEmbeddedDelaySeconds(first) ?? 0,
            Options = new TaskExecutionOptions
            {
                WindowStyle = InterpreterResolver.IsPeGuiSubsystem(first) ? TaskWindowStyle.Normal : TaskWindowStyle.Hidden,
            },
            Triggers = [new LogonTrigger()],
        };
        Editor.OpenForTask(draft, isNew: true);
    }

    [RelayCommand]
    public void RefreshTasks()
    {
        bool isEn = L.IsEnglish;
        AppConfig cfg = _state.Config;
        DateTimeOffset now = DateTimeOffset.Now;

        Dictionary<string, RegisteredTaskSnapshot> schedByName = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (RegisteredTaskSnapshot s in _state.SyncService.QueryRegisteredTasks(cfg.TaskFolder))
            {
                schedByName[s.Name] = s;
            }
        }
        catch
        {
            // Ignore scheduler query failure on refresh
        }

        Dictionary<string, RunRecord> latestRuns = _state.IsDirectoryWritable
            ? _state.HistoryStore.GetLatestByTaskIds()
            : [];

        Dictionary<string, TaskGroup> groupMap = cfg.Groups.ToDictionary(static g => g.Id, StringComparer.OrdinalIgnoreCase);
        Dictionary<string, TaskTag> tagMap = cfg.Tags.ToDictionary(static t => t.Id, StringComparer.OrdinalIgnoreCase);

        HashSet<string> prevSelectedIds = FilteredTasks.Where(static r => r.IsSelected).Select(static r => r.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        FilteredTasks.Clear();
        string kw = SearchText.Trim();
        string? groupFilter = SelectedGroupFilter?.Value;
        string? tagFilter = SelectedTagFilter?.Value;
        string statusFilter = SelectedStatusFilter?.Value ?? "all";
        ScriptType? typeFilter = SelectedTypeFilter?.Value;

        foreach (TaskDefinition task in cfg.Tasks)
        {
            ScriptType effectiveType = task.ScriptType == ScriptType.Auto
                ? InterpreterResolver.InferScriptType(task.ScriptPath, cfg.Settings.InterpreterMappings)
                : task.ScriptType;

            if (kw.Length > 0 &&
                !task.Name.Contains(kw, StringComparison.OrdinalIgnoreCase) &&
                !task.Description.Contains(kw, StringComparison.OrdinalIgnoreCase) &&
                !task.ScriptPath.Contains(kw, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (groupFilter is not null)
            {
                if (groupFilter == "__ungrouped__" && !string.IsNullOrWhiteSpace(task.GroupId))
                {
                    continue;
                }
                if (groupFilter != "__ungrouped__" && !string.Equals(task.GroupId, groupFilter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
            }

            if (tagFilter is not null && !task.TagIds.Contains(tagFilter, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            latestRuns.TryGetValue(task.Id, out RunRecord? lastRun);
            if (statusFilter == "enabled" && !task.IsEnabled) continue;
            if (statusFilter == "disabled" && task.IsEnabled) continue;
            if (statusFilter == "failed" && (lastRun is null || lastRun.Status is RunStatus.Succeeded or RunStatus.Running or RunStatus.Skipped)) continue;

            if (typeFilter is not null && effectiveType != typeFilter.Value)
            {
                continue;
            }

            string groupName = !string.IsNullOrWhiteSpace(task.GroupId) && groupMap.TryGetValue(task.GroupId, out TaskGroup? g)
                ? g.Name
                : L["Tasks_Ungrouped"];

            List<TaskTag> resolvedTags = task.TagIds
                .Where(id => tagMap.ContainsKey(id))
                .Select(id => tagMap[id])
                .ToList();

            (string typeBadge, string typeColor) = GetScriptTypeVisual(effectiveType);

            schedByName.TryGetValue(task.BuildScheduledTaskName(), out RegisteredTaskSnapshot? schedSnap);
            DateTimeOffset? nextTime = schedSnap?.NextRunTime ?? CronHelper.ComputeNextTaskTime(task, now);
            string nextRunText = !task.IsEnabled
                ? (isEn ? "Disabled" : "已禁用")
                : nextTime is not null
                    ? nextTime.Value.ToString("MM-dd HH:mm")
                    : L["Tasks_EventDriven"];

            bool isRunning = _state.ActiveRunningTaskIds.Contains(task.Id) || lastRun?.Status == RunStatus.Running;
            (string lastText, string lastColor) = FormatLastRun(lastRun, schedSnap, isRunning, isEn);

            TaskDefinition captured = task;
            string winStyleBadge = captured.Options.WindowStyle switch
            {
                TaskWindowStyle.Minimized => L["WinStyle_Short_Minimized"],
                TaskWindowStyle.Normal => L["WinStyle_Short_Normal"],
                TaskWindowStyle.Maximized => L["WinStyle_Short_Maximized"],
                _ => L["WinStyle_Short_Hidden"],
            };

            bool hasDelay = captured.DelaySeconds > 0;
            string delayBadge = hasDelay ? L.Format("Tasks_DelayBadgeFmt", captured.DelaySeconds) : string.Empty;

            TaskRowViewModel row = new(
                captured,
                groupName,
                resolvedTags,
                typeBadge,
                typeColor,
                winStyleBadge,
                delayBadge,
                hasDelay,
                CronHelper.SummarizeTriggers(captured.Triggers, isEn),
                nextRunText,
                lastText,
                lastColor,
                isRunning,
                OnRowToggleEnabled,
                UpdateSelectionState,
                new AsyncRelayCommand(() => _state.RunTaskManuallyAsync(captured)),
                new RelayCommand(() => Editor.OpenForTask(captured, isNew: false)),
                new RelayCommand(() => DuplicateTask(captured)),
                new RelayCommand(() => OpenSaveAsTemplateDialog(captured)),
                new RelayCommand(() => OpenScriptLocation(captured)),
                new RelayCommand(() => OpenInExternalEditor(captured)),
                new RelayCommand(() => _state.RequestNavigateHistory(captured.Id)),
                new RelayCommand(() => DeleteSingleTask(captured)),
                new RelayCommand<string>(ws => SetTaskWindowStyle(captured, ws)));

            if (prevSelectedIds.Contains(row.Id))
            {
                row.IsSelected = true;
            }

            FilteredTasks.Add(row);
        }

        RebuildGroupedSections(cfg);
        IsEmpty = FilteredTasks.Count == 0;
        UpdateSelectionState();
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (TaskRowViewModel r in FilteredTasks)
        {
            r.IsSelected = true;
        }
        UpdateSelectionState();
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (TaskRowViewModel r in FilteredTasks)
        {
            r.IsSelected = false;
        }
        UpdateSelectionState();
    }

    [RelayCommand]
    private void BatchSetEnabled(string enabledFlag)
    {
        bool enable = string.Equals(enabledFlag, "true", StringComparison.OrdinalIgnoreCase);
        List<TaskDefinition> targets = FilteredTasks.Where(static r => r.IsSelected).Select(static r => r.Model).ToList();
        if (targets.Count == 0)
        {
            return;
        }

        foreach (TaskDefinition t in targets)
        {
            t.IsEnabled = enable;
            t.UpdatedAt = DateTimeOffset.Now;
        }

        _state.SaveConfig();
        try
        {
            _state.SyncService.SyncAll(_state.Config, removeOrphans: false, allowElevationPrompt: true, isEnglish: L.IsEnglish);
        }
        catch (Exception ex)
        {
            _state.Toast.Error(SchedulerErrorMapper.FormatFriendlyMessage(ex, L.IsEnglish));
        }

        RefreshTasks();
    }

    [RelayCommand]
    private void ApplyBatchMoveGroup()
    {
        List<TaskDefinition> targets = FilteredTasks.Where(static r => r.IsSelected).Select(static r => r.Model).ToList();
        if (targets.Count == 0)
        {
            return;
        }

        string? targetGroupId = SelectedBatchGroup?.Value;
        foreach (TaskDefinition t in targets)
        {
            t.GroupId = targetGroupId;
        }

        _state.SaveConfig();
        RefreshTasks();
        _state.Toast.Success(L.Bi("已批量移动任务分组。", "Moved selected tasks to group."));
    }

    [RelayCommand]
    private void ApplyBatchAddTag()
    {
        if (SelectedBatchTag is null)
        {
            return;
        }

        List<TaskDefinition> targets = FilteredTasks.Where(static r => r.IsSelected).Select(static r => r.Model).ToList();
        if (targets.Count == 0)
        {
            return;
        }

        foreach (TaskDefinition t in targets)
        {
            if (!t.TagIds.Contains(SelectedBatchTag.Id, StringComparer.OrdinalIgnoreCase))
            {
                t.TagIds.Add(SelectedBatchTag.Id);
            }
        }

        _state.SaveConfig();
        RefreshTasks();
        _state.Toast.Success(L.Bi($"已批量添加标签「{SelectedBatchTag.Name}」。", $"Added tag '{SelectedBatchTag.Name}' to selected tasks."));
    }

    [RelayCommand]
    private void BatchDelete()
    {
        List<TaskDefinition> targets = FilteredTasks.Where(static r => r.IsSelected).Select(static r => r.Model).ToList();
        if (targets.Count == 0)
        {
            return;
        }

        foreach (TaskDefinition t in targets)
        {
            _state.Config.Tasks.Remove(t);
            try
            {
                _state.SyncService.DeleteScheduledTask(_state.Config.TaskFolder, t.BuildScheduledTaskName(), allowElevationPrompt: true);
            }
            catch (Exception ex)
            {
                _state.Toast.Warn(SchedulerErrorMapper.FormatFriendlyMessage(ex, L.IsEnglish));
            }
        }

        _state.SaveConfig();
        RefreshTasks();
        _state.Toast.Success(L.Bi($"已删除 {targets.Count} 个任务。", $"Deleted {targets.Count} task(s)."));
    }

    [RelayCommand]
    private void OpenOrganizer()
    {
        OrganizerGroups.Clear();
        foreach (TaskGroup g in _state.Config.Groups.OrderBy(static g => g.SortOrder))
        {
            OrganizerGroups.Add(new EditableGroupItemViewModel(g, RemoveGroupFromOrganizer));
        }

        OrganizerTags.Clear();
        foreach (TaskTag tag in _state.Config.Tags)
        {
            OrganizerTags.Add(new EditableTagItemViewModel(tag, RemoveTagFromOrganizer));
        }

        IsOrganizerOpen = true;
    }

    [RelayCommand]
    private void CloseAndSaveOrganizer()
    {
        IsOrganizerOpen = false;
        _state.SaveConfig();
        RebuildFiltersAndRefresh();
    }

    [RelayCommand]
    private void AddGroupInOrganizer()
    {
        string name = NewOrganizerGroupName.Trim();
        if (string.IsNullOrWhiteSpace(name)) return;

        TaskGroup g = new() { Name = name, SortOrder = _state.Config.Groups.Count };
        _state.Config.Groups.Add(g);
        OrganizerGroups.Add(new EditableGroupItemViewModel(g, RemoveGroupFromOrganizer));
        NewOrganizerGroupName = string.Empty;
    }

    [RelayCommand]
    private void AddTagInOrganizer()
    {
        string name = NewOrganizerTagName.Trim();
        if (string.IsNullOrWhiteSpace(name)) return;

        TaskTag tag = new()
        {
            Name = name,
            ColorHex = string.IsNullOrWhiteSpace(NewOrganizerTagColor) ? "#10B981" : NewOrganizerTagColor.Trim(),
        };
        _state.Config.Tags.Add(tag);
        OrganizerTags.Add(new EditableTagItemViewModel(tag, RemoveTagFromOrganizer));
        NewOrganizerTagName = string.Empty;
    }

    [RelayCommand]
    private void ConfirmSaveAsTemplate()
    {
        if (_templateSourceTask is null || string.IsNullOrWhiteSpace(SaveTemplateName))
        {
            return;
        }

        try
        {
            _state.TemplateService.SaveTaskAsTemplate(
                _templateSourceTask,
                SaveTemplateName.Trim(),
                SaveTemplateDescription.Trim(),
                SaveTemplateCategory.Trim());

            IsSaveTemplateOpen = false;
            _state.NotifyStateChanged();
            _state.Toast.Success(L.Bi("已另存到模板库（data\\templates）。", "Saved custom template to data\\templates."));
        }
        catch (Exception ex)
        {
            _state.Toast.Error(ex.Message);
        }
    }

    [RelayCommand]
    private void CancelSaveAsTemplate() => IsSaveTemplateOpen = false;

    private void RemoveGroupFromOrganizer(EditableGroupItemViewModel item)
    {
        _state.Config.Groups.Remove(item.Model);
        foreach (TaskDefinition t in _state.Config.Tasks.Where(t => t.GroupId == item.Model.Id))
        {
            t.GroupId = null;
        }
        OrganizerGroups.Remove(item);
    }

    private void RemoveTagFromOrganizer(EditableTagItemViewModel item)
    {
        _state.Config.Tags.Remove(item.Model);
        foreach (TaskDefinition t in _state.Config.Tasks)
        {
            t.TagIds.RemoveAll(id => id == item.Model.Id);
        }
        OrganizerTags.Remove(item);
    }

    private void OnRowToggleEnabled(TaskRowViewModel row, bool enabled)
    {
        row.Model.IsEnabled = enabled;
        row.Model.UpdatedAt = DateTimeOffset.Now;
        _state.SaveConfig();

        try
        {
            _state.SyncService.SyncSingleTask(_state.Config, row.Model, allowElevationPrompt: true);
        }
        catch (Exception ex)
        {
            row.Model.IsEnabled = !enabled;
            row.SetEnabledSilently(!enabled);
            _state.SaveConfig();
            _state.Toast.Error(SchedulerErrorMapper.FormatFriendlyMessage(ex, L.IsEnglish));
        }
    }

    private void SetTaskWindowStyle(TaskDefinition task, string? styleKey)
    {
        if (string.IsNullOrWhiteSpace(styleKey) || !Enum.TryParse(styleKey, ignoreCase: true, out TaskWindowStyle parsed))
        {
            return;
        }

        task.Options.WindowStyle = parsed;
        task.UpdatedAt = DateTimeOffset.Now;
        _state.SaveConfig();

        string styleDisplay = parsed switch
        {
            TaskWindowStyle.Minimized => L["WinStyle_Short_Minimized"],
            TaskWindowStyle.Normal => L["WinStyle_Short_Normal"],
            TaskWindowStyle.Maximized => L["WinStyle_Short_Maximized"],
            _ => L["WinStyle_Short_Hidden"],
        };
        _state.Toast.Success(L.Bi(
            $"已将「{task.Name}」窗口模式修改为：{styleDisplay}",
            $"Changed '{task.Name}' window mode to: {styleDisplay}"));
    }

    private void DuplicateTask(TaskDefinition source)
    {
        string json = JsonSerializer.Serialize(source, CoreJsonContext.Default.TaskDefinition);
        TaskDefinition copy = JsonSerializer.Deserialize(json, CoreJsonContext.Default.TaskDefinition)!;
        copy.Id = TaskDefinition.NewTaskId();
        copy.Name = L.IsEnglish ? $"{source.Name} (Copy)" : $"{source.Name}（副本）";
        copy.CreatedAt = DateTimeOffset.Now;
        copy.UpdatedAt = DateTimeOffset.Now;
        Editor.OpenForTask(copy, isNew: true);
    }

    private void OpenSaveAsTemplateDialog(TaskDefinition source)
    {
        _templateSourceTask = source;
        SaveTemplateName = source.Name;
        SaveTemplateDescription = source.Description;
        SaveTemplateCategory = L.IsEnglish ? "Custom" : "自定义";
        IsSaveTemplateOpen = true;
    }

    private void OpenScriptLocation(TaskDefinition task)
    {
        string full = _state.Paths.ResolvePath(task.ScriptPath);
        if (!File.Exists(full))
        {
            _state.Toast.Warn(L.Bi($"文件不存在：{full}", $"File not found: {full}"));
            return;
        }

        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{full}\"") { UseShellExecute = true });
    }

    private void OpenInExternalEditor(TaskDefinition task)
    {
        string full = _state.Paths.ResolvePath(task.ScriptPath);
        if (!File.Exists(full))
        {
            _state.Toast.Warn(L.Bi($"文件不存在：{full}", $"File not found: {full}"));
            return;
        }

        try
        {
            // Open scripts in notepad/default code editor rather than executing .bat/.exe on shell open!
            string ext = Path.GetExtension(full).ToLowerInvariant();
            if (ext is ".bat" or ".cmd" or ".vbs" or ".js")
            {
                Process.Start(new ProcessStartInfo("notepad.exe", $"\"{full}\"") { UseShellExecute = true });
            }
            else
            {
                Process.Start(new ProcessStartInfo(full) { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            _state.Toast.Error(ex.Message);
        }
    }

    private void DeleteSingleTask(TaskDefinition task)
    {
        string schedName = task.BuildScheduledTaskName();
        _state.Config.Tasks.Remove(task);
        _state.SaveConfig();

        try
        {
            _state.SyncService.DeleteScheduledTask(_state.Config.TaskFolder, schedName, allowElevationPrompt: true);
            _state.Toast.Success(L.Bi($"已删除任务「{task.Name}」。", $"Deleted task '{task.Name}'."));
        }
        catch (Exception ex)
        {
            _state.Toast.Warn(SchedulerErrorMapper.FormatFriendlyMessage(ex, L.IsEnglish));
        }

        RefreshTasks();
    }

    private void RebuildGroupedSections(AppConfig cfg)
    {
        GroupedSections.Clear();
        Dictionary<string, List<TaskRowViewModel>> bucket = new(StringComparer.OrdinalIgnoreCase);
        List<TaskRowViewModel> ungrouped = [];

        foreach (TaskRowViewModel row in FilteredTasks)
        {
            string? gid = row.Model.GroupId;
            if (!string.IsNullOrWhiteSpace(gid) && cfg.Groups.Any(g => g.Id == gid))
            {
                if (!bucket.TryGetValue(gid, out List<TaskRowViewModel>? list))
                {
                    list = [];
                    bucket[gid] = list;
                }
                list.Add(row);
            }
            else
            {
                ungrouped.Add(row);
            }
        }

        foreach (TaskGroup g in cfg.Groups.OrderBy(static g => g.SortOrder))
        {
            if (bucket.TryGetValue(g.Id, out List<TaskRowViewModel>? rows) && rows.Count > 0)
            {
                GroupedSections.Add(new TaskGroupSectionViewModel(g, g.Name, rows, () => _state.ConfigStore.Save(_state.Config)));
            }
        }

        if (ungrouped.Count > 0)
        {
            GroupedSections.Add(new TaskGroupSectionViewModel(null, L["Tasks_Ungrouped"], ungrouped, static () => { }));
        }
    }

    private void UpdateSelectionState()
    {
        int count = FilteredTasks.Count(static r => r.IsSelected);
        SelectedCount = count;
        HasSelection = count > 0;
        BatchSelectionText = L.Format("Tasks_BatchSelected", count);
    }

    private void OnStateChanged() => RebuildFiltersAndRefresh();

    private void RebuildFiltersAndRefresh()
    {
        _suppressFilterReload = true;
        string? prevGrp = SelectedGroupFilter?.Value;
        string? prevTag = SelectedTagFilter?.Value;
        string prevSt = SelectedStatusFilter?.Value ?? "all";
        ScriptType? prevType = SelectedTypeFilter?.Value;

        GroupFilters.Clear();
        GroupFilters.Add(new FilterChoice<string?>(null, L["Tasks_FilterGroupAll"]));
        foreach (TaskGroup g in _state.Config.Groups.OrderBy(static g => g.SortOrder))
        {
            GroupFilters.Add(new FilterChoice<string?>(g.Id, g.Name));
        }
        GroupFilters.Add(new FilterChoice<string?>("__ungrouped__", L["Tasks_Ungrouped"]));
        SelectedGroupFilter = GroupFilters.FirstOrDefault(x => x.Value == prevGrp) ?? GroupFilters[0];

        BatchTargetGroups.Clear();
        BatchTargetGroups.Add(new FilterChoice<string?>(null, L["Tasks_Ungrouped"]));
        foreach (TaskGroup g in _state.Config.Groups.OrderBy(static g => g.SortOrder))
        {
            BatchTargetGroups.Add(new FilterChoice<string?>(g.Id, g.Name));
        }
        SelectedBatchGroup = BatchTargetGroups[0];

        TagFilters.Clear();
        TagFilters.Add(new FilterChoice<string?>(null, L["Tasks_FilterTagAll"]));
        BatchTargetTags.Clear();
        foreach (TaskTag tag in _state.Config.Tags)
        {
            TagFilters.Add(new FilterChoice<string?>(tag.Id, tag.Name));
            BatchTargetTags.Add(tag);
        }
        SelectedTagFilter = TagFilters.FirstOrDefault(x => x.Value == prevTag) ?? TagFilters[0];
        SelectedBatchTag = BatchTargetTags.FirstOrDefault();

        StatusFilters.Clear();
        StatusFilters.Add(new("all", L["Tasks_FilterStatusAll"]));
        StatusFilters.Add(new("enabled", L["Tasks_FilterStatusEnabled"]));
        StatusFilters.Add(new("disabled", L["Tasks_FilterStatusDisabled"]));
        StatusFilters.Add(new("failed", L["Tasks_FilterStatusFailed"]));
        SelectedStatusFilter = StatusFilters.FirstOrDefault(x => x.Value == prevSt) ?? StatusFilters[0];

        TypeFilters.Clear();
        TypeFilters.Add(new(null, L["Tasks_FilterTypeAll"]));
        TypeFilters.Add(new(ScriptType.PowerShell, "PowerShell"));
        TypeFilters.Add(new(ScriptType.Batch, "Batch"));
        TypeFilters.Add(new(ScriptType.Python, "Python"));
        TypeFilters.Add(new(ScriptType.JavaScript, "JavaScript"));
        TypeFilters.Add(new(ScriptType.VBScript, "VBScript"));
        TypeFilters.Add(new(ScriptType.Executable, "EXE"));
        SelectedTypeFilter = TypeFilters.FirstOrDefault(x => x.Value == prevType) ?? TypeFilters[0];

        _suppressFilterReload = false;
        RefreshTasks();
    }

    private static (string Badge, string ColorHex) GetScriptTypeVisual(ScriptType type) => type switch
    {
        ScriptType.PowerShell => ("PS1", "#2563EB"),
        ScriptType.Batch => ("BAT", "#D97706"),
        ScriptType.Python => ("PY", "#059669"),
        ScriptType.JavaScript => ("JS", "#CA8A04"),
        ScriptType.VBScript => ("VBS", "#7C3AED"),
        ScriptType.Executable => ("EXE", "#DC2626"),
        _ => ("CMD", "#6B7280"),
    };

    private (string Text, string ColorHex) FormatLastRun(
        RunRecord? lastRun,
        RegisteredTaskSnapshot? sched,
        bool isRunning,
        bool isEn)
    {
        if (isRunning)
        {
            return (isEn ? "Running…" : "运行中…", "#3B82F6");
        }

        if (lastRun is not null)
        {
            return lastRun.Status switch
            {
                RunStatus.Succeeded => ($"✓ {lastRun.StartedAt:MM-dd HH:mm} ({lastRun.DurationMs ?? 0}ms)", "#10B981"),
                RunStatus.TimedOut => (isEn ? $"⏱ Timeout ({lastRun.StartedAt:MM-dd HH:mm})" : $"⏱ 超时 ({lastRun.StartedAt:MM-dd HH:mm})", "#EF4444"),
                RunStatus.Skipped => (isEn ? $"↷ Skipped ({lastRun.StartedAt:MM-dd HH:mm})" : $"↷ 跳过 ({lastRun.StartedAt:MM-dd HH:mm})", "#9CA3AF"),
                _ => (isEn ? $"✕ Code {lastRun.ExitCode ?? -1} ({lastRun.StartedAt:MM-dd HH:mm})" : $"✕ 退出码 {lastRun.ExitCode ?? -1} ({lastRun.StartedAt:MM-dd HH:mm})", "#EF4444"),
            };
        }

        if (sched?.LastRunTime is { } ts)
        {
            bool ok = sched.LastTaskResult == 0;
            return (
                $"{(ok ? "✓" : "✕")} {ts:MM-dd HH:mm}",
                ok ? "#10B981" : "#EF4444");
        }

        return (L["Tasks_NeverRun"], "#9CA3AF");
    }
}
