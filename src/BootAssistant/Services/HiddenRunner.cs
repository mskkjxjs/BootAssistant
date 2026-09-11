using System.Diagnostics;

namespace BootAssistant.Services;

/// <summary>以隐藏窗口方式启动 bat / PowerShell，避免出现命令行黑框。</summary>
public static class HiddenRunner
{
    /// <summary>直接执行 bat 的隐藏分支（跳过 mshta 自重启步骤）。</summary>
    public static void StartBat(string batPath)
    {
        ProcessStartInfo info = new("cmd.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(batPath) ?? Environment.CurrentDirectory,
            Arguments = "/c \"\"" + batPath + "\" " + BatchFileService.HiddenMarker + "\"",
        };

        Process.Start(info);
    }

    /// <summary>运行单个 ps1 脚本（隐藏窗口）。</summary>
    public static void StartPowerShell(string powerShell, string scriptPath)
    {
        ProcessStartInfo info = new(powerShell)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(scriptPath) ?? Environment.CurrentDirectory,
        };

        info.ArgumentList.Add("-NoProfile");
        info.ArgumentList.Add("-ExecutionPolicy");
        info.ArgumentList.Add("Bypass");
        info.ArgumentList.Add("-WindowStyle");
        info.ArgumentList.Add("Hidden");
        info.ArgumentList.Add("-File");
        info.ArgumentList.Add(scriptPath);

        Process.Start(info);
    }
}
