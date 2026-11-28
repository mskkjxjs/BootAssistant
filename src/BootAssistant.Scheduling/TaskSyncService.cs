using System.Diagnostics;
using BootAssistant.Core;
using BootAssistant.Core.Models;
using BootAssistant.Core.Services;
using BootAssistant.Scheduling.Interop;

namespace BootAssistant.Scheduling;

/// <summary>
/// Synchronizes <see cref="AppConfig"/> with Windows Task Scheduler (<c>\BootAssistant\*</c>),
/// detects path/drift/orphan inconsistencies, rolls Cron triggers forward, and delegates UAC elevation to <c>BootAssistant.Runner.exe</c> on demand.
/// </summary>
public sealed class TaskSyncService
{
    private readonly PortablePaths _paths;
    private readonly ConfigStore _configStore;
    private readonly InterpreterResolver _interpreterResolver;
    private readonly AppLogger _logger;

    public TaskSyncService(
        PortablePaths paths,
        ConfigStore configStore,
        InterpreterResolver interpreterResolver,
        AppLogger? logger = null)
    {
        _paths = paths;
        _configStore = configStore;
        _interpreterResolver = interpreterResolver;
        _logger = logger ?? new AppLogger(paths, "TaskSyncService");
    }

    public IReadOnlyList<RegisteredTaskSnapshot> QueryRegisteredTasks(string taskFolder = @"\BootAssistant")
    {
        using var session = NativeTaskSchedulerCom.TaskServiceSession.ConnectLocal();
        return session.ListTasks(taskFolder);
    }

    public RegisteredTaskSnapshot? QuerySingleTask(string taskFolder, string scheduledTaskName)
    {
        using var session = NativeTaskSchedulerCom.TaskServiceSession.ConnectLocal();
        return session.TryGetTask(taskFolder, scheduledTaskName);
    }

    /// <summary>
    /// Detects path movement, missing scheduled tasks, drifted definitions, orphan scheduled tasks, missing script files, and missing interpreters.
    /// </summary>
    public IReadOnlyList<ConsistencyAlert> DetectDriftAndAlerts(AppConfig config, bool isEnglish = false)
    {
        List<ConsistencyAlert> alerts = [];
        string expectedRunner = _paths.ResolveRunnerExePath();
        DateTimeOffset now = DateTimeOffset.Now;

        IReadOnlyList<RegisteredTaskSnapshot> registered;
        try
        {
            registered = QueryRegisteredTasks(config.TaskFolder);
        }
        catch (Exception ex)
        {
            _logger.Warn($"Failed to query Task Scheduler during drift check: {ex.Message}");
            return alerts;
        }

        Dictionary<string, RegisteredTaskSnapshot> byManagedId = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, RegisteredTaskSnapshot> byName = new(StringComparer.OrdinalIgnoreCase);

        foreach (RegisteredTaskSnapshot snap in registered)
        {
            byName[snap.Name] = snap;
            if (!string.IsNullOrWhiteSpace(snap.ManagedTaskId))
            {
                byManagedId[snap.ManagedTaskId] = snap;
            }
        }

        HashSet<string> expectedNames = new(StringComparer.OrdinalIgnoreCase);

        foreach (TaskDefinition task in config.Tasks)
        {
            string schedName = task.BuildScheduledTaskName();
            expectedNames.Add(schedName);

            // Check script file & interpreter
            string fullScript = _paths.ResolvePath(task.ScriptPath);
            if (!File.Exists(fullScript))
            {
                alerts.Add(new ConsistencyAlert(
                    DriftKind.ScriptFileMissing,
                    task.Id,
                    task.Name,
                    schedName,
                    isEnglish
                        ? $"Script file missing: {fullScript}"
                        : $"脚本文件缺失：{fullScript}",
                    false));
            }
            else
            {
                ResolvedInvocation inv = _interpreterResolver.Resolve(task, config.Settings);
                if (inv.EffectiveType != ScriptType.Executable &&
                    !File.Exists(inv.ExecutablePath) &&
                    InterpreterResolver.FindInSystemOrPath(inv.ExecutablePath) is null)
                {
                    alerts.Add(new ConsistencyAlert(
                        DriftKind.InterpreterMissing,
                        task.Id,
                        task.Name,
                        schedName,
                        isEnglish
                            ? $"Interpreter missing: {inv.ExecutablePath}"
                            : $"未找到解释器：{inv.ExecutablePath}",
                        false));
                }
            }

            if (task.Triggers.Count == 0)
            {
                continue;
            }

            RegisteredTaskSnapshot? existing = byManagedId.GetValueOrDefault(task.Id) ?? byName.GetValueOrDefault(schedName);
            if (existing is null)
            {
                alerts.Add(new ConsistencyAlert(
                    DriftKind.MissingInScheduler,
                    task.Id,
                    task.Name,
                    schedName,
                    isEnglish
                        ? $"Task '{task.Name}' is not registered in Windows Task Scheduler."
                        : $"任务「{task.Name}」尚未注册到 Windows 计划任务。",
                    task.RequiresElevation));
                continue;
            }

            if (!string.IsNullOrWhiteSpace(existing.CommandPath) &&
                !string.Equals(existing.CommandPath, expectedRunner, StringComparison.OrdinalIgnoreCase))
            {
                alerts.Add(new ConsistencyAlert(
                    DriftKind.RunnerPathMoved,
                    task.Id,
                    task.Name,
                    existing.Name,
                    isEnglish
                        ? $"Portable directory moved: scheduled task points to '{existing.CommandPath}'."
                        : $"程序目录已移动：计划任务仍指向旧路径「{existing.CommandPath}」。",
                    task.RequiresElevation));
                continue;
            }

            string expectedHash = TaskXmlBuilder.ComputeExpectedHash(task, expectedRunner, _paths.BaseDirectory, now);
            if (!string.Equals(existing.ManagedConfigHash, expectedHash, StringComparison.OrdinalIgnoreCase) ||
                existing.IsEnabled != task.IsEnabled ||
                !string.Equals(existing.Name, schedName, StringComparison.OrdinalIgnoreCase))
            {
                alerts.Add(new ConsistencyAlert(
                    DriftKind.DefinitionOutOfSync,
                    task.Id,
                    task.Name,
                    existing.Name,
                    isEnglish
                        ? $"Task '{task.Name}' differs from its Windows Scheduled Task state."
                        : $"任务「{task.Name}」的计划任务状态与当前配置不一致。",
                    task.RequiresElevation));
            }
        }

        // Check orphans inside \BootAssistant
        foreach (RegisteredTaskSnapshot snap in registered)
        {
            bool matchesId = !string.IsNullOrWhiteSpace(snap.ManagedTaskId) &&
                             config.Tasks.Any(t => string.Equals(t.Id, snap.ManagedTaskId, StringComparison.OrdinalIgnoreCase));
            if (!matchesId && !expectedNames.Contains(snap.Name))
            {
                alerts.Add(new ConsistencyAlert(
                    DriftKind.OrphanInScheduler,
                    snap.ManagedTaskId,
                    snap.Name,
                    snap.Name,
                    isEnglish
                        ? $"Orphan scheduled task '{snap.FullPath}' is no longer in config.json."
                        : $"孤儿计划任务「{snap.FullPath}」不在当前配置中，可一键清理。",
                    false));
            }
        }

        return alerts;
    }

    /// <summary>
    /// Synchronizes a single task with Windows Task Scheduler. Automatically delegates to an elevated Runner process if UAC is required.
    /// </summary>
    public void SyncSingleTask(AppConfig config, TaskDefinition task, bool allowElevationPrompt = true)
    {
        if (task.RequiresElevation && !SchedulerErrorMapper.IsCurrentProcessElevated())
        {
            if (!allowElevationPrompt)
            {
                throw new UnauthorizedAccessException("Administrator privileges required.");
            }

            RunElevatedHelper($"elevate-sync --base {InterpreterResolver.QuoteArgument(_paths.BaseDirectory)} --id {InterpreterResolver.QuoteArgument(task.Id)}");
            return;
        }

        try
        {
            SyncSingleTaskDirect(config, task);
        }
        catch (Exception ex) when (allowElevationPrompt && SchedulerErrorMapper.IsAccessDenied(ex) && !SchedulerErrorMapper.IsCurrentProcessElevated())
        {
            RunElevatedHelper($"elevate-sync --base {InterpreterResolver.QuoteArgument(_paths.BaseDirectory)} --id {InterpreterResolver.QuoteArgument(task.Id)}");
        }
    }

    public void SyncSingleTaskDirect(AppConfig config, TaskDefinition task)
    {
        using var session = NativeTaskSchedulerCom.TaskServiceSession.ConnectLocal();
        IReadOnlyList<RegisteredTaskSnapshot> existingAll = session.ListTasks(config.TaskFolder);

        string targetName = task.BuildScheduledTaskName();

        // Remove any renamed previous task sharing the same ManagedTaskId
        foreach (RegisteredTaskSnapshot snap in existingAll)
        {
            if (string.Equals(snap.ManagedTaskId, task.Id, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(snap.Name, targetName, StringComparison.OrdinalIgnoreCase))
            {
                session.DeleteTaskIfExists(config.TaskFolder, snap.Name);
            }
        }

        if (task.Triggers.Count == 0)
        {
            session.DeleteTaskIfExists(config.TaskFolder, targetName);
            return;
        }

        string runnerExe = _paths.ResolveRunnerExePath();
        string xml = TaskXmlBuilder.BuildXml(task, runnerExe, _paths.BaseDirectory, DateTimeOffset.Now);
        session.RegisterTaskXml(config.TaskFolder, targetName, xml);
        _logger.Info($"Registered/updated scheduled task '{config.TaskFolder}\\{targetName}' for task {task.Id}.");
    }

    /// <summary>
    /// Called by <c>BootAssistant.Runner.exe</c> after executing a task that has one or more <see cref="CronTrigger"/>s,
    /// rolling the one-shot <c>TimeTrigger</c> forward to the next Cron occurrence (Scheme B).
    /// </summary>
    public void RollCronTriggersIfNeeded(AppConfig config, TaskDefinition task)
    {
        if (!task.IsEnabled || !task.Triggers.Any(static t => t.IsEnabled && t is CronTrigger))
        {
            return;
        }

        try
        {
            using var session = NativeTaskSchedulerCom.TaskServiceSession.ConnectLocal();
            string runnerExe = _paths.ResolveRunnerExePath();
            // Advance baseline by 1 second past now so Cronos always picks strictly the next future slot
            string xml = TaskXmlBuilder.BuildXml(task, runnerExe, _paths.BaseDirectory, DateTimeOffset.Now.AddSeconds(1));
            session.RegisterTaskXml(config.TaskFolder, task.BuildScheduledTaskName(), xml);
            _logger.Info($"Rolled forward Cron schedule for task '{task.Name}' ({task.Id}).");
        }
        catch (Exception ex)
        {
            _logger.Error($"Failed to roll forward Cron trigger for task {task.Id}.", ex);
        }
    }

    public void DeleteScheduledTask(string taskFolder, string scheduledTaskName, bool allowElevationPrompt = true)
    {
        try
        {
            using var session = NativeTaskSchedulerCom.TaskServiceSession.ConnectLocal();
            session.DeleteTaskIfExists(taskFolder, scheduledTaskName);
        }
        catch (Exception ex) when (allowElevationPrompt && SchedulerErrorMapper.IsAccessDenied(ex) && !SchedulerErrorMapper.IsCurrentProcessElevated())
        {
            RunElevatedHelper($"elevate-sync --base {InterpreterResolver.QuoteArgument(_paths.BaseDirectory)} --delete {InterpreterResolver.QuoteArgument(scheduledTaskName)}");
        }
    }

    /// <summary>
    /// Diff-syncs all tasks in <paramref name="config"/> against Windows Task Scheduler and optionally deletes orphan tasks.
    /// </summary>
    public SyncReport SyncAll(AppConfig config, bool removeOrphans, bool allowElevationPrompt = true, bool isEnglish = false)
    {
        bool anyRequiresElevation = config.Tasks.Any(static t => t.Triggers.Count > 0 && t.RequiresElevation);
        if (anyRequiresElevation && !SchedulerErrorMapper.IsCurrentProcessElevated() && allowElevationPrompt)
        {
            string flag = removeOrphans ? "--all --remove-orphans" : "--all";
            RunElevatedHelper($"elevate-sync --base {InterpreterResolver.QuoteArgument(_paths.BaseDirectory)} {flag}");
            RecordLastSyncedDirectory(config);
            return new SyncReport(config.Tasks.Count, 0, 0, UsedElevation: true, []);
        }

        return SyncAllDirect(config, removeOrphans, isEnglish);
    }

    public SyncReport SyncAllDirect(AppConfig config, bool removeOrphans, bool isEnglish = false)
    {
        int updated = 0;
        int deletedOrphans = 0;
        int unchanged = 0;
        List<string> errors = [];

        using var session = NativeTaskSchedulerCom.TaskServiceSession.ConnectLocal();
        IReadOnlyList<RegisteredTaskSnapshot> existingList = session.ListTasks(config.TaskFolder);
        Dictionary<string, RegisteredTaskSnapshot> byName = existingList.ToDictionary(static s => s.Name, StringComparer.OrdinalIgnoreCase);

        string runnerExe = _paths.ResolveRunnerExePath();
        DateTimeOffset now = DateTimeOffset.Now;
        HashSet<string> activeNames = new(StringComparer.OrdinalIgnoreCase);

        foreach (TaskDefinition task in config.Tasks)
        {
            string targetName = task.BuildScheduledTaskName();
            if (task.Triggers.Count == 0)
            {
                if (byName.ContainsKey(targetName))
                {
                    try
                    {
                        session.DeleteTaskIfExists(config.TaskFolder, targetName);
                        updated++;
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"{task.Name}: {SchedulerErrorMapper.FormatFriendlyMessage(ex, isEnglish)}");
                    }
                }
                else
                {
                    unchanged++;
                }

                continue;
            }

            activeNames.Add(targetName);
            string expectedHash = TaskXmlBuilder.ComputeExpectedHash(task, runnerExe, _paths.BaseDirectory, now);
            bool hasCron = task.Triggers.Any(static t => t.IsEnabled && t is CronTrigger);

            if (byName.TryGetValue(targetName, out RegisteredTaskSnapshot? existing) &&
                string.Equals(existing.ManagedConfigHash, expectedHash, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(existing.CommandPath, runnerExe, StringComparison.OrdinalIgnoreCase) &&
                existing.IsEnabled == task.IsEnabled &&
                (!hasCron || (existing.NextRunTime is { } nextRun && nextRun > now)))
            {
                unchanged++;
                continue;
            }

            try
            {
                string xml = TaskXmlBuilder.BuildXml(task, runnerExe, _paths.BaseDirectory, now);
                session.RegisterTaskXml(config.TaskFolder, targetName, xml);
                updated++;
            }
            catch (Exception ex)
            {
                errors.Add($"{task.Name}: {SchedulerErrorMapper.FormatFriendlyMessage(ex, isEnglish)}");
            }
        }

        if (removeOrphans)
        {
            foreach (RegisteredTaskSnapshot snap in existingList)
            {
                if (!activeNames.Contains(snap.Name))
                {
                    try
                    {
                        if (session.DeleteTaskIfExists(config.TaskFolder, snap.Name))
                        {
                            deletedOrphans++;
                        }
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"{snap.Name}: {SchedulerErrorMapper.FormatFriendlyMessage(ex, isEnglish)}");
                    }
                }
            }
        }

        RecordLastSyncedDirectory(config);
        return new SyncReport(updated, deletedOrphans, unchanged, UsedElevation: false, errors);
    }

    public void RemoveAllScheduledTasks(string taskFolder, bool allowElevationPrompt = true)
    {
        try
        {
            using var session = NativeTaskSchedulerCom.TaskServiceSession.ConnectLocal();
            session.DeleteFolderAndAllTasks(taskFolder);
            _logger.Info($"Removed all scheduled tasks under '{taskFolder}'.");
        }
        catch (Exception ex) when (allowElevationPrompt && SchedulerErrorMapper.IsAccessDenied(ex) && !SchedulerErrorMapper.IsCurrentProcessElevated())
        {
            RunElevatedHelper($"elevate-sync --base {InterpreterResolver.QuoteArgument(_paths.BaseDirectory)} --cleanup");
        }
    }

    private void RecordLastSyncedDirectory(AppConfig config)
    {
        if (!string.Equals(config.LastSyncedBaseDirectory, _paths.BaseDirectory, StringComparison.OrdinalIgnoreCase))
        {
            config.LastSyncedBaseDirectory = _paths.BaseDirectory;
            _configStore.Save(config);
        }
    }

    private void RunElevatedHelper(string arguments)
    {
        string runnerExe = _paths.ResolveRunnerExePath();
        if (!File.Exists(runnerExe))
        {
            throw new FileNotFoundException("BootAssistant.Runner.exe was not found for elevated synchronization.", runnerExe);
        }

        ProcessStartInfo psi = new(runnerExe)
        {
            Arguments = arguments,
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = _paths.BaseDirectory,
        };

        using Process proc = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start elevated BootAssistant.Runner.exe.");
        proc.WaitForExit(30_000);

        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"Elevated synchronization exited with code {proc.ExitCode}.");
        }
    }
}
