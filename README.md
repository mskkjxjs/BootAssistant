# 开机助手

一个基于 **Avalonia / .NET 8** 的 Windows 桌面小工具，用来管理 `Task` 目录下的两个批处理文件：

| 文件        | 作用                                   |
| ----------- | -------------------------------------- |
| `Login.bat` | 登录启动时运行指定的 PowerShell 脚本   |
| `Cron.bat`  | 定时运行时执行指定的 PowerShell 脚本   |

程序负责把 `Task` 目录下的 `*.ps1` 关联进这两个 bat，并且能反向读取 bat，识别当前都关联了哪些脚本。

## Task 目录在哪里

**`Task` 目录固定与 `开机助手.exe` 位于同一个目录**，其中存放两个 bat 和你自己写的 `.ps1`：

```
<exe 所在目录>/
├─ 开机助手.exe
└─ Task/
   ├─ Login.bat        ← 程序自动生成
   ├─ Cron.bat         ← 程序自动生成
   ├─ 你的脚本A.ps1     ← 你自己编写
   └─ 你的脚本B.ps1
```

- 程序启动时会自动创建 `Task` 目录，以及缺失的 `Login.bat` / `Cron.bat`。
- 由于两个 bat 都用 `%~dp0` 定位脚本，整个目录（exe + Task）可以随意移动。
- 仓库根目录下的 `Task/` 只是**开发期的模板**：构建时其中的内容会被复制到 exe 同级的 `Task`，
  方便调试时直接看到你的脚本。

## 特性

- 扫描 `Task` 目录下的所有 `*.ps1`，自动读取脚本头部注释作为说明。
- 勾选即可把脚本加入 `Login.bat` / `Cron.bat`，点击「保存并生成 bat」写入文件。
- 「从 bat 读取」可反向解析 bat 现有的关联关系（手工编辑过也能识别）。
- **运行时无黑框**：生成的 bat 会先用 `mshta` 以隐藏窗口重新启动自身，再执行脚本，
  因此双击时最多只闪一下且立刻消失，由程序或计划任务调用时完全不可见。
- **按脚本设置延迟**：在「延迟(秒)」列给任意 ps1 设置延迟，该脚本会在后台等待指定秒数后再启动。
  延迟只作用于这一个脚本，**不会延迟 bat 本身**，也不会拖慢同一 bat 里排在它后面的脚本。
- 可一键「运行」某个脚本或整个 bat，同样静默执行。
- 可选的自动化（都不需要管理员权限）：
  - **开机自启**：把 `Login.bat` 写入 `HKCU\...\Run`（用的是静默命令，登录时不弹黑框）。
  - **定时任务**：用 `schtasks` 注册 `Cron.bat` 每隔 N 分钟运行一次（同样静默）。

## 目录结构

```
开机助手/
├─ 开机助手.sln
├─ src/BootAssistant/      Avalonia 应用源码
│  ├─ Models/              数据模型（脚本项、设置）
│  ├─ Services/            扫描、bat 生成/解析、静默启动、注册表/计划任务
│  ├─ ViewModels/          主窗口视图模型
│  └─ MainWindow.axaml     UI
└─ Task/                   开发期模板，构建时复制到 exe 同级
```

## 构建与运行

```powershell
# 调试运行
dotnet run --project src/BootAssistant

# 发布（框架依赖）
dotnet publish src/BootAssistant -c Release -o publish

# 发布（自包含，目标机无需安装 .NET）
dotnet publish src/BootAssistant -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```

发布完成后，`publish/Task/` 已经和 `开机助手.exe` 在一起，直接把你自己的 `.ps1` 丢进去即可。

## 生成的 bat 长什么样

```bat
@echo off
rem ============================================================
rem  开机助手 - 登录启动 (Login).bat
rem  本文件由“开机助手”自动生成，请勿手动修改。
rem  @assistant:generated
rem  生成时间: 2026-09-11 14:00:00
rem  关联脚本: 1 个
rem ============================================================

rem 首次运行时用 mshta 以隐藏窗口重新启动自身，避免弹出命令行黑框。
if "%~1"=="__assistant_hidden__" goto __assistant_run
mshta vbscript:createobject("wscript.shell").run("cmd /c ""%~f0"" __assistant_hidden__",0)(window.close)
exit /b

:__assistant_run
setlocal
cd /d "%~dp0"

rem @assistant:script=示例脚本.ps1
powershell -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "%~dp0示例脚本.ps1"

rem @assistant:script=延迟脚本.ps1
rem @assistant:delay=30
mshta vbscript:createobject("wscript.shell").run("cmd /c ""%~f0"" __assistant_delay __delay_1",0)(window.close)

endlocal
exit /b

:__delay_1
ping -n 31 127.0.0.1 >nul
powershell -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "%~dp0延迟脚本.ps1"
exit /b
```

- `rem @assistant:script=<文件名>` 是程序用来识别关联关系的标记。
- `rem @assistant:delay=<秒数>` 记录该脚本的延迟。延迟脚本是用 `mshta` 在后台另起一个隐藏进程，
  等够秒数后再执行，所以不会阻塞同一 bat 中的其它脚本，也不会延迟 bat 本身。
  `__assistant_delay __delay_N` 就是让 bat 跳转到对应延迟块的内部参数。
- 若某个 ps1 需要 PowerShell 7，可在界面右上角把「运行环境」切换为 `pwsh.exe` 后重新保存。

## 开机自启是怎么实现的

**不是**把 bat 放进「启动」文件夹，而是写入注册表的用户级启动项：

- 位置：`HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run`
- 值名：`开机助手-Login`
- 值内容是一条 `mshta` 命令：

  ```
  mshta vbscript:createobject("wscript.shell").run("cmd /c ""<exe目录>\Task\Login.bat"" __assistant_hidden__",0)(window.close)
  ```

登录时 Windows 会执行这条 `mshta` 命令，VBScript 的 `run(..., 0)` 以**隐藏窗口**方式启动
`cmd /c Login.bat`，所以不会出现命令行黑框。相比往「启动」文件夹放快捷方式，这种方式：

- 只对当前用户生效，**不需要管理员权限**；
- 可以带上 `__assistant_hidden__` 参数，让 bat 直接进入静默执行分支；
- 取消自启时只需删除该注册表值，不会在磁盘上留下快捷方式。

定时任务（`Cron.bat`）用同样的 `mshta` 命令注册到 Windows 计划任务 `开机助手-Cron`，
按设定的分钟间隔触发，因此也不会周期性弹出黑框。

> 小提示：`Run` 键的值长度有限（约 260 字符），如果 exe 所在路径特别长，建议把程序移到更短的路径下。

## 备注

- bat 文件按系统 ANSI 代码页写入（中文 Windows 为 GBK），这样 cmd 才能正确解析中文路径与文件名；
  若内容无法用 ANSI 表示则自动退化为带 BOM 的 UTF-8。
- 目标框架为 `net8.0-windows`，仅支持 Windows。

## 关于脚本编码

生成的 bat 会调用 `powershell.exe`（Windows PowerShell 5.1）或 `pwsh.exe`（PowerShell 7，界面右上角可切换）。

- **Windows PowerShell 5.1 按系统 ANSI 解析无 BOM 的 ps1**。如果你的脚本里含有中文、并且是以
  「UTF-8 不带 BOM」保存的（VS Code 的常见默认值），5.1 可能会解析出错乱。
  这种情况下请把「运行环境」切换为 `pwsh.exe`，或者用「UTF-8 with BOM」/「ANSI 编码」另存脚本。
- 程序读取脚本头部注释时会自动区分 UTF-8（含无 BOM）与 ANSI，因此列表里的中文说明始终正常。
