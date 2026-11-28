using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace BootAssistant.Scheduling;

public static class SchedulerErrorMapper
{
    public const int HResultAccessDenied = unchecked((int)0x80070005);
    public const int HResultFileNotFound = unchecked((int)0x80070002);
    public const int HResultPathNotFound = unchecked((int)0x80070003);
    public const int HResultPathTooLong = unchecked((int)0x800700CE);
    public const int HResultInvalidName = unchecked((int)0x8007007B);
    public const int HResultServiceNotRunning = unchecked((int)0x80041315);
    public const int HResultMalformedXml = unchecked((int)0x8004131A);
    public const int Win32ErrorCancelled = 1223;

    public static bool IsCurrentProcessElevated()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        WindowsPrincipal principal = new(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static bool IsAccessDenied(Exception ex) =>
        ex is UnauthorizedAccessException ||
        (ex is COMException com && com.HResult == HResultAccessDenied);

    public static bool IsUserCancelledUac(Exception ex) =>
        ex is Win32Exception w32 && w32.NativeErrorCode == Win32ErrorCancelled;

    public static string FormatFriendlyMessage(Exception ex, bool isEnglish)
    {
        if (ex is Win32Exception w32 && w32.NativeErrorCode == Win32ErrorCancelled)
        {
            return isEnglish
                ? "UAC Administrator prompt was cancelled."
                : "已取消 UAC 管理员权限授权。";
        }

        int hr = ex.HResult;
        return hr switch
        {
            HResultAccessDenied => isEnglish
                ? "Access denied by Windows Task Scheduler. Administrator privileges are required for this trigger or principal."
                : "权限不足：Windows 计划任务拒绝访问，该触发器或运行级别需要管理员权限。",
            HResultPathTooLong => isEnglish
                ? "The task name or executable path is too long for Windows Task Scheduler."
                : "任务名称或程序路径过长，超出 Windows 计划任务限制。",
            HResultInvalidName => isEnglish
                ? "The task name contains characters rejected by Windows Task Scheduler."
                : "任务名称包含计划任务不允许的特殊字符。",
            HResultServiceNotRunning => isEnglish
                ? "The Windows Task Scheduler service (Schedule) is not running."
                : "Windows Task Scheduler（计划任务）系统服务未启动。",
            HResultMalformedXml => isEnglish
                ? $"Task Scheduler rejected the generated task XML ({ex.Message})."
                : $"计划任务拒绝了任务配置 XML（{ex.Message}）。",
            _ => isEnglish
                ? $"Task Scheduler error (0x{hr:X8}): {ex.Message}"
                : $"计划任务操作失败（0x{hr:X8}）：{ex.Message}",
        };
    }
}
