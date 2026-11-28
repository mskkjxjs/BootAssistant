# Boot Assistant 2.0

> A modern, portable Windows automation & program/script scheduler GUI — zero console flashes, 4-mode window control, full execution observability, and rich event/Cron triggers.  
> Full **简体中文 / English** live UI switching without restart.

[简体中文](README.md) | **English**

---

## Overview

**Boot Assistant 2.0** is a ground-up rewrite built with **.NET 10 + Avalonia 12 + FluentAvalonia 3**.

It replaces v1's `mshta` / `VBScript` workarounds, generated `.bat` wrappers, `ping` delays, and `HKCU\Run` registry entries with a clean modern architecture: **Configuration as Single Source of Truth + Per-Task Windows Scheduled Tasks + Windowless Native AOT Runner**.

```mermaid
flowchart LR
    GUI["BootAssistant.exe (Avalonia 12 GUI)"] -->|"Atomic R/W"| CFG["data/config.json"]
    GUI -->|"COM API Sync & Diff"| TS["Windows Task Scheduler \\BootAssistant\\*"]
    TS -->|"Triggers: Runner.exe run --id <id>"| RUN["BootAssistant.Runner.exe (WinExe, Native AOT)"]
    RUN -->|"Reads Task Spec"| CFG
    RUN -->|"Windowless Host + Dynamic Window Mode + Job Object"| P[".ps1 / .bat / .py / .js / .vbs / .exe"]
    RUN -->|"Streams Logs"| LOG["data/history.db (SQLite WAL) + data/logs/*.log"]
    GUI -->|"Queries Stats & Logs"| LOG
```

## Key Features

- **Zero Console Flashes & 4-Mode Window Control**
  - Powered by a dedicated `WinExe` launcher (`BootAssistant.Runner.exe`) so console interpreters never flash a black window.
  - Built-in **Hidden / Minimized / Normal Window / Maximized** window modes — switchable anytime from the **Tasks** right-click context menu or Task Editor, working seamlessly for both direct `.exe` tasks and template-generated app launchers.
- **Independent Multi-Trigger Scheduling per Task**
  - **Event Triggers**: At User Logon, At System Startup/Boot (on-demand UAC), On Workstation Unlock (on-demand UAC), When Computer Is Idle, and On Network Connected (`Microsoft-Windows-NetworkProfile/Operational` Event ID 10000 with optional SSID/profile filter).
  - **Calendar & Time Triggers**: One-time, Repeat every N minutes/hours, Daily, Weekly (multi-day), and Monthly (specific days or last day of month), with configurable delay and random delay.
  - **Full Cron Expressions**: Powered by `Cronos` with automatic rolling reschedule on execution, supporting both 5-field and 6-field (with seconds) Cron syntax plus live upcoming 5-run previews.
- **Multi-Language Scripts & Smart Diagnostics**
  - Supports `.ps1` (Windows PowerShell 5.1 / PowerShell 7+), `.bat` / `.cmd`, `.py` / `.pyw`, `.js` (Node.js / WSH), `.vbs`, `.exe`, and custom interpreter templates.
  - Auto-probes installed interpreters, extracts leading script comments as descriptions, and warns when Windows PowerShell 5.1 is paired with UTF-8-without-BOM scripts containing non-ASCII characters.
- **Safe Process-Tree Lifecycle & Concurrency**
  - Uses a Win32 **Job Object** to terminate the entire descendant process tree on timeout or `StopExisting` cancellation, while cleanly detaching on normal exit so desktop apps intentionally launched by scripts keep running.
  - Supports Ignore New, Queue, Parallel, and Terminate Existing multi-instance policies.
- **Execution History & Highlighted Log Viewer**
  - Records every run in SQLite (`WAL` mode) and streams real-time `stdout` / `stderr` (auto-detecting UTF-8 vs OEM console code pages).
  - Features a monospace log viewer with **red `stderr` highlighting**, stderr-only filter, keyword search, clipboard copy/export, and per-task success rate & duration mini-trends.
- **Built-in & Custom Template Library**
  - Includes 6 built-in templates: **Hide Process Window**, **Delayed / Minimized App Launch** (with file browser & window mode selector), **Run After Internet Reachable**, **Clean Temp Files & Recycle Bin**, **Map Network Drive**, and **Scheduled Directory Backup** (`robocopy`).
  - Save any existing task as a reusable custom template under `data\templates\`.
- **100% Portable Data Layout**
  - Everything lives inside `data\` next to the executable (`config.json`, `history.db`, `logs\`, `scripts\`, `templates\`) — nothing written to `%AppData%` or `HKCU\Run`.
  - Automatically detects moved portable folders on startup with **One-Click Sync & Repair**, and provides **Remove All Windows Scheduled Tasks** in Settings before deleting the folder.
- **Modern Fluent Bilingual UI**
  - Light / Dark / System theme with Windows 11 Mica backdrop (solid fallback on Windows 10), instant `简体中文` / `English` switching without restart, drag-and-drop file creation, batch multi-select operations, collapsible groups, and colored tags.

## Quick Start (Portable Release)

1. Download `BootAssistant-v2.0.0-win-x64.zip` from [Releases](https://github.com/mskkjxjs/BootAssistant/releases).
2. Extract to any user-writable directory (e.g. `D:\Tools\BootAssistant` — no .NET runtime installation required):

```text
BootAssistant/
├─ BootAssistant.exe          # Modern Avalonia 12 GUI (self-contained single-file)
├─ BootAssistant.Runner.exe   # Windowless task runner (Native AOT)
└─ data/
   ├─ config.json             # Single source of truth: settings, groups, tags, tasks
   ├─ history.db              # SQLite execution history (WAL mode)
   ├─ app.log                 # Application diagnostic log
   ├─ logs/<taskId>/*.log     # Full stdout/stderr logs per run
   ├─ scripts/                # Managed & template-generated scripts (relative paths)
   └─ templates/              # Custom user templates
```

3. Launch `BootAssistant.exe`, click **New Task** (or drag & drop a script/exe into the window, or pick from **Templates**), and click **Save & Sync**.

## Building from Source

### Prerequisites

- Windows 10 (1809+) or Windows 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- *(Optional)* Visual Studio C++ Build Tools — only needed when publishing `BootAssistant.Runner` locally with `-p:EnableRunnerAot=true`

### Commands

```powershell
git clone https://github.com/mskkjxjs/BootAssistant.git
cd BootAssistant

# Run all unit & Task Scheduler integration tests
dotnet test BootAssistant.sln

# Launch the GUI in development
dotnet run --project src/BootAssistant.App

# Publish self-contained portable binaries
dotnet publish src/BootAssistant.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
dotnet publish src/BootAssistant.Runner -c Release -r win-x64 -p:EnableRunnerAot=true -o publish
```

## FAQ

**Q: Does Boot Assistant require Administrator privileges?**  
No for everyday use. Logon (current user), Interval, Daily/Weekly/Monthly, Cron, Idle, and Network Connected triggers register and run under your interactive user token without storing passwords. UAC elevation is requested on demand *only* when saving a task that uses System Boot, Workstation Unlock, or "Run with highest privileges" — keeping the GUI non-elevated so Explorer drag-and-drop always works.

**Q: How do I change the window mode of an app added from the Delayed/Minimized App Launch template?**  
In the **Tasks** page, right-click the task → **Window Mode** (or click **Edit** and use the **Window Mode** dropdown on the General tab) to switch between *Hidden*, *Minimized*, *Normal Window*, and *Maximized* at any time without editing the script.

**Q: What happens if I move the portable folder to another path or drive?**  
Open `BootAssistant.exe` from its new location — a top banner automatically detects the path change and lets you click **Sync & Repair Now** to update all scheduled task paths in one click.

**Q: How do I cleanly uninstall before deleting the portable folder?**  
Go to **Settings → Portable Maintenance & Cleanup → Remove All Windows Scheduled Tasks**, confirm removal of `\BootAssistant\*`, and delete the folder.

## License

Released under the [MIT License](LICENSE). Copyright (c) 2026 mskkjxjs.
