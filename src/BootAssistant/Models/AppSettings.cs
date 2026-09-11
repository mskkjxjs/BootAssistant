namespace BootAssistant.Models;

/// <summary>
/// User settings persisted to %AppData%\BootAssistant\settings.json.
/// </summary>
public sealed class AppSettings
{
    /// <summary>运行 ps1 使用的 PowerShell 可执行文件（powershell.exe 或 pwsh.exe）。</summary>
    public string PowerShellPath { get; set; } = "powershell.exe";

    /// <summary>是否已将 Login.bat 注册为开机自启。</summary>
    public bool AutoStartEnabled { get; set; }

    /// <summary>是否已注册 Cron.bat 的定时计划任务。</summary>
    public bool CronEnabled { get; set; }

    /// <summary>Cron.bat 的执行间隔（分钟）。</summary>
    public int CronIntervalMinutes { get; set; } = 30;

    /// <summary>界面语言代码（zh-CN 或 en），默认中文。</summary>
    public string Language { get; set; } = "zh-CN";
}
