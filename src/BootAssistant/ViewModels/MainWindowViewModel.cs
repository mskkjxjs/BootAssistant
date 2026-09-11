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

        _suppressSideEffects = false;

        ReloadFromDirectory();
        StatusMessage = "就绪。勾选脚本后点击“保存并生成 bat”。";
    }

    public ObservableCollection<ScriptItem> Scripts { get; } = [];

    public IReadOnlyList<string> ShellOptions { get; } = ["powershell.exe", "pwsh.exe"];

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

            return $"登录启动 {login} 个 · 定时任务 {cron} 个";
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
            StatusMessage = $"已加载 {Scripts.Count} 个脚本：{TaskDirectory}";
        }
        catch (Exception ex)
        {
            StatusMessage = "加载失败：" + ex.Message;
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
            StatusMessage = "已根据 bat 文件内容刷新关联关系。";
        }
        catch (Exception ex)
        {
            StatusMessage = "读取 bat 失败：" + ex.Message;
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
        StatusMessage = $"已保存并生成 bat（{SelectionSummary}）。";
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
            StatusMessage = "打开目录失败：" + ex.Message;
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
                ? "已启用开机自启：登录时静默运行 Login.bat。"
                : "已关闭开机自启。";
        }
        catch (Exception ex)
        {
            StatusMessage = "设置开机自启失败：" + ex.Message;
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
                ? $"已启用定时任务：每 {CronIntervalMinutes} 分钟静默运行 Cron.bat。"
                : "已关闭定时任务。";
        }
        catch (Exception ex)
        {
            StatusMessage = "设置定时任务失败：" + ex.Message;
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
            StatusMessage = $"定时任务已更新为每 {(int)value} 分钟运行一次。";
        }
        catch (Exception ex)
        {
            StatusMessage = "更新定时任务失败：" + ex.Message;
        }
    }

    partial void OnPowerShellPathChanged(string value)
    {
        if (_suppressSideEffects)
        {
            return;
        }

        SaveSettings();
        StatusMessage = $"已切换 PowerShell 为 {value}，请点击“保存并生成 bat”使其生效。";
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
            StatusMessage = "写入 bat 失败：" + ex.Message;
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
                StatusMessage = "自动化设置已同步。";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = "自动化设置同步失败：" + ex.Message;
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
            StatusMessage = $"已静默运行 {BatchFileService.GetFileName(kind)}。";
        }
        catch (Exception ex)
        {
            StatusMessage = $"运行 {BatchFileService.GetFileName(kind)} 失败：" + ex.Message;
        }
    }

    private void RunScript(ScriptItem item)
    {
        try
        {
            HiddenRunner.StartPowerShell(PowerShellPath, item.FullPath);
            StatusMessage = $"已静默运行 {item.FileName}。";
        }
        catch (Exception ex)
        {
            StatusMessage = $"运行 {item.FileName} 失败：" + ex.Message;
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
            StatusMessage = $"打开 {item.FileName} 失败：" + ex.Message;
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
        SettingsStore.Save(_settings);
    }
}
