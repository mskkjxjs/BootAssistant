using System.Text;
using System.Text.Json;
using BootAssistant.Core.Models;

namespace BootAssistant.Core.Services;

/// <summary>
/// Provides 6 built-in script templates and loads/saves user custom templates in <c>data/templates/</c>.
/// Renders parameterized scripts into <c>data/scripts/</c> with UTF-8 BOM for PowerShell 5.1 compatibility.
/// </summary>
public sealed class TemplateService
{
    private readonly PortablePaths _paths;

    public TemplateService(PortablePaths paths)
    {
        _paths = paths;
    }

    public IReadOnlyList<ScriptTemplate> LoadAll()
    {
        List<ScriptTemplate> list = CreateBuiltInTemplates();
        if (Directory.Exists(_paths.TemplatesDirectory))
        {
            foreach (string subDir in Directory.EnumerateDirectories(_paths.TemplatesDirectory))
            {
                string jsonPath = Path.Combine(subDir, "template.json");
                if (!File.Exists(jsonPath))
                {
                    continue;
                }

                try
                {
                    string json = File.ReadAllText(jsonPath, Encoding.UTF8);
                    ScriptTemplate? tpl = JsonSerializer.Deserialize(json, CoreJsonContext.Default.ScriptTemplate);
                    if (tpl is null)
                    {
                        continue;
                    }

                    string scriptFile = Path.Combine(subDir, tpl.ScriptFileName);
                    if (File.Exists(scriptFile))
                    {
                        tpl.ScriptContent = TextEncodings.ReadAuto(scriptFile);
                        tpl.IsBuiltIn = false;
                        list.Add(tpl);
                    }
                }
                catch
                {
                    // Skip invalid custom template
                }
            }
        }

        return list;
    }

    /// <summary>
    /// Renders a template with parameter values, writes the generated script to <c>data/scripts/</c>,
    /// and returns a pre-filled <see cref="TaskDefinition"/> ready for the Task Editor.
    /// </summary>
    public TaskDefinition MaterializeTemplate(
        ScriptTemplate template,
        IReadOnlyDictionary<string, string> parameterValues,
        string desiredTaskName,
        int delaySeconds,
        bool isEnglish)
    {
        _paths.EnsureDirectories();

        int effectiveDelay = Math.Max(0, delaySeconds);
        string rendered = template.ScriptContent;
        foreach (TemplateParameter param in template.Parameters)
        {
            string val = parameterValues.TryGetValue(param.Key, out string? userVal) && userVal is not null
                ? userVal
                : param.DefaultValue;
            rendered = rendered.Replace("{{" + param.Key + "}}", val, StringComparison.Ordinal);
        }

        string ext = string.IsNullOrWhiteSpace(template.ScriptExtension)
            ? Path.GetExtension(template.ScriptFileName)
            : template.ScriptExtension;
        if (!ext.StartsWith('.'))
        {
            ext = "." + ext;
        }

        if (ext.Equals(".ps1", StringComparison.OrdinalIgnoreCase))
        {
            rendered = Ps1DelaySynchronizer.ApplyDelayBlockToContent(rendered, effectiveDelay);
        }

        string safeBaseName = PortablePaths.SanitizeFileSegment(
            string.IsNullOrWhiteSpace(desiredTaskName) ? template.GetDisplayName(isEnglish) : desiredTaskName);
        string fileName = $"{safeBaseName}{ext}";
        string targetPath = Path.Combine(_paths.ScriptsDirectory, fileName);
        int suffix = 2;
        while (File.Exists(targetPath))
        {
            targetPath = Path.Combine(_paths.ScriptsDirectory, $"{safeBaseName}_{suffix++}{ext}");
        }

        // Write PowerShell scripts with UTF-8 BOM so both PowerShell 5.1 and 7+ read Chinese comments/strings cleanly
        bool emitBom = ext.Equals(".ps1", StringComparison.OrdinalIgnoreCase);
        File.WriteAllText(targetPath, rendered, new UTF8Encoding(encoderShouldEmitUTF8Identifier: emitBom));

        string portableScriptPath = _paths.ToPortablePath(targetPath, forceRelative: true);
        List<TriggerDefinition> clonedTriggers = template.RecommendedTriggers
            .Select(CloneTrigger)
            .ToList();
        foreach (TriggerDefinition trig in clonedTriggers)
        {
            trig.DelaySeconds = 0;
        }

        TaskWindowStyle resolvedWindowStyle = template.RecommendedWindowStyle;
        if (parameterValues.TryGetValue("WindowStyle", out string? rawWs) &&
            Enum.TryParse(rawWs, ignoreCase: true, out TaskWindowStyle parsedWs))
        {
            resolvedWindowStyle = parsedWs;
        }
        else if (!template.RecommendedHideWindow && resolvedWindowStyle == TaskWindowStyle.Hidden)
        {
            resolvedWindowStyle = TaskWindowStyle.Normal;
        }

        return new TaskDefinition
        {
            Name = string.IsNullOrWhiteSpace(desiredTaskName) ? template.GetDisplayName(isEnglish) : desiredTaskName,
            Description = template.GetDisplayDescription(isEnglish),
            ScriptPath = portableScriptPath,
            DelaySeconds = effectiveDelay,
            ScriptType = ScriptType.Auto,
            Options = new TaskExecutionOptions
            {
                WindowStyle = resolvedWindowStyle,
            },
            Triggers = clonedTriggers,
        };
    }

    public ScriptTemplate SaveTaskAsTemplate(
        TaskDefinition task,
        string templateName,
        string templateDescription,
        string category)
    {
        _paths.EnsureDirectories();
        string fullScriptPath = _paths.ResolvePath(task.ScriptPath);
        if (!File.Exists(fullScriptPath))
        {
            throw new FileNotFoundException("Script file not found.", fullScriptPath);
        }

        string ext = Path.GetExtension(fullScriptPath);
        string id = Guid.NewGuid().ToString("N")[..8];
        string folderName = $"{PortablePaths.SanitizeFileSegment(templateName)}_{id}";
        string folderPath = Path.Combine(_paths.TemplatesDirectory, folderName);
        Directory.CreateDirectory(folderPath);

        string scriptFileName = $"template{ext}";
        string scriptContent = Ps1DelaySynchronizer.IsPowerShellScriptPath(fullScriptPath)
            ? Ps1DelaySynchronizer.ApplyDelayBlockToContent(TextEncodings.ReadAuto(fullScriptPath), 0)
            : TextEncodings.ReadAuto(fullScriptPath);

        ScriptTemplate tpl = new()
        {
            Id = id,
            Name = templateName,
            NameEn = templateName,
            Description = templateDescription,
            DescriptionEn = templateDescription,
            Category = string.IsNullOrWhiteSpace(category) ? "自定义" : category,
            CategoryEn = string.IsNullOrWhiteSpace(category) ? "Custom" : category,
            ScriptFileName = scriptFileName,
            ScriptExtension = ext,
            RecommendedDelaySeconds = task.DelaySeconds,
            RecommendedTriggers = task.Triggers.Select(CloneTrigger).ToList(),
            RecommendedHideWindow = task.Options.HideWindow,
            RecommendedWindowStyle = task.Options.WindowStyle,
            ScriptContent = scriptContent,
            IsBuiltIn = false,
        };

        string json = JsonSerializer.Serialize(tpl, CoreJsonContext.Default.ScriptTemplate);
        File.WriteAllText(Path.Combine(folderPath, "template.json"), json, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(folderPath, scriptFileName), scriptContent, new UTF8Encoding(ext.Equals(".ps1", StringComparison.OrdinalIgnoreCase)));

        return tpl;
    }

    private static TriggerDefinition CloneTrigger(TriggerDefinition src)
    {
        string json = JsonSerializer.Serialize(src, CoreJsonContext.Default.TriggerDefinition);
        TriggerDefinition cloned = JsonSerializer.Deserialize(json, CoreJsonContext.Default.TriggerDefinition)!;
        cloned.Id = TriggerDefinition.NewShortId();
        return cloned;
    }

    private static List<ScriptTemplate> CreateBuiltInTemplates() =>
    [
        new()
        {
            Id = "builtin-hide-window",
            IsBuiltIn = true,
            Name = "隐藏指定进程的窗口",
            NameEn = "Hide Process Window",
            Description = "轮询等待目标进程（如 QQ、微信等）出现主窗口并将其静默隐藏，适合后台静默登录场景。",
            DescriptionEn = "Waits for target processes (e.g. QQ, WeChat) to create a main window and hides it silently.",
            Category = "启动优化",
            CategoryEn = "Startup",
            ScriptFileName = "HideProcessWindow.ps1",
            ScriptExtension = ".ps1",
            RecommendedDelaySeconds = 10,
            RecommendedTriggers = [new LogonTrigger()],
            Parameters =
            [
                new TemplateParameter
                {
                    Key = "ProcessNames",
                    Label = "进程名称（逗号分隔，不含 .exe）",
                    LabelEn = "Process Names (comma-separated, without .exe)",
                    DefaultValue = "QQ",
                    Placeholder = "QQ, WeChat",
                },
                new TemplateParameter
                {
                    Key = "WaitSeconds",
                    Label = "最长轮询等待秒数",
                    LabelEn = "Max Poll Seconds",
                    DefaultValue = "30",
                    Placeholder = "30",
                },
            ],
            ScriptContent = """
                # 隐藏指定进程的主窗口 / Hide main windows of target processes
                Add-Type @"
                using System;
                using System.Diagnostics;
                using System.Runtime.InteropServices;

                public static class WindowHideHelper {
                    [DllImport("user32.dll")]
                    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
                    private const int SW_HIDE = 0;

                    public static int HideAll(string[] names) {
                        int hidden = 0;
                        foreach (string raw in names) {
                            string name = raw.Trim();
                            if (string.IsNullOrEmpty(name)) continue;
                            foreach (Process p in Process.GetProcessesByName(name)) {
                                if (p.MainWindowHandle != IntPtr.Zero) {
                                    ShowWindow(p.MainWindowHandle, SW_HIDE);
                                    hidden++;
                                }
                            }
                        }
                        return hidden;
                    }
                }
                "@

                $targets = "{{ProcessNames}}" -split "," | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne "" }
                $deadline = (Get-Date).AddSeconds([int]"{{WaitSeconds}}")
                $found = $false
                do {
                    $count = [WindowHideHelper]::HideAll($targets)
                    if ($count -gt 0) {
                        Write-Output "Hidden $count window(s) for: $($targets -join ', ')"
                        $found = $true
                        break
                    }
                    Start-Sleep -Milliseconds 800
                } while ((Get-Date) -lt $deadline)

                if (-not $found) {
                    Write-Output "No visible main window detected within {{WaitSeconds}}s for: $($targets -join ', ')"
                }
                """,
        },
        new()
        {
            Id = "builtin-delayed-launch",
            IsBuiltIn = true,
            Name = "延迟 / 最小化启动程序",
            NameEn = "Delayed / Minimized App Launch",
            Description = "在登录后延迟指定时间并以最小化或隐藏方式启动应用程序，错峰减轻开机卡顿。",
            DescriptionEn = "Launches an application minimized or hidden after logon to reduce startup contention.",
            Category = "启动优化",
            CategoryEn = "Startup",
            ScriptFileName = "DelayedLaunch.ps1",
            ScriptExtension = ".ps1",
            RecommendedDelaySeconds = 15,
            RecommendedTriggers = [new LogonTrigger()],
            RecommendedWindowStyle = TaskWindowStyle.Minimized,
            Parameters =
            [
                new TemplateParameter
                {
                    Key = "AppPath",
                    Label = "目标程序路径",
                    LabelEn = "Application Executable Path",
                    DefaultValue = @"C:\Windows\notepad.exe",
                    Placeholder = @"C:\Program Files\App\App.exe",
                    Kind = TemplateParamKind.FilePath,
                },
                new TemplateParameter
                {
                    Key = "WindowStyle",
                    Label = "初始窗口模式（后续可在任务管理中随时修改）",
                    LabelEn = "Window Mode (can also be changed later in Tasks)",
                    DefaultValue = "Minimized",
                    Kind = TemplateParamKind.Select,
                    Options =
                    [
                        new TemplateParamOption { Value = "Minimized", Label = "最小化启动 (Minimized)", LabelEn = "Minimized" },
                        new TemplateParamOption { Value = "Normal", Label = "正常显示窗口 (Normal)", LabelEn = "Normal Window" },
                        new TemplateParamOption { Value = "Hidden", Label = "隐藏无窗口 (Hidden)", LabelEn = "Hidden" },
                        new TemplateParamOption { Value = "Maximized", Label = "最大化启动 (Maximized)", LabelEn = "Maximized" },
                    ],
                },
            ],
            ScriptContent = """
                # 启动指定应用程序（窗口模式由任务设置动态控制） / Launch target app with dynamic window style
                $app = "{{AppPath}}"
                if (-not (Test-Path -LiteralPath $app)) {
                    Write-Error "Target executable does not exist: $app"
                    exit 1
                }
                $winStyle = if (-not [string]::IsNullOrWhiteSpace($env:BOOTASSISTANT_WINDOW_STYLE)) {
                    $env:BOOTASSISTANT_WINDOW_STYLE
                } else {
                    "{{WindowStyle}}"
                }
                $workDir = Split-Path -Parent $app
                if ([string]::IsNullOrWhiteSpace($workDir)) {
                    Start-Process -FilePath $app -WindowStyle $winStyle
                } else {
                    Start-Process -FilePath $app -WorkingDirectory $workDir -WindowStyle $winStyle
                }
                Write-Output "Started $app ($winStyle)"
                """,
        },
        new()
        {
            Id = "builtin-wait-network",
            IsBuiltIn = true,
            Name = "等网络连通后执行命令",
            NameEn = "Run After Internet Reachable",
            Description = "检测目标主机连通（如云盘同步、拉取 Git 或挂载服务），就绪后再执行指定命令。",
            DescriptionEn = "Polls until a host is reachable over TCP/HTTPS, then runs your command.",
            Category = "网络与同步",
            CategoryEn = "Network",
            ScriptFileName = "WaitForNetwork.ps1",
            ScriptExtension = ".ps1",
            RecommendedDelaySeconds = 5,
            RecommendedTriggers = [new LogonTrigger(), new NetworkConnectedTrigger()],
            Parameters =
            [
                new TemplateParameter
                {
                    Key = "ProbeHost",
                    Label = "探测主机域名或 IP",
                    LabelEn = "Host to Probe",
                    DefaultValue = "223.5.5.5",
                    Placeholder = "223.5.5.5",
                },
                new TemplateParameter
                {
                    Key = "TimeoutSeconds",
                    Label = "最长等待秒数",
                    LabelEn = "Timeout Seconds",
                    DefaultValue = "60",
                    Placeholder = "60",
                },
                new TemplateParameter
                {
                    Key = "PostCommand",
                    Label = "网络就绪后执行的 PowerShell 命令",
                    LabelEn = "PowerShell Command to Execute",
                    DefaultValue = "Write-Output 'Network is online!'",
                },
            ],
            ScriptContent = """
                # 等待网络连通后执行任务 / Wait until network is reachable then execute command
                $probeHost = "{{ProbeHost}}"
                $deadline = (Get-Date).AddSeconds([int]"{{TimeoutSeconds}}")
                $ready = $false

                while ((Get-Date) -lt $deadline) {
                    if (Test-Connection -ComputerName $probeHost -Count 1 -Quiet -ErrorAction SilentlyContinue) {
                        $ready = $true
                        break
                    }
                    Start-Sleep -Seconds 2
                }

                if (-not $ready) {
                    Write-Error "Network probe to $probeHost timed out."
                    exit 1
                }

                {{PostCommand}}
                """,
        },
        new()
        {
            Id = "builtin-clean-temp",
            IsBuiltIn = true,
            Name = "定期清理临时文件与回收站",
            NameEn = "Clean Temp Files & Recycle Bin",
            Description = "清理用户临时目录中超过指定天数的旧文件，并可选清空回收站。",
            DescriptionEn = "Deletes stale files in %TEMP% older than N days and optionally empties the Recycle Bin.",
            Category = "系统维护",
            CategoryEn = "Maintenance",
            ScriptFileName = "CleanTempFiles.ps1",
            ScriptExtension = ".ps1",
            RecommendedTriggers = [new WeeklyTrigger { TimeOfDay = new TimeOnly(12, 30), DaysOfWeek = [DayOfWeek.Sunday] }],
            Parameters =
            [
                new TemplateParameter
                {
                    Key = "RetainDays",
                    Label = "保留最近几天的临时文件",
                    LabelEn = "Keep Temp Files Newer Than (Days)",
                    DefaultValue = "7",
                },
                new TemplateParameter
                {
                    Key = "ClearRecycleBin",
                    Label = "是否同时清空回收站",
                    LabelEn = "Also Empty Recycle Bin",
                    DefaultValue = "false",
                    Kind = TemplateParamKind.Select,
                    Options =
                    [
                        new TemplateParamOption { Value = "false", Label = "否（保留回收站）", LabelEn = "No (Keep Recycle Bin)" },
                        new TemplateParamOption { Value = "true", Label = "是（同时清空回收站）", LabelEn = "Yes (Empty Recycle Bin)" },
                    ],
                },
            ],
            ScriptContent = """
                # 清理过期临时文件 / Clean stale temporary files
                $cutoff = (Get-Date).AddDays(-[int]"{{RetainDays}}")
                $removed = 0

                Get-ChildItem -Path $env:TEMP -Recurse -Force -ErrorAction SilentlyContinue |
                    Where-Object { -not $_.PSIsContainer -and $_.LastWriteTime -lt $cutoff } |
                    ForEach-Object {
                        try {
                            Remove-Item -LiteralPath $_.FullName -Force -ErrorAction Stop
                            $removed++
                        } catch {}
                    }

                Write-Output "Removed $removed stale file(s) from $env:TEMP."

                if ("{{ClearRecycleBin}}".ToLowerInvariant() -eq "true") {
                    Clear-RecycleBin -Force -ErrorAction SilentlyContinue
                    Write-Output "Recycle Bin cleared."
                }
                """,
        },
        new()
        {
            Id = "builtin-map-drive",
            IsBuiltIn = true,
            Name = "自动映射网络驱动器",
            NameEn = "Map Network Drive",
            Description = "在登录或联网后检测并挂载 SMB 共享目录到指定盘符（如 Z:）。",
            DescriptionEn = "Maps an SMB UNC share to a drive letter if not already mounted.",
            Category = "网络与同步",
            CategoryEn = "Network",
            ScriptFileName = "MapNetworkDrive.ps1",
            ScriptExtension = ".ps1",
            RecommendedDelaySeconds = 10,
            RecommendedTriggers = [new LogonTrigger()],
            Parameters =
            [
                new TemplateParameter
                {
                    Key = "DriveLetter",
                    Label = "盘符（不含冒号）",
                    LabelEn = "Drive Letter (without colon)",
                    DefaultValue = "Z",
                    Placeholder = "Z",
                },
                new TemplateParameter
                {
                    Key = "UncPath",
                    Label = "UNC 共享路径",
                    LabelEn = "UNC Share Path",
                    DefaultValue = @"\\192.168.1.10\Share",
                    Placeholder = @"\\NAS\Share",
                },
            ],
            ScriptContent = """
                # 自动映射网络驱动器 / Automatically map SMB network drive
                $drive = "{{DriveLetter}}".TrimEnd(':')
                $unc = "{{UncPath}}"

                if (Get-PSDrive -Name $drive -ErrorAction SilentlyContinue) {
                    Write-Output "Drive ${drive}: is already mapped."
                    exit 0
                }

                New-PSDrive -Name $drive -PSProvider FileSystem -Root $unc -Persist -Scope Global -ErrorAction Stop | Out-Null
                Write-Output "Mapped ${drive}: -> $unc"
                """,
        },
        new()
        {
            Id = "builtin-backup-dir",
            IsBuiltIn = true,
            Name = "定时增量备份目录",
            NameEn = "Scheduled Directory Backup",
            Description = "使用 Windows 内置 robocopy 将源目录增量同步到备份目录，快速且仅传输变更文件。",
            DescriptionEn = "Incrementally backs up a source directory to a backup folder using robocopy.",
            Category = "系统维护",
            CategoryEn = "Maintenance",
            ScriptFileName = "BackupDirectory.ps1",
            ScriptExtension = ".ps1",
            RecommendedTriggers = [new DailyTrigger { TimeOfDay = new TimeOnly(20, 0) }],
            Parameters =
            [
                new TemplateParameter
                {
                    Key = "SourceDir",
                    Label = "源目录路径",
                    LabelEn = "Source Directory",
                    DefaultValue = @"C:\Users\Public\Documents",
                    Kind = TemplateParamKind.FolderPath,
                },
                new TemplateParameter
                {
                    Key = "TargetDir",
                    Label = "备份目标目录路径",
                    LabelEn = "Backup Target Directory",
                    DefaultValue = @"D:\Backups\Documents",
                    Kind = TemplateParamKind.FolderPath,
                },
            ],
            ScriptContent = """
                # 使用 robocopy 增量备份目录 / Incremental directory backup via robocopy
                $src = "{{SourceDir}}"
                $dst = "{{TargetDir}}"

                if (-not (Test-Path -LiteralPath $src)) {
                    Write-Error "Source directory does not exist: $src"
                    exit 1
                }
                New-Item -ItemType Directory -Path $dst -Force | Out-Null

                & robocopy $src $dst /E /XO /R:2 /W:2 /NP /NFL /NDL
                # Robocopy exit codes 0..7 indicate success
                if ($LASTEXITCODE -ge 8) {
                    Write-Error "Robocopy failed with exit code $LASTEXITCODE"
                    exit $LASTEXITCODE
                }
                Write-Output "Backup completed successfully ($src -> $dst, code $LASTEXITCODE)."
                exit 0
                """,
        },
    ];
}
