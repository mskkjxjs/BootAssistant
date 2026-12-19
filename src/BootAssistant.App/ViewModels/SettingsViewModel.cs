using System.Collections.ObjectModel;
using System.Diagnostics;
using BootAssistant.App.Services;
using BootAssistant.Core.Models;
using BootAssistant.Core.Services;
using BootAssistant.Scheduling;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BootAssistant.App.ViewModels;

public partial class EditableMappingViewModel : ObservableObject
{
    public EditableMappingViewModel(InterpreterMapping model)
    {
        _extension = model.Extension;
        ScriptType = model.ScriptType;
        _interpreter = model.Interpreter;
        _argumentsTemplate = model.ArgumentsTemplate;
    }

    public ScriptType ScriptType { get; }

    [ObservableProperty]
    private string _extension;

    [ObservableProperty]
    private string _interpreter;

    [ObservableProperty]
    private string _argumentsTemplate;

    public InterpreterMapping ToModel() => new()
    {
        Extension = Extension.Trim(),
        ScriptType = ScriptType,
        Interpreter = Interpreter.Trim(),
        ArgumentsTemplate = ArgumentsTemplate.Trim(),
    };
}

public sealed record LocalizedInterpreterItem(
    string DisplayName,
    string StatusPathText,
    bool IsAvailable);

public partial class SettingsViewModel : ViewModelBase
{
    private readonly AppStateService _state;
    private bool _suppressApply;

    public SettingsViewModel(AppStateService state, ReleaseUpdateService updates)
    {
        _state = state;
        _updates = updates;
        _checkForUpdatesOnStartup = state.Config.Settings.CheckForUpdatesOnStartup;
        Localizer.Instance.LanguageChanged += RefreshLocalizedTexts;
        LoadFromConfig();
        RescanInterpreters();
    }

    public IReadOnlyList<FilterChoice<string>> LanguageChoices { get; } =
    [
        new("zh-CN", "简体中文"),
        new("en", "English"),
    ];

    public ObservableCollection<FilterChoice<AppThemePreference>> ThemeChoices { get; } = [];

    public IReadOnlyList<string> PowerShellChoices { get; } = ["powershell.exe", "pwsh.exe"];

    public ObservableCollection<LocalizedInterpreterItem> DetectedInterpreters { get; } = [];
    public ObservableCollection<EditableMappingViewModel> InterpreterMappings { get; } = [];

    [ObservableProperty]
    private FilterChoice<string>? _selectedLanguage;

    [ObservableProperty]
    private FilterChoice<AppThemePreference>? _selectedTheme;

    [ObservableProperty]
    private string _defaultPowerShell = "powershell.exe";

    [ObservableProperty]
    private decimal _maxRunsPerTask = 50;

    [ObservableProperty]
    private decimal _maxAgeDays = 30;

    [ObservableProperty]
    private decimal _maxTotalSizeMb = 100;

    [ObservableProperty]
    private string _diskUsageText = string.Empty;

    [ObservableProperty]
    private bool _showRemoveAllConfirm;

    public string AppVersionText => $"v{ReleaseUpdateService.CurrentVersion} (.NET 10 · Avalonia 12 · FluentAvalonia 3)";
    public string DataDirectoryPath => _state.Paths.DataDirectory;

    partial void OnSelectedLanguageChanged(FilterChoice<string>? value)
    {
        if (_suppressApply || value is null)
        {
            return;
        }

        _state.Config.Settings.Language = value.Value;
        Localizer.Instance.LanguageCode = value.Value;
        _state.SaveConfig();
    }

    partial void OnSelectedThemeChanged(FilterChoice<AppThemePreference>? value)
    {
        if (_suppressApply || value is null)
        {
            return;
        }

        _state.Config.Settings.Theme = value.Value;
        _state.ApplyThemePreference(value.Value);
        _state.SaveConfig();
    }

    partial void OnDefaultPowerShellChanged(string value)
    {
        if (_suppressApply || string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        _state.Config.Settings.DefaultPowerShell = value;
        _state.SaveConfig();
    }

    [RelayCommand]
    public void RescanInterpreters()
    {
        bool isEn = L.IsEnglish;
        DetectedInterpreters.Clear();
        foreach (DetectedInterpreter item in _state.InterpreterResolver.ProbeAll())
        {
            string localizedName = (item.Key, isEn) switch
            {
                ("powershell", false) => "Windows PowerShell 5.1 (powershell.exe)",
                ("pwsh", false) => "PowerShell 7+ (pwsh.exe)",
                ("cmd", false) => "命令提示符 (cmd.exe)",
                ("python", false) => "Python 解释器 (python.exe / py.exe)",
                ("pythonw", false) => "Python 无窗口宿主 (pythonw.exe)",
                ("node", false) => "Node.js 运行时 (node.exe)",
                ("cscript", false) => "Windows 脚本宿主 (cscript.exe)",
                _ => item.DisplayName,
            };
            string pathOrStatus = item.IsAvailable && !string.IsNullOrWhiteSpace(item.FullPath)
                ? item.FullPath
                : (isEn ? "Not detected on this machine" : "未在本机检测到");
            DetectedInterpreters.Add(new LocalizedInterpreterItem(localizedName, pathOrStatus, item.IsAvailable));
        }

        UpdateDiskUsageText();
    }

    [RelayCommand]
    private void SaveMappings()
    {
        _state.Config.Settings.InterpreterMappings = InterpreterMappings.Select(static m => m.ToModel()).ToList();
        _state.SaveConfig();
        _state.Toast.Success(L.Bi("扩展名与解释器映射已保存。", "Interpreter mappings saved."));
    }

    [RelayCommand]
    private void ResetDefaultMappings()
    {
        _state.Config.Settings.InterpreterMappings = InterpreterMapping.CreateDefaults();
        _state.SaveConfig();
        ReloadMappingsList();
        _state.Toast.Info(L.Bi("已恢复默认解释器映射。", "Restored default interpreter mappings."));
    }

    [RelayCommand]
    private void SaveRetention()
    {
        LogRetentionPolicy policy = _state.Config.Settings.DefaultLogRetention;
        policy.MaxRunsPerTask = (int)Math.Clamp(MaxRunsPerTask, 1, 5000);
        policy.MaxAgeDays = (int)Math.Clamp(MaxAgeDays, 1, 3650);
        policy.MaxTotalSizeMb = (int)Math.Clamp(MaxTotalSizeMb, 5, 10240);
        _state.SaveConfig();
        _state.Toast.Success(L.Bi("默认日志保留策略已更新。", "Log retention policy saved."));
    }

    [RelayCommand]
    private void PruneLogsNow()
    {
        LogRetentionPolicy policy = _state.Config.Settings.DefaultLogRetention;
        foreach (TaskDefinition task in _state.Config.Tasks)
        {
            _state.HistoryStore.PruneTaskAndGlobalRetention(task.Id, task.Options.LogRetentionOverride ?? policy);
        }

        UpdateDiskUsageText();
        _state.NotifyStateChanged();
        _state.Toast.Success(L.Bi("已按保留策略清理过期日志。", "Pruned logs according to retention policy."));
    }

    [RelayCommand]
    private void SyncAllScheduledTasks()
    {
        try
        {
            SyncReport report = _state.SyncService.SyncAll(_state.Config, removeOrphans: false, allowElevationPrompt: true, isEnglish: L.IsEnglish);
            if (report.Errors.Count == 0)
            {
                _state.Toast.Success(L.Bi(
                    $"同步完成：已注册/修复 {report.CreatedOrUpdated} 项，无变化 {report.Unchanged} 项。",
                    $"Synced all tasks: {report.CreatedOrUpdated} updated, {report.Unchanged} unchanged."));
            }
            else
            {
                _state.Toast.Warn(string.Join("; ", report.Errors));
            }

            _state.NotifyStateChanged();
        }
        catch (Exception ex)
        {
            _state.Toast.Error(SchedulerErrorMapper.FormatFriendlyMessage(ex, L.IsEnglish));
        }
    }

    [RelayCommand]
    private void CleanOrphanTasks()
    {
        try
        {
            SyncReport report = _state.SyncService.SyncAll(_state.Config, removeOrphans: true, allowElevationPrompt: true, isEnglish: L.IsEnglish);
            _state.Toast.Success(L.Bi(
                $"清理完成：已移除 {report.DeletedOrphans} 个孤儿计划任务。",
                $"Cleanup complete: removed {report.DeletedOrphans} orphan scheduled task(s)."));
            _state.NotifyStateChanged();
        }
        catch (Exception ex)
        {
            _state.Toast.Error(SchedulerErrorMapper.FormatFriendlyMessage(ex, L.IsEnglish));
        }
    }

    [RelayCommand]
    private void PromptRemoveAllTasks() => ShowRemoveAllConfirm = true;

    [RelayCommand]
    private void CancelRemoveAllTasks() => ShowRemoveAllConfirm = false;

    [RelayCommand]
    private void ConfirmRemoveAllTasks()
    {
        ShowRemoveAllConfirm = false;
        try
        {
            _state.SyncService.RemoveAllScheduledTasks(_state.Config.TaskFolder, allowElevationPrompt: true);
            _state.Toast.Success(L.Bi(
                $"已彻底移除 {_state.Config.TaskFolder} 下的全部 Windows 计划任务，现在可安全移动或删除本程序目录。",
                $"Removed all Windows Scheduled Tasks under '{_state.Config.TaskFolder}'. You may now delete this folder safely."));
            _state.NotifyStateChanged();
        }
        catch (Exception ex)
        {
            _state.Toast.Error(SchedulerErrorMapper.FormatFriendlyMessage(ex, L.IsEnglish));
        }
    }

    [RelayCommand]
    private void OpenDataDirectory()
    {
        try
        {
            _state.Paths.EnsureDirectories();
            Process.Start(new ProcessStartInfo(_state.Paths.DataDirectory) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _state.Toast.Error(ex.Message);
        }
    }

    [RelayCommand]
    private void OpenRepository() => OpenUrl(ReleaseUpdateService.Repository);

    [RelayCommand]
    private void OpenReleases() => OpenUrl(ReleaseUpdateService.Releases);

    private void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _state.Toast.Error(ex.Message);
        }
    }

    private void LoadFromConfig()
    {
        _suppressApply = true;
        GlobalSettings s = _state.Config.Settings;

        RebuildThemeChoices(s.Theme);
        SelectedLanguage = LanguageChoices.FirstOrDefault(c => c.Value == s.Language) ?? LanguageChoices[0];
        DefaultPowerShell = string.IsNullOrWhiteSpace(s.DefaultPowerShell) ? "powershell.exe" : s.DefaultPowerShell;

        MaxRunsPerTask = s.DefaultLogRetention.MaxRunsPerTask;
        MaxAgeDays = s.DefaultLogRetention.MaxAgeDays;
        MaxTotalSizeMb = s.DefaultLogRetention.MaxTotalSizeMb;

        ReloadMappingsList();
        UpdateDiskUsageText();
        _suppressApply = false;
    }

    private void ReloadMappingsList()
    {
        InterpreterMappings.Clear();
        foreach (InterpreterMapping m in _state.Config.Settings.InterpreterMappings)
        {
            InterpreterMappings.Add(new EditableMappingViewModel(m));
        }
    }

    private void RefreshLocalizedTexts()
    {
        OnPropertyChanged(nameof(UpdateStatus));
        _suppressApply = true;
        RebuildThemeChoices(_state.Config.Settings.Theme);
        RescanInterpreters();
        _suppressApply = false;
    }

    private void RebuildThemeChoices(AppThemePreference current)
    {
        ThemeChoices.Clear();
        ThemeChoices.Add(new FilterChoice<AppThemePreference>(AppThemePreference.System, L["Settings_ThemeSystem"]));
        ThemeChoices.Add(new FilterChoice<AppThemePreference>(AppThemePreference.Light, L["Settings_ThemeLight"]));
        ThemeChoices.Add(new FilterChoice<AppThemePreference>(AppThemePreference.Dark, L["Settings_ThemeDark"]));
        SelectedTheme = ThemeChoices.FirstOrDefault(t => t.Value == current) ?? ThemeChoices[0];
    }

    private void UpdateDiskUsageText()
    {
        long bytes = _state.IsDirectoryWritable ? _state.HistoryStore.GetLogsDiskUsageBytes() : 0;
        string formatted = bytes < 1024 * 1024
            ? $"{bytes / 1024.0:0.0} KB"
            : $"{bytes / (1024.0 * 1024.0):0.00} MB";
        DiskUsageText = L.Format("Settings_DiskUsage", formatted);
    }
}
