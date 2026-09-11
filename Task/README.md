# Task 目录

这个目录与 `BootAssistant.exe` **位于同一级**，把你自己编写的 PowerShell 脚本（`*.ps1`）直接放在这里即可。

> 仓库根目录下的 `Task/` 是开发期模板，构建时会被复制到 exe 输出目录中的 `Task/`；
> 发布后（`publish/Task/`）就与 exe 在一起，直接往里丢脚本即可。

- `Login.bat` —— 由 Boot Assistant 自动生成，登录启动时运行被勾选到「登录启动」的脚本。
- `Cron.bat`  —— 由 Boot Assistant 自动生成，定时任务运行时执行被勾选到「定时任务」的脚本。
- `HideQQLogin.ps1` —— 程序自带的示例脚本，用于隐藏 QQ 登录窗口。

在程序里的「延迟(秒)」列给某个脚本填上秒数后，这个脚本会等够时间再运行；
延迟的是**单个脚本**，不是整个 bat，同目录下的其它脚本不受影响。

请**不要手工修改**这两个 bat 文件：每次在 Boot Assistant 里点击「保存并生成 bat」都会覆盖它们。
（如果你确实覆盖了它们，程序在下次保存前会自动生成一份 `.bak` 备份。）

## 说明文字

脚本开头的注释会显示在程序的「说明」列里，例如：

```powershell
# 同步工作日志到 OneDrive
Write-Host "running"
```

加上这样一行注释，列表里就能一眼看懂每个脚本是做什么的。

## 编码提示

`powershell.exe`（Windows PowerShell 5.1）按系统 ANSI 解析**不带 BOM** 的脚本。
含中文的脚本建议用「UTF-8 with BOM」或「ANSI」保存，或者在工具栏把「运行环境」切换为 `pwsh.exe`。
