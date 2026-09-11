# 隐藏 QQ 登录窗口，让 QQ 在后台静默登录 / Hide the QQ login window so QQ signs in silently
Add-Type @"
using System;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Collections.Generic;

public class HideHelper {
    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private const int SW_HIDE = 0;

    // 接受一个进程名称列表，批量隐藏
    public static void Hide(string[] processNames) {
        foreach (string name in processNames) {
            Process[] processes = Process.GetProcessesByName(name);
            foreach (Process p in processes) {
                if (p.MainWindowHandle != IntPtr.Zero) {
                    ShowWindow(p.MainWindowHandle, SW_HIDE);
                }
            }
        }
    }
}
"@


$targets = @("QQ")
[HideHelper]::Hide($targets)

