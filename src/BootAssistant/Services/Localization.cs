using System.ComponentModel;

namespace BootAssistant.Services;

/// <summary>界面语言。</summary>
public enum AppLanguage
{
    Chinese,
    English,
}

/// <summary>
/// 极简本地化实现：把所有界面文案按当前语言暴露成属性 / 方法。
/// 切换语言时触发 PropertyChanged(string.Empty)，Avalonia 会刷新所有相关绑定。
/// </summary>
public sealed class Localization : INotifyPropertyChanged
{
    public static Localization Instance { get; } = new();

    private AppLanguage _language = AppLanguage.Chinese;

    private Localization()
    {
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public AppLanguage Language
    {
        get => _language;
        set
        {
            if (_language == value)
            {
                return;
            }

            _language = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }

    private string T(string chinese, string english)
        => _language == AppLanguage.Chinese ? chinese : english;

    // ---------- 窗口与工具栏 ----------

    public string TaskFolderLabel => T("任务目录", "Task folder");

    public string OpenFolder => T("打开目录", "Open folder");

    public string RefreshList => T("刷新列表", "Refresh list");

    public string LoadFromBats => T("从 bat 读取", "Load from bat");

    public string SaveAndGenerate => T("保存并生成 bat", "Save & generate bat");

    public string RunLoginBat => T("运行 Login.bat", "Run Login.bat");

    public string RunCronBat => T("运行 Cron.bat", "Run Cron.bat");

    public string Runtime => T("运行环境", "Runtime");

    public string LanguageLabel => T("语言", "Language");

    public string UnsavedChanges => T("● 有未保存的更改", "● Unsaved changes");

    // ---------- 自动化 ----------

    public string Automation => T("自动化", "Automation");

    public string AutoStart => T("开机自启", "Run at logon");

    public string AutoStartHint => T("登录时静默运行 Login.bat", "Silently run Login.bat at logon");

    public string CronTask => T("定时任务", "Scheduled task");

    public string Every => T("每隔", "Every");

    public string MinutesRunCron => T("分钟静默运行 Cron.bat", "minutes, silently run Cron.bat");

    // ---------- 列表列头 ----------

    public string ColScriptFile => T("脚本文件", "Script file");

    public string ColComment => T("说明", "Description");

    public string ColDelay => T("延迟(秒)", "Delay (s)");

    public string ColLogon => T("登录启动", "Logon");

    public string ColCron => T("定时任务", "Cron");

    public string ColActions => T("操作", "Actions");

    public string Run => T("运行", "Run");

    public string Edit => T("编辑", "Edit");

    public string DelayToolTip => T(
        "延迟多少秒后在后台启动该脚本（0 = 立即），不会拖慢其它脚本",
        "Seconds to wait before launching this script in the background (0 = immediately). Other scripts are not delayed.");

    // ---------- 状态栏 ----------

    public string Ready => T(
        "就绪。勾选脚本后点击“保存并生成 bat”。",
        "Ready. Tick the scripts, then click \"Save & generate bat\".");

    public string SelectionSummaryText(int login, int cron)
        => T($"登录启动 {login} 个 · 定时任务 {cron} 个", $"Logon {login} · Cron {cron}");

    public string LoadedScripts(int count, string directory)
        => T($"已加载 {count} 个脚本：{directory}", $"Loaded {count} script(s): {directory}");

    public string LoadFailed(string message) => T($"加载失败：{message}", $"Failed to load: {message}");

    public string RefreshedFromBats
        => T("已根据 bat 文件内容刷新关联关系。", "Associations refreshed from the bat files.");

    public string ReadBatFailed(string message) => T($"读取 bat 失败：{message}", $"Failed to read the bat files: {message}");

    public string SaveFailed(string message) => T($"写入 bat 失败：{message}", $"Failed to write the bat files: {message}");

    public string SavedAndGenerated(string summary)
        => T($"已保存并生成 bat（{summary}）。", $"Saved and generated the bat files ({summary}).");

    public string OpenFolderFailed(string message) => T($"打开目录失败：{message}", $"Failed to open the folder: {message}");

    public string AutoStartEnabledMessage
        => T("已启用开机自启：登录时静默运行 Login.bat。", "Run at logon enabled: Login.bat will run silently at logon.");

    public string AutoStartDisabledMessage => T("已关闭开机自启。", "Run at logon disabled.");

    public string AutoStartFailed(string message)
        => T($"设置开机自启失败：{message}", $"Failed to configure run at logon: {message}");

    public string CronEnabledMessage(int minutes)
        => T($"已启用定时任务：每 {minutes} 分钟静默运行 Cron.bat。",
             $"Scheduled task enabled: Cron.bat will run silently every {minutes} minute(s).");

    public string CronDisabledMessage => T("已关闭定时任务。", "Scheduled task disabled.");

    public string CronFailed(string message)
        => T($"设置定时任务失败：{message}", $"Failed to configure the scheduled task: {message}");

    public string CronUpdatedMessage(int minutes)
        => T($"定时任务已更新为每 {minutes} 分钟运行一次。",
             $"Scheduled task updated to run every {minutes} minute(s).");

    public string CronUpdateFailed(string message)
        => T($"更新定时任务失败：{message}", $"Failed to update the scheduled task: {message}");

    public string PowerShellSwitched(string shell)
        => T($"已切换 PowerShell 为 {shell}，请点击“保存并生成 bat”使其生效。",
             $"Runtime switched to {shell}. Click \"Save & generate bat\" to apply it.");

    public string AutomationSynced => T("自动化设置已同步。", "Automation settings synced.");

    public string AutomationSyncFailed(string message)
        => T($"自动化设置同步失败：{message}", $"Failed to sync automation settings: {message}");

    public string RanSilently(string name) => T($"已静默运行 {name}。", $"Ran {name} silently.");

    public string RunFailed(string name, string message)
        => T($"运行 {name} 失败：{message}", $"Failed to run {name}: {message}");

    public string OpenFailed(string name, string message)
        => T($"打开 {name} 失败：{message}", $"Failed to open {name}: {message}");
}