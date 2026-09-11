using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using BootAssistant.Models;
using BootAssistant.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BootAssistant.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private bool _suppressSideEffects;

    public MainWindowViewModel(AppSettings settings)
    {
        _settings = settings;
        _suppressSideEffects = true;

        TaskDirectory = TaskDirectoryLocator.Resolve();
        PowerShellPath = string.IsNullOrWhiteSpace(settings.PowerShellPath) ? "powershell.exe" : settings.PowerShellPath;
        CronIntervalMinutes = Math.Clamp(settings.CronIntervalMinutes, 1, 1440);
        AutoStartEnabled = AutoStartService.IsEnabled();
        CronEnabled = CronTaskService.IsRegistered();
        SelectedLanguage = LanguageOptions.FirstOrDefault(o => o.Code == settings.Language) ?? LanguageOption.Chinese;

        _suppressSideEffects = false;

        Localization.Instance.PropertyChanged += OnLocalizationChanged;

        ReloadFromDirectory();
        StatusMessage = L.Ready;
    }

    public ObservableCollection<ScriptItem> Scripts { get; } = [];

    public IReadOnlyList<string> ShellOptions { get; } = ["powershell.exe", "pwsh.exe"];

    /// <summary>界面文案（随语言切换自动刷新）。</summary>
    public Localization L => Localization.Instance;

    public IReadOnlyList<LanguageOption> LanguageOptions { get; } = [LanguageOption.Chinese, LanguageOption.English];

    [ObservableProperty]
    private LanguageOption _selectedLanguage = LanguageOption.Chinese;

    [ObservableProperty]
    private string _taskDirectory = string.Empty;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private ScriptItem? _selectedScript;

    [ObservableProperty]
    private bool _isDirty;

    [ObservableProperty]
    private bool _autoStartEnabled;

    [ObservableProperty]
    private bool _cronEnabled;

    [ObservableProperty]
    private decimal _cronIntervalMinutes = 30;

    [ObservableProperty]
    private string _powerShellPath = "powershell.exe";

    /// <summary>当前关联数量的简要说明。</summary>
    public string SelectionSummary
    {
        get
        {
            int login = 0;
            int cron = 0;
            foreach (ScriptItem item in Scripts)
            {
                if (item.InLogin)
                {
                    login++;
                }

                if (item.InCron)
                {
                    cron++;
                }
            }

            return L.SelectionSummaryText(login, cron);
        }
    }

    /// <summary>重新扫描 Task 目录，并根据 bat 现有内容还原勾选状态。</summary>
    [RelayCommand]
    public void ReloadFromDirectory()
    {
        try
        {
            System.IO.Directory.CreateDirectory(TaskDirectory);
            BatchFileService.EnsureExists(TaskDirectory, TaskKind.Login, PowerShellPath);
            BatchFileService.EnsureExists(TaskDirectory, TaskKind.Cron, PowerShellPath);

            (Dictionary<string, int> login, Dictionary<string, int> cron) = ReadAssignments();

            foreach (ScriptItem existing in Scripts)
            {
                existing.PropertyChanged -= OnScriptItemPropertyChanged;
            }

            Scripts.Clear();

            foreach (ScriptItem item in ScriptScanner.Scan(TaskDirectory))
            {
                item.InLogin = login.TryGetValue(item.FileName, out int loginDelay);
                item.InCron = cron.TryGetValue(item.FileName, out int cronDelay);
                item.DelaySeconds = Math.Max(loginDelay, cronDelay);
                item.RunCommand = new RelayCommand(() => RunScript(item));
                item.EditCommand = new RelayCommand(() => EditScript(item));
                item.PropertyChanged += OnScriptItemPropertyChanged;
                Scripts.Add(item);
            }

            IsDirty = false;
            RefreshSummary();
            StatusMessage = L.LoadedScripts(Scripts.Count, TaskDirectory);
        }
        catch (Exception ex)
        {
            StatusMessage = L.LoadFailed(ex.Message);
        }
    }


    /// <summary>根据 bat 文件现有内容刷新勾选状态。</summary>
    [RelayCommand]
    private void LoadFromBats()
    {
        try
        {
            (Dictionary<string, int> login, Dictionary<string, int> cron) = ReadAssignments();
            foreach (ScriptItem item in Scripts)
            {
                item.InLogin = login.TryGetValue(item.FileName, out int loginDelay);
                item.InCron = cron.TryGetValue(item.FileName, out int cronDelay);
                item.DelaySeconds = Math.Max(loginDelay, cronDelay);
            }

            IsDirty = false;
            RefreshSummary();
            StatusMessage = L.RefreshedFromBats;
        }
        catch (Exception ex)
        {
            StatusMessage = L.ReadBatFailed(ex.Message);
        }
    }

    /// <summary>保存勾选结果并重新生成两个 bat 文件。</summary>
    [RelayCommand]
    private void Save()
    {
        if (!WriteBats())
        {
            return;
        }

        ApplyAutomation(report: false);
        SaveSettings();
        StatusMessage = L.SavedAndGenerated(SelectionSummary);
    }

    [RelayCommand]
    private void RunLogin()
    {
        if (WriteBats())
        {
            RunBat(TaskKind.Login);
        }
    }

    [RelayCommand]
    private void RunCron()
    {
        if (WriteBats())
        {
            RunBat(TaskKind.Cron);
        }
    }

    [RelayCommand]
    private void OpenTaskDirectory()
    {
        try
        {
            Process.Start(new ProcessStartInfo(TaskDirectory) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusMessage = L.OpenFolderFailed(ex.Message);
        }
    }

    partial void OnAutoStartEnabledChanged(bool value)
    {
        if (_suppressSideEffects)
        {
            return;
        }

        try
        {
            if (value)
            {
                AutoStartService.Enable(BatchFileService.GetPath(TaskDirectory, TaskKind.Login));
            }
            else
            {
                AutoStartService.Disable();
            }

            SaveSettings();
            StatusMessage = value
                ? L.AutoStartEnabledMessage
                : L.AutoStartDisabledMessage;
        }
        catch (Exception ex)
        {
            StatusMessage = L.AutoStartFailed(ex.Message);
            _suppressSideEffects = true;
            AutoStartEnabled = !value;
            _suppressSideEffects = false;
        }
    }

    partial void OnCronEnabledChanged(bool value)
    {
        if (_suppressSideEffects)
        {
            return;
        }

        try
        {
            if (value)
            {
                CronTaskService.Register(BatchFileService.GetPath(TaskDirectory, TaskKind.Cron), (int)CronIntervalMinutes);
            }
            else
            {
                CronTaskService.Unregister();
            }

            SaveSettings();
            StatusMessage = value
                ? L.CronEnabledMessage((int)CronIntervalMinutes)
                : L.CronDisabledMessage;
        }
        catch (Exception ex)
        {
            StatusMessage = L.CronFailed(ex.Message);
            _suppressSideEffects = true;
            CronEnabled = !value;
            _suppressSideEffects = false;
        }
    }

    partial void OnCronIntervalMinutesChanged(decimal value)
    {
        if (_suppressSideEffects)
        {
            return;
        }

        SaveSettings();

        if (!CronEnabled)
        {
            return;
        }

        try
        {
            CronTaskService.Register(BatchFileService.GetPath(TaskDirectory, TaskKind.Cron), (int)value);
            StatusMessage = L.CronUpdatedMessage((int)value);
        }
        catch (Exception ex)
        {
            StatusMessage = L.CronUpdateFailed(ex.Message);
        }
    }

    partial void OnPowerShellPathChanged(string value)
    {
        if (_suppressSideEffects)
        {
            return;
        }

        SaveSettings();
        StatusMessage = L.PowerShellSwitched(value);
    }

    private bool WriteBats()
    {
        try
        {
            System.IO.Directory.CreateDirectory(TaskDirectory);

            List<ScriptAssignment> login = Scripts
                .Where(static s => s.InLogin)
                .Select(static s => new ScriptAssignment(s.FileName, ToSeconds(s.DelaySeconds)))
                .ToList();
            List<ScriptAssignment> cron = Scripts
                .Where(static s => s.InCron)
                .Select(static s => new ScriptAssignment(s.FileName, ToSeconds(s.DelaySeconds)))
                .ToList();

            BatchFileService.Write(
                BatchFileService.GetPath(TaskDirectory, TaskKind.Login),
                BatchFileService.BuildContent(TaskKind.Login, login, DateTime.Now, PowerShellPath));

            BatchFileService.Write(
                BatchFileService.GetPath(TaskDirectory, TaskKind.Cron),
                BatchFileService.BuildContent(TaskKind.Cron, cron, DateTime.Now, PowerShellPath));

            IsDirty = false;
            return true;
        }
        catch (Exception ex)
        {
            StatusMessage = L.SaveFailed(ex.Message);
            return false;
        }
    }

    private void ApplyAutomation(bool report)
    {
        try
        {
            if (AutoStartEnabled)
            {
                AutoStartService.Enable(BatchFileService.GetPath(TaskDirectory, TaskKind.Login));
            }

            if (CronEnabled)
            {
                CronTaskService.Register(BatchFileService.GetPath(TaskDirectory, TaskKind.Cron), (int)CronIntervalMinutes);
            }

            if (report)
            {
                StatusMessage = L.AutomationSynced;
            }
        }
        catch (Exception ex)
        {
            StatusMessage = L.AutomationSyncFailed(ex.Message);
        }
    }

    private (Dictionary<string, int> Login, Dictionary<string, int> Cron) ReadAssignments()
        => (ReadBatAssignments(TaskKind.Login), ReadBatAssignments(TaskKind.Cron));

    private Dictionary<string, int> ReadBatAssignments(TaskKind kind)
    {
        Dictionary<string, int> assignments = new(StringComparer.OrdinalIgnoreCase);
        string? content = BatchFileService.TryRead(BatchFileService.GetPath(TaskDirectory, kind));
        if (content is null)
        {
            return assignments;
        }

        foreach (ScriptAssignment assignment in BatchFileService.ParseScripts(content))
        {
            assignments[assignment.FileName] = assignment.DelaySeconds;
        }

        return assignments;
    }

    /// <summary>把界面上的延迟秒数规整为 0 ~ 86400 的整数。</summary>
    private static int ToSeconds(decimal value)
        => (int)Math.Clamp(decimal.Round(value, MidpointRounding.AwayFromZero), 0m, 86400m);

    private void RunBat(TaskKind kind)
    {
        try
        {
            HiddenRunner.StartBat(BatchFileService.GetPath(TaskDirectory, kind));
            StatusMessage = L.RanSilently(BatchFileService.GetFileName(kind));
        }
        catch (Exception ex)
        {
            StatusMessage = L.RunFailed(BatchFileService.GetFileName(kind), ex.Message);
        }
    }

    private void RunScript(ScriptItem item)
    {
        try
        {
            HiddenRunner.StartPowerShell(PowerShellPath, item.FullPath);
            StatusMessage = L.RanSilently(item.FileName);
        }
        catch (Exception ex)
        {
            StatusMessage = L.RunFailed(item.FileName, ex.Message);
        }
    }

    private void EditScript(ScriptItem item)
    {
        try
        {
            Process.Start(new ProcessStartInfo(item.FullPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusMessage = L.OpenFailed(item.FileName, ex.Message);
        }
    }

    private void OnScriptItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ScriptItem.InLogin) or nameof(ScriptItem.InCron) or nameof(ScriptItem.DelaySeconds))
        {
            IsDirty = true;
            RefreshSummary();
        }
    }

    private void RefreshSummary() => OnPropertyChanged(nameof(SelectionSummary));

    private void SaveSettings()
    {
        _settings.PowerShellPath = PowerShellPath;
        _settings.AutoStartEnabled = AutoStartEnabled;
        _settings.CronEnabled = CronEnabled;
        _settings.CronIntervalMinutes = (int)CronIntervalMinutes;
        _settings.Language = SelectedLanguage.Code;
        SettingsStore.Save(_settings);
    }

    partial void OnSelectedLanguageChanged(LanguageOption value)
    {
        Localization.Instance.Language = value.Code == "en" ? AppLanguage.English : AppLanguage.Chinese;

        if (_suppressSideEffects)
        {
            return;
        }

        SaveSettings();
    }

    private void OnLocalizationChanged(object? sender, PropertyChangedEventArgs e)
    {
        RefreshSummary();
        StatusMessage = L.Ready;
    }
}

/// <summary>语言下拉框的一个选项。</summary>
public sealed record LanguageOption(string Code, string DisplayName)
{
    public static LanguageOption Chinese { get; } = new("zh-CN", "简体中文");

    public static LanguageOption English { get; } = new("en", "English");
}
