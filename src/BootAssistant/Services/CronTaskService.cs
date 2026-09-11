using System.Diagnostics;

namespace BootAssistant.Services;

/// <summary>
/// 通过 Windows 计划任务让 Cron.bat 按固定间隔运行。
/// 任务的动作同样使用 mshta 静默启动，因此不会周期性弹出黑框。
/// </summary>
public static class CronTaskService
{
    public const string TaskName = "BootAssistant-Cron";

    public static bool IsRegistered() => RunSchtasks("/Query", "/TN", TaskName).ExitCode == 0;

    public static void Register(string batPath, int intervalMinutes)
    {
        int minutes = Math.Clamp(intervalMinutes, 1, 1439);
        string command = AutoStartService.BuildHiddenCommand(batPath);

        (int exitCode, string output) = RunSchtasks(
            "/Create",
            "/TN", TaskName,
            "/TR", command,
            "/SC", "MINUTE",
            "/MO", minutes.ToString(),
            "/F");

        if (exitCode != 0)
        {
            throw new InvalidOperationException(output.Trim());
        }
    }

    public static void Unregister()
    {
        if (!IsRegistered())
        {
            return;
        }

        (int exitCode, string output) = RunSchtasks("/Delete", "/TN", TaskName, "/F");
        if (exitCode != 0)
        {
            throw new InvalidOperationException(output.Trim());
        }
    }

    private static (int ExitCode, string Output) RunSchtasks(params string[] arguments)
    {
        ProcessStartInfo info = new("schtasks.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = TextEncodings.Ansi,
            StandardErrorEncoding = TextEncodings.Ansi,
        };

        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(info)
            ?? throw new InvalidOperationException("无法启动 schtasks.exe。");

        string stdout = process.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        process.WaitForExit(15000);

        return (process.HasExited ? process.ExitCode : -1, stdout + stderr);
    }
}
