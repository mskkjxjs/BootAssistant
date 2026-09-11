using Microsoft.Win32;

namespace BootAssistant.Services;

/// <summary>
/// 通过 HKCU 的 Run 启动项实现开机自启。
/// 启动项写入的是一条 mshta 命令，可在登录时静默运行 Login.bat，不弹出命令行黑框。
/// </summary>
public static class AutoStartService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "BootAssistant-Login";

    /// <summary>构造无窗口运行 bat 的命令行（供注册表与计划任务共用）。</summary>
    public static string BuildHiddenCommand(string batPath)
        => "mshta vbscript:createobject(\"wscript.shell\").run(\"cmd /c \"\"" +
           batPath +
           "\"\" " + BatchFileService.HiddenMarker + "\",0)(window.close)";

    public static bool IsEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) is string value && value.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    public static void Enable(string batPath)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true)
            ?? throw new InvalidOperationException("无法打开注册表启动项（HKCU\\...\\Run）。");
        key.SetValue(ValueName, BuildHiddenCommand(batPath), RegistryValueKind.String);
    }

    public static void Disable()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        key?.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
