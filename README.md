# 开机助手 (BootAssistant)

> 用图形界面管理「登录时 / 定时」要运行的 PowerShell 脚本，全程不弹命令行黑框。

**简体中文** | [English](README.en.md)

---

## 简介

**开机助手** 是一个基于 **Avalonia 12 / .NET 8** 的 Windows 桌面小工具。

它管理的不是脚本本身，而是 `Task` 目录下两个 bat 文件里 **「要运行哪些 ps1」的关联关系**：

| 文件 | 触发时机 |
| --- | --- |
| `Login.bat` | 登录 Windows 时运行 |
| `Cron.bat` | 按设定的时间间隔重复运行 |

你只需要把写好的 `.ps1` 放进 `Task` 目录，在界面里勾选、需要时填一个延迟秒数，然后点「保存并生成 bat」——
剩下的事情交给程序。程序也能反过来读取 bat，还原出当前的关联关系。

> 程序内部命名与仓库名为英文 `BootAssistant`，界面与生成的 bat 注释保留中文名称「开机助手」。

## 功能特性

- 自动扫描 `Task` 目录下的所有 `*.ps1`，并读取脚本头部注释作为列表中的「说明」。
- 勾选即可把脚本加入 `Login.bat` / `Cron.bat`，一键「保存并生成 bat」写入文件。
- **从 bat 读取**：反向解析 bat 现有的关联关系，即使手工编辑过也能识别。
- **运行时无黑框**：生成的 bat 会先用 `mshta` 以隐藏窗口重新启动自身，再执行脚本；
  被程序或计划任务调用时完全不可见，手动双击也最多闪一下。
- **按脚本设置延迟**：「延迟(秒)」列可以给单个脚本设置延迟（0 ~ 86400 秒，0 表示立即）。
  延迟的是**这一个脚本**，不会延迟 bat 本身，也不会拖慢同一 bat 里排在它后面的脚本。
- 可一键「运行」某个脚本或整个 bat，同样是静默执行。
- 可选的自动化开关（**都不需要管理员权限**）：
  - **开机自启**：把 `Login.bat` 写入 `HKCU\...\Run`，采用静默命令，登录时不弹黑框。
  - **定时任务**：用 `schtasks` 注册 `Cron.bat`，每隔 N 分钟运行一次，同样静默。

## 快速开始

### 环境要求

- Windows 10 / 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)（仅构建时需要）

### 构建与运行

```powershell
git clone https://github.com/mskkjxjs/BootAssistant.git
cd BootAssistant

# 调试运行
dotnet run --project src/BootAssistant
```

### 发布

```powershell
# 框架依赖（目标机需要安装 .NET 8 运行时）
dotnet publish src/BootAssistant -c Release -o publish

# 自包含单文件（目标机无需安装 .NET）
dotnet publish src/BootAssistant -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```

发布完成后，`publish/Task/` 已经和 `BootAssistant.exe` 放在一起，直接把你自己的 `.ps1` 丢进去即可。

## 目录结构

```
BootAssistant/
├─ BootAssistant.sln
├─ README.md               本文件（中文）
├─ README.en.md            English readme
├─ src/BootAssistant/      Avalonia 应用源码
│  ├─ Models/              数据模型（脚本项、设置）
│  ├─ Services/            扫描、bat 生成/解析、静默启动、注册表 / 计划任务
│  ├─ ViewModels/          主窗口视图模型
│  └─ MainWindow.axaml     界面
└─ Task/                   开发期模板，构建时会复制到 exe 同级
```

## Task 目录在哪里

**`Task` 目录固定与 `BootAssistant.exe` 位于同一级**，里面存放两个 bat 和你自己写的 `.ps1`：

```
<exe 所在目录>/
├─ BootAssistant.exe
└─ Task/
   ├─ Login.bat        ← 程序自动生成
   ├─ Cron.bat         ← 程序自动生成
   ├─ 你的脚本A.ps1     ← 你自己编写
   └─ 你的脚本B.ps1
```

- 程序启动时会自动创建 `Task` 目录，以及缺失的 `Login.bat` / `Cron.bat`。
- 两个 bat 都用 `%~dp0` 定位脚本，所以整个目录（exe + Task）可以随意移动。
- 仓库根目录下的 `Task/` 只是**开发期模板**，构建时其中的内容会被复制到 exe 同级的 `Task`，
  方便调试时直接看到你的脚本。

## 生成的 bat 长什么样

```bat
@echo off
rem ============================================================
rem  开机助手 - 登录启动 (Login).bat
rem  本文件由“开机助手”自动生成，请勿手动修改。
rem  @assistant:generated
rem  生成时间: 2026-09-11 14:00:00
rem  关联脚本: 2 个
rem ============================================================

rem 首次运行时用 mshta 以隐藏窗口重新启动自身，避免弹出命令行黑框。
if "%~1"=="__assistant_hidden__" goto __assistant_run
if "%~1"=="__assistant_delay" goto %~2
mshta vbscript:createobject("wscript.shell").run("cmd /c ""%~f0"" __assistant_hidden__",0)(window.close)
exit /b

:__assistant_run
setlocal
cd /d "%~dp0"

rem @assistant:script=示例脚本.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "%~dp0示例脚本.ps1"

rem @assistant:script=延迟脚本.ps1
rem @assistant:delay=30
mshta vbscript:createobject("wscript.shell").run("cmd /c ""%~f0"" __assistant_delay __delay_1",0)(window.close)

endlocal
exit /b

:__delay_1
ping -n 31 127.0.0.1 >nul
powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "%~dp0延迟脚本.ps1"
exit /b
```

几个关键点：

- `rem @assistant:script=<文件名>` 是程序用来识别「这个 bat 关联了哪些脚本」的标记。
- `rem @assistant:delay=<秒数>` 记录该脚本的延迟，程序读 bat 时据此还原界面上的数值。
- 若某个脚本需要 PowerShell 7，可在界面右上角把「运行环境」切换为 `pwsh.exe` 后重新保存。
- bat 按系统 ANSI 代码页写入（中文 Windows 为 GBK），这样 cmd 才能正确解析中文路径与文件名。

## 延迟启动是怎么实现的

延迟**不是** `timeout` 或 `ping` 卡住整个 bat——那样会让排在后面的脚本一起等着。

实际做法是：遇到带延迟的脚本时，bat 用 `mshta` 在后台另起一个**隐藏进程**重新调用自己，
并用 `__assistant_delay __delay_N` 两个参数告诉它「跳转到第 N 个延迟块」：

```bat
mshta vbscript:createobject("wscript.shell").run("cmd /c ""%~f0"" __assistant_delay __delay_1",0)(window.close)
```

新进程在 `:__delay_N` 里用 `ping -n <秒数+1> 127.0.0.1 >nul` 等待（比 `timeout` 更适合无窗口环境），
等够时间再执行这个脚本。因此：

- 主 bat 立刻继续往下跑，其它脚本不受影响；
- 每个延迟脚本各占一个独立进程，互不干扰；
- 整个等待过程没有窗口。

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

定时任务（`Cron.bat`）则用同样的 `mshta` 命令注册到 Windows 计划任务 `开机助手-Cron`，
按设定的分钟间隔触发，因此也不会周期性弹出黑框。

> 小提示：`Run` 键的值长度有限（约 260 字符），如果 exe 所在路径特别长，建议把程序移到更短的路径下。

## 脚本编码注意事项

生成的 bat 会调用 `powershell.exe`（Windows PowerShell 5.1）或 `pwsh.exe`（PowerShell 7，界面右上角可切换）。

- **Windows PowerShell 5.1 按系统 ANSI 解析无 BOM 的 ps1**。如果你的脚本里含有中文、
  并且是以「UTF-8 不带 BOM」保存的（VS Code 的常见默认值），5.1 可能会解析出错乱。
  这种情况请把「运行环境」切换为 `pwsh.exe`，或者把脚本另存为「UTF-8 with BOM」/「ANSI 编码」。
- 程序读取脚本头部注释时会自动区分 UTF-8（含无 BOM）与 ANSI，因此列表里的中文说明始终正常显示。

## 常见问题

**Q：勾选后没有生效？**
需要点「保存并生成 bat」才会真正写入文件。列表有改动时窗口会提示未保存。

**Q：我手工改过 bat，会被覆盖吗？**
会。程序在覆盖前若发现该 bat 不是自己生成的，会先备份一份 `*.bak.时间戳`。

**Q：脚本里能用中文路径吗？**
可以。bat 按系统 ANSI 写入，且全部使用 `%~dp0` 相对定位。

**Q：为什么延迟用 `ping` 而不是 `timeout`？**
`timeout` 在没有控制台窗口时会直接报错退出，`ping` 在隐藏进程里也能正常等待。

## 已知限制

- 仅支持 Windows，目标框架为 `net8.0-windows`。
- 延迟等待期间没有界面提示，属于「发出后不管」的静默执行。
- `Cron.bat` 的最小间隔为 1 分钟（受 Windows 计划任务限制）。