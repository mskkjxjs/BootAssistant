# Boot Assistant 2.0（启动与计划助手）

> 现代化、纯绿色便携的 Windows 自动化脚本与程序启动管理器 —— 零命令行黑框、四级窗口模式控制、全链路可观测日志、丰富的事件与 Cron 触发器。  
> 界面完整支持 **简体中文 / English** 无重启即时切换，默认简体中文。

**简体中文** | [English](README.en.md)

---

## 简介

**Boot Assistant 2.0** 是对初代项目的彻底架构重写，基于 **.NET 10 + Avalonia 12 + FluentAvalonia 3** 打造。

2.0 版本彻底告别了旧版的 `mshta` / `VBScript` 注入、自动拼接 `.bat`、`ping` 伪延迟与 `HKCU\Run` 注册表写入，全面升级为 **「以配置为唯一真实来源 + 每任务独立 Windows 计划任务 + Native AOT 无窗口代理启动器」** 的现代化桌面架构。

```mermaid
flowchart LR
    GUI["BootAssistant.exe (Avalonia 12 GUI)"] -->|"原子读写"| CFG["data/config.json"]
    GUI -->|"COM API 注册/差异同步"| TS["Windows 计划任务 \\BootAssistant\\*"]
    TS -->|"触发: Runner.exe run --id <id>"| RUN["BootAssistant.Runner.exe (WinExe, Native AOT)"]
    RUN -->|"读取任务配置"| CFG
    RUN -->|"无黑框启动 + 动态窗口模式 + Job Object"| P[".ps1 / .bat / .py / .js / .vbs / .exe"]
    RUN -->|"实时写入"| LOG["data/history.db (SQLite WAL) + data/logs/*.log"]
    GUI -->|"统计趋势/高亮查看"| LOG
```

## 核心亮点

- **零黑框执行与四级窗口模式控制**
  - 由独立的 `WinExe` 子系统启动器 `BootAssistant.Runner.exe` 代理运行，控制台脚本全程零黑框闪烁。
  - 原生支持 **隐藏无窗口 / 最小化启动 / 正常显示窗口 / 最大化启动** 四种窗口模式；无论是直接添加 `.exe` 还是通过模板添加的程序，均可在 **「任务管理」右键菜单或任务编辑器** 中随时一键修改窗口模式。
- **每任务独立的多触发器组合**
  - **系统事件触发**：用户登录时、系统开机启动时（按需 UAC）、工作站解锁时（按需 UAC）、计算机空闲时、网络连接成功时（订阅 `NetworkProfile` Event ID 10000，支持按 Wi-Fi / 网络名过滤）。
  - **时间与日历触发**：一次性、每隔 N 分钟/小时重复、每日、每周（多选星期）、每月（指定日期或月末最后一天），均支持延迟与随机延迟。
  - **完整 Cron 表达式**：基于 `Cronos` 动态滚动续期，支持标准 5 段与带秒 6 段 Cron，编辑器实时展示自然语言说明与 **接下来 5 次运行时间预览**。
- **多脚本语言支持与智能排雷**
  - 开箱支持 `.ps1`（可选 Windows PowerShell 5.1 或 PowerShell 7+）、`.bat` / `.cmd`、`.py` / `.pyw`、`.js`（Node.js / WSH）、`.vbs`、`.exe` 及自定义解释器模板。
  - 自动探测本机已安装解释器路径；自动提取脚本头部注释作为说明；智能检测 **「PowerShell 5.1 + 无 BOM UTF-8 中文脚本」** 乱码隐患并给出内联告警。
- **安全可靠的生命周期管理**
  - 采用 Windows **Job Object** 管控执行超时：任务**超时或被强杀**时自动终止整棵子孙进程树；任务**正常退出**时自动放行脚本故意拉起的后台桌面程序（如登录助手、自动化工具），绝不误杀。
  - 支持忽略新实例（防重入）、排队依次运行、并行同时运行、终止旧实例并启动新实例四种多实例并发策略。
- **全链路运行历史与高亮日志查看器**
  - 采用 SQLite `WAL` 模式记录每次触发来源、起止时间、耗时与退出码；实时捕获 `stdout` / `stderr`（自动区分 UTF-8 与系统 OEM 代码页）。
  - 运行历史页提供等宽日志查看器、**`stderr` 红色高亮**、仅看错误开关、关键词过滤、一键复制/导出及单任务成功率与耗时微趋势图。
- **内置实用模板库与自定义模板**
  - 内置 6 款高频模板：**隐藏指定进程的窗口**（如静默隐藏 QQ 登录框）、**延迟 / 最小化启动程序**（带文件浏览选程序按钮）、**等待网络连通后执行**、**定期清理临时文件与回收站**、**自动映射网络驱动器**、**定时增量备份目录**（`robocopy`）。
  - 支持在任务列表中将任意现有任务 **「另存为模板」** 到 `data\templates\` 复用。
- **100% 纯便携绿色设计**
  - 所有配置、历史数据库、日志与托管脚本统一存放在程序同级 `data\` 目录，不写注册表启动项、不污染 `%AppData%`。
  - 支持将外部脚本一键复制到 `data\scripts\` 并存为相对路径；支持直接拖拽文件进入窗口新建任务。
  - **目录移动自动感知**：移动程序文件夹后打开界面会自动识别计划任务路径漂移，提供 **「一键同步修复」**；删除程序文件夹前可在设置页 **「一键移除所有 Windows 计划任务」**。
- **Fluent 现代化双语界面**
  - 基于 Avalonia 12 + FluentAvalonia 3，支持浅色 / 深色 / 跟随系统主题（Windows 11 自动启用 Mica 云母材质，Windows 10 自动降级纯色），支持列表视图与可折叠分组卡片视图、多选批量操作与彩色标签管理。

## 快速上手（便携版）

1. 前往 [Releases](https://github.com/mskkjxjs/BootAssistant/releases) 下载最新 `BootAssistant-v2.0.0-win-x64.zip`。
2. 解压到任意普通用户可写目录（如 `D:\Tools\BootAssistant`，无需安装 .NET 运行时）：

```text
BootAssistant/
├─ BootAssistant.exe          # 现代化图形管理界面（单文件自包含）
├─ BootAssistant.Runner.exe   # 无窗口任务代理启动器（Native AOT）
└─ data/
   ├─ config.json             # 唯一真实来源：全局设置、分组、标签与任务定义
   ├─ history.db              # SQLite 运行历史记录库（WAL 模式）
   ├─ app.log                 # 程序自身诊断日志
   ├─ logs/<taskId>/*.log     # 每次运行的完整 stdout/stderr 日志
   ├─ scripts/                # 托管脚本与模板生成的脚本目录（相对路径）
   └─ templates/              # 用户自定义模板目录
```

3. 双击运行 `BootAssistant.exe`，点击右上角 **「新建任务」**（或直接把脚本/程序拖入窗口，或从左侧 **「模板库」** 一键生成），点击 **「保存并同步」** 即可自动注册到 Windows 计划任务 `\BootAssistant\` 目录。

## 从源码构建

### 环境要求

- Windows 10 (1809+) 或 Windows 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- （可选）Visual Studio C++ 生成工具：仅在本地发布 `BootAssistant.Runner` 开启 `-p:EnableRunnerAot=true` Native AOT 时需要

### 常用命令

```powershell
git clone https://github.com/mskkjxjs/BootAssistant.git
cd BootAssistant

# 运行全部单元测试与计划任务集成测试
dotnet test BootAssistant.sln

# 开发调试运行图形界面
dotnet run --project src/BootAssistant.App

# 发布自包含单文件便携包
dotnet publish src/BootAssistant.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
dotnet publish src/BootAssistant.Runner -c Release -r win-x64 -p:EnableRunnerAot=true -o publish
```

## 常见问题（FAQ）

**Q：程序日常使用需要管理员权限吗？**  
不需要。当前用户的登录、定时、日/周/月、Cron、空闲、网络连接触发器均以当前用户的交互式会话（`InteractiveToken`）免密码注册与运行。仅当你主动添加了「系统开机启动」「工作站解锁」触发器或勾选「以管理员最高权限运行」时，保存该任务会按需弹出一次 UAC 授权，主界面保持普通权限，不影响资源管理器拖拽文件。

**Q：通过「延迟 / 最小化启动程序」模板添加的程序，怎么改成正常弹出窗口或隐藏？**  
在 **「任务管理」** 页面直接右键点击该任务 → 选择 **「修改窗口模式」**（或在点击「编辑」后于常规设置页修改「窗口显示模式」下拉框），切换为「正常显示窗口」「最小化启动」「隐藏无窗口」或「最大化启动」即可立即生效，无需手工修改脚本。

**Q：移动了整个便携版文件夹怎么办？**  
在移动后的新位置打开 `BootAssistant.exe`，顶部黄色横幅会自动提示检测到路径变化，点击 **「一键同步修复」** 即可自动更新全部 Windows 计划任务路径。

**Q：删除便携版文件夹前如何彻底清理？**  
进入 **「设置 → 便携维护与卸载清理 → 移除所有 Windows 计划任务」** 确认清理后，直接删除整个文件夹即可，系统零残留。

**Q：杀毒软件或 SmartScreen 弹出未知发布者提示？**  
开源便携版未附加商业代码签名证书，且启动器需调用计划任务 COM 接口与子进程管理 API。核对官方 GitHub Releases 下载来源或自行编译后放行即可。

## 许可证

本项目基于 [MIT License](LICENSE) 开源，Copyright (c) 2026 mskkjxjs。
