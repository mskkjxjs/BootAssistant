using BootAssistant.Core.Models;

namespace BootAssistant.Core.Services;

public enum ValidationSeverity
{
    Info,
    Warning,
    Error,
}

public sealed record ValidationIssue(
    ValidationSeverity Severity,
    string Field,
    string Message);

public sealed class TaskValidator
{
    private readonly PortablePaths _paths;
    private readonly InterpreterResolver _interpreterResolver;

    public TaskValidator(PortablePaths paths, InterpreterResolver interpreterResolver)
    {
        _paths = paths;
        _interpreterResolver = interpreterResolver;
    }

    public IReadOnlyList<ValidationIssue> Validate(TaskDefinition task, GlobalSettings settings, bool isEnglish = false)
    {
        List<ValidationIssue> issues = [];

        if (string.IsNullOrWhiteSpace(task.Name))
        {
            issues.Add(new ValidationIssue(
                ValidationSeverity.Error,
                nameof(TaskDefinition.Name),
                isEnglish ? "Task name is required." : "任务名称不能为空。"));
        }

        if (string.IsNullOrWhiteSpace(task.ScriptPath))
        {
            issues.Add(new ValidationIssue(
                ValidationSeverity.Error,
                nameof(TaskDefinition.ScriptPath),
                isEnglish ? "Script or executable path is required." : "请选择或填写脚本/程序路径。"));
        }
        else
        {
            string fullScriptPath = _paths.ResolvePath(task.ScriptPath);
            if (!File.Exists(fullScriptPath))
            {
                issues.Add(new ValidationIssue(
                    ValidationSeverity.Error,
                    nameof(TaskDefinition.ScriptPath),
                    isEnglish
                        ? $"Script file does not exist: {fullScriptPath}"
                        : $"找不到指定的脚本或程序文件：{fullScriptPath}"));
            }
            else
            {
                ResolvedInvocation invocation = _interpreterResolver.Resolve(task, settings);
                if (invocation.EffectiveType != ScriptType.Executable &&
                    !File.Exists(invocation.ExecutablePath) &&
                    InterpreterResolver.FindInSystemOrPath(invocation.ExecutablePath) is null)
                {
                    issues.Add(new ValidationIssue(
                        ValidationSeverity.Error,
                        nameof(TaskDefinition.InterpreterOverride),
                        isEnglish
                            ? $"Interpreter was not found: {invocation.ExecutablePath}"
                            : $"未找到所需解释器：{invocation.ExecutablePath}"));
                }

                // Warn when PowerShell 5.1 executes a UTF-8 without BOM script containing non-ASCII text
                if (invocation.EffectiveType == ScriptType.PowerShell &&
                    invocation.ExecutablePath.EndsWith("powershell.exe", StringComparison.OrdinalIgnoreCase) &&
                    TextEncodings.IsUtf8WithoutBomContainingNonAscii(fullScriptPath))
                {
                    issues.Add(new ValidationIssue(
                        ValidationSeverity.Warning,
                        nameof(TaskDefinition.PowerShellEdition),
                        isEnglish
                            ? "This script uses UTF-8 without BOM and contains non-ASCII characters. Windows PowerShell 5.1 may misread Chinese text; consider switching to PowerShell 7 (pwsh.exe) or saving with UTF-8 BOM."
                            : "检测到该脚本为「UTF-8 无 BOM」且包含中文/非 ASCII 字符。Windows PowerShell 5.1 可能出现乱码，建议切换为 PowerShell 7（pwsh.exe）或将脚本另存为带 BOM 的 UTF-8。"));
                }

                if (invocation.EffectiveType == ScriptType.VBScript)
                {
                    issues.Add(new ValidationIssue(
                        ValidationSeverity.Warning,
                        nameof(TaskDefinition.ScriptType),
                        isEnglish
                            ? "Microsoft has announced that VBScript is deprecated in future Windows releases. Consider migrating to PowerShell or Python."
                            : "微软已宣布 VBScript 将在未来 Windows 版本中弃用并按需移除，建议逐步迁移至 PowerShell 或 Python。"));
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(task.WorkingDirectory))
        {
            string fullWorkDir = _paths.ResolvePath(task.WorkingDirectory);
            if (!Directory.Exists(fullWorkDir))
            {
                issues.Add(new ValidationIssue(
                    ValidationSeverity.Warning,
                    nameof(TaskDefinition.WorkingDirectory),
                    isEnglish
                        ? $"Working directory does not exist yet: {fullWorkDir}"
                        : $"指定的工作目录当前不存在：{fullWorkDir}"));
            }
        }

        if (task.DelaySeconds < 0)
        {
            issues.Add(new ValidationIssue(
                ValidationSeverity.Error,
                nameof(TaskDefinition.DelaySeconds),
                isEnglish ? "Delay seconds cannot be negative." : "延迟运行秒数不能为负数。"));
        }

        if (task.Options.TimeoutSeconds < 0)
        {
            issues.Add(new ValidationIssue(
                ValidationSeverity.Error,
                nameof(TaskExecutionOptions.TimeoutSeconds),
                isEnglish ? "Timeout cannot be negative." : "超时时间不能为负数。"));
        }

        if (task.Triggers.Count == 0)
        {
            issues.Add(new ValidationIssue(
                ValidationSeverity.Warning,
                nameof(TaskDefinition.Triggers),
                isEnglish
                    ? "No triggers configured. This task will only run manually."
                    : "当前未添加任何触发器，该任务仅支持手动运行。"));
        }

        for (int i = 0; i < task.Triggers.Count; i++)
        {
            ValidateTrigger(task.Triggers[i], i, isEnglish, issues);
        }

        if (task.RequiresElevation)
        {
            issues.Add(new ValidationIssue(
                ValidationSeverity.Info,
                "Elevation",
                isEnglish
                    ? "This task uses an elevated trigger or highest privileges. Saving will request UAC Administrator confirmation."
                    : "该任务包含开机/工作站解锁触发器或勾选了最高权限，保存同步时将按需请求 UAC 管理员授权。"));
        }

        return issues;
    }

    private static void ValidateTrigger(TriggerDefinition trigger, int index, bool isEnglish, List<ValidationIssue> issues)
    {
        string prefix = isEnglish ? $"Trigger #{index + 1}: " : $"触发器 #{index + 1}：";

        if (trigger.DelaySeconds < 0 || trigger.RandomDelaySeconds < 0)
        {
            issues.Add(new ValidationIssue(
                ValidationSeverity.Error,
                nameof(TaskDefinition.Triggers),
                prefix + (isEnglish ? "Delay cannot be negative." : "延迟秒数不能为负数。")));
        }

        if (trigger.StartBoundary is { } start && trigger.EndBoundary is { } end && end <= start)
        {
            issues.Add(new ValidationIssue(
                ValidationSeverity.Error,
                nameof(TaskDefinition.Triggers),
                prefix + (isEnglish ? "End boundary must be later than start boundary." : "有效期结束时间必须晚于开始时间。")));
        }

        switch (trigger)
        {
            case IntervalTrigger interval when interval.EveryMinutes < 1:
                issues.Add(new ValidationIssue(
                    ValidationSeverity.Error,
                    nameof(TaskDefinition.Triggers),
                    prefix + (isEnglish ? "Repeat interval must be at least 1 minute." : "重复间隔至少为 1 分钟。")));
                break;

            case DailyTrigger daily when daily.DaysInterval < 1:
                issues.Add(new ValidationIssue(
                    ValidationSeverity.Error,
                    nameof(TaskDefinition.Triggers),
                    prefix + (isEnglish ? "Days interval must be at least 1." : "间隔天数至少为 1 天。")));
                break;

            case WeeklyTrigger weekly:
                if (weekly.WeeksInterval < 1)
                {
                    issues.Add(new ValidationIssue(
                        ValidationSeverity.Error,
                        nameof(TaskDefinition.Triggers),
                        prefix + (isEnglish ? "Weeks interval must be at least 1." : "间隔周数至少为 1 周。")));
                }

                if (weekly.DaysOfWeek.Count == 0)
                {
                    issues.Add(new ValidationIssue(
                        ValidationSeverity.Error,
                        nameof(TaskDefinition.Triggers),
                        prefix + (isEnglish ? "Select at least one day of the week." : "请至少勾选星期几中的一天。")));
                }
                break;

            case MonthlyTrigger monthly:
                if (monthly.DaysOfMonth.Count == 0 && !monthly.RunOnLastDay)
                {
                    issues.Add(new ValidationIssue(
                        ValidationSeverity.Error,
                        nameof(TaskDefinition.Triggers),
                        prefix + (isEnglish ? "Select at least one day of the month or 'Last day'." : "请至少选择每月几号或勾选月末最后一天。")));
                }

                if (monthly.DaysOfMonth.Any(static d => d is < 1 or > 31))
                {
                    issues.Add(new ValidationIssue(
                        ValidationSeverity.Error,
                        nameof(TaskDefinition.Triggers),
                        prefix + (isEnglish ? "Day of month must be between 1 and 31." : "每月日期必须在 1 到 31 之间。")));
                }
                break;

            case CronTrigger cron:
                if (!CronHelper.TryParse(cron.Expression, cron.IncludeSeconds, out _, out string? cronError))
                {
                    issues.Add(new ValidationIssue(
                        ValidationSeverity.Error,
                        nameof(TaskDefinition.Triggers),
                        prefix + (isEnglish ? $"Invalid Cron expression ({cronError})." : $"Cron 表达式格式有误（{cronError}）。")));
                }
                break;

            case IdleTrigger idle when idle.IdleDurationMinutes < 1:
                issues.Add(new ValidationIssue(
                    ValidationSeverity.Error,
                    nameof(TaskDefinition.Triggers),
                    prefix + (isEnglish ? "Idle duration must be at least 1 minute." : "空闲等待时间至少为 1 分钟。")));
                break;
        }
    }
}
