using System.Text;
using BootAssistant.Core;
using BootAssistant.Core.Models;
using BootAssistant.Core.Services;
using BootAssistant.Scheduling;

namespace BootAssistant.Runner;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0)
        {
            return 0;
        }

        string verb = args[0].ToLowerInvariant();
        Dictionary<string, string?> options = ParseOptions(args.AsSpan(1));

        string? customBase = options.GetValueOrDefault("--base");
        PortablePaths paths = new(customBase);
        AppLogger logger = new(paths, "Runner");

        try
        {
            return verb switch
            {
                "run" => await ExecuteRunCommandAsync(paths, logger, options).ConfigureAwait(false),
                "elevate-sync" => ExecuteElevateSyncCommand(paths, logger, options),
                _ => 2,
            };
        }
        catch (Exception ex)
        {
            logger.Error($"Unhandled exception in Runner ({verb}).", ex);
            return 1;
        }
    }

    private static async Task<int> ExecuteRunCommandAsync(
        PortablePaths paths,
        AppLogger logger,
        Dictionary<string, string?> options)
    {
        string? taskId = options.GetValueOrDefault("--id");
        if (string.IsNullOrWhiteSpace(taskId))
        {
            logger.Warn("Runner invoked without --id.");
            return 2;
        }

        string triggerSource = options.GetValueOrDefault("--trigger") ?? "schedule";
        bool forceManual = options.ContainsKey("--force");

        ConfigStore configStore = new(paths, logger);
        AppConfig config = configStore.Load();
        TaskDefinition? task = config.Tasks.FirstOrDefault(t => string.Equals(t.Id, taskId, StringComparison.OrdinalIgnoreCase));

        if (task is null)
        {
            logger.Warn($"Task '{taskId}' not found in config.json; exiting safely.");
            return 0;
        }

        if (!task.IsEnabled && !forceManual)
        {
            logger.Info($"Task '{task.Name}' ({task.Id}) is disabled; skipping scheduled trigger.");
            return 0;
        }

        InterpreterResolver interpreterResolver = new(paths);
        TaskSyncService syncService = new(paths, configStore, interpreterResolver, logger);
        HistoryStore historyStore = new(paths);

        // Roll Cron triggers forward immediately so even long-running scripts never miss the next Cron slot
        syncService.RollCronTriggersIfNeeded(config, task);

        string safeId = PortablePaths.SanitizeFileSegment(task.Id);
        string locksDir = Path.Combine(paths.DataDirectory, "locks");
        Directory.CreateDirectory(locksDir);
        string lockFilePath = Path.Combine(locksDir, $"{safeId}.lock");
        string killEventName = $"Local\\BootAssistant_TaskKill_{safeId}";

        using EventWaitHandle killEvent = new(false, EventResetMode.ManualReset, killEventName);
        FileStream? instanceLock = null;

        try
        {
            if (task.Options.MultiInstancePolicy != MultiInstancePolicy.Parallel)
            {
                switch (task.Options.MultiInstancePolicy)
                {
                    case MultiInstancePolicy.IgnoreNew:
                        instanceLock = TryAcquireFileLock(lockFilePath);
                        if (instanceLock is null)
                        {
                            RecordSkippedRun(historyStore, task, triggerSource, "Ignored because another instance is already running.");
                            return 0;
                        }
                        break;

                    case MultiInstancePolicy.Queue:
                        instanceLock = await WaitAcquireFileLockAsync(lockFilePath, TimeSpan.FromHours(6)).ConfigureAwait(false);
                        if (instanceLock is null)
                        {
                            RecordSkippedRun(historyStore, task, triggerSource, "Queue wait timed out.");
                            return 1;
                        }
                        break;

                    case MultiInstancePolicy.StopExisting:
                        killEvent.Set();
                        try
                        {
                            instanceLock = await WaitAcquireFileLockAsync(lockFilePath, TimeSpan.FromSeconds(10)).ConfigureAwait(false);
                        }
                        finally
                        {
                            killEvent.Reset();
                        }
                        break;
                }
            }

            killEvent.Reset();

            string fullScriptPath = paths.ResolvePath(task.ScriptPath);
            if (!File.Exists(fullScriptPath))
            {
                RunRecord missingRec = new()
                {
                    TaskId = task.Id,
                    TaskNameSnapshot = task.Name,
                    TriggerSource = triggerSource,
                    StartedAt = DateTimeOffset.Now,
                    EndedAt = DateTimeOffset.Now,
                    DurationMs = 0,
                    ExitCode = -2,
                    Status = RunStatus.Failed,
                    ErrorSummary = $"Script file not found: {fullScriptPath}",
                };
                historyStore.InsertStart(missingRec);
                historyStore.UpdateCompletion(missingRec);
                return 1;
            }

            ResolvedInvocation invocation = interpreterResolver.Resolve(task, config.Settings);
            RunRecord record = new()
            {
                TaskId = task.Id,
                TaskNameSnapshot = task.Name,
                TriggerSource = triggerSource,
                StartedAt = DateTimeOffset.Now,
                Status = RunStatus.Running,
            };

            StreamWriter? logWriter = null;
            if (task.Options.CaptureOutput)
            {
                string relLogPath = paths.GetRunLogRelativePath(task.Id, record.RunId);
                string fullLogPath = paths.ResolveDataRelativePath(relLogPath);
                Directory.CreateDirectory(Path.GetDirectoryName(fullLogPath)!);
                record.LogRelativePath = relLogPath;

                FileStream fs = new(fullLogPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
                logWriter = new StreamWriter(fs, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                await logWriter.WriteLineAsync($"# Task: {task.Name} ({task.Id})").ConfigureAwait(false);
                await logWriter.WriteLineAsync($"# Trigger: {triggerSource}").ConfigureAwait(false);
                await logWriter.WriteLineAsync($"# Command: \"{invocation.ExecutablePath}\" {invocation.RawArguments}").ConfigureAwait(false);
                await logWriter.WriteLineAsync($"# WorkingDirectory: {invocation.WorkingDirectory}").ConfigureAwait(false);
                await logWriter.WriteLineAsync($"# Started: {record.StartedAt:yyyy-MM-dd HH:mm:ss.fff zzz}").ConfigureAwait(false);
                await logWriter.WriteLineAsync("# ------------------------------------------------------------").ConfigureAwait(false);
                await logWriter.FlushAsync().ConfigureAwait(false);
            }

            historyStore.InsertStart(record);

            using CancellationTokenSource externalKillCts = new();
            RegisteredWaitHandle? killWaitReg = ThreadPool.RegisterWaitForSingleObject(
                killEvent,
                static (state, _) => ((CancellationTokenSource)state!).Cancel(),
                externalKillCts,
                Timeout.Infinite,
                executeOnlyOnce: true);

            try
            {
                bool hasEmbeddedPs1Delay = Ps1DelaySynchronizer.HasEmbeddedManagedDelay(fullScriptPath);
                int runnerWaitSeconds = !hasEmbeddedPs1Delay ? Math.Max(0, task.DelaySeconds) : 0;

                if (task.DelaySeconds > 0 && logWriter is not null)
                {
                    string delayMode = hasEmbeddedPs1Delay
                        ? $"embedded Start-Sleep -Seconds {task.DelaySeconds} in .ps1"
                        : $"runner pre-launch wait {task.DelaySeconds}s";
                    await logWriter.WriteLineAsync($"# Delay: {delayMode}").ConfigureAwait(false);
                    await logWriter.FlushAsync().ConfigureAwait(false);
                }

                if (runnerWaitSeconds > 0)
                {
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(runnerWaitSeconds), externalKillCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        record.EndedAt = DateTimeOffset.Now;
                        record.DurationMs = (long)(record.EndedAt.Value - record.StartedAt).TotalMilliseconds;
                        record.ExitCode = -1;
                        record.Status = RunStatus.Killed;
                        record.ErrorSummary = "Terminated during startup delay.";
                        historyStore.UpdateCompletion(record);
                        return 1;
                    }
                }

                TaskExecutionOptions effectiveOptions = task.Options;
                if (hasEmbeddedPs1Delay && task.DelaySeconds > 0 && task.Options.TimeoutSeconds > 0)
                {
                    effectiveOptions = new TaskExecutionOptions
                    {
                        WindowStyle = task.Options.WindowStyle,
                        TimeoutSeconds = task.Options.TimeoutSeconds + task.DelaySeconds,
                        CaptureOutput = task.Options.CaptureOutput,
                        MultiInstancePolicy = task.Options.MultiInstancePolicy,
                        OnlyOnAcPower = task.Options.OnlyOnAcPower,
                        StopOnBattery = task.Options.StopOnBattery,
                        StartWhenAvailable = task.Options.StartWhenAvailable,
                        RunWithHighestPrivileges = task.Options.RunWithHighestPrivileges,
                        LogRetentionOverride = task.Options.LogRetentionOverride,
                    };
                }

                ProcessExecutionResult execResult = await Win32ProcessRunner.ExecuteAsync(
                    invocation,
                    effectiveOptions,
                    logWriter,
                    externalKillCts.Token).ConfigureAwait(false);

                record.EndedAt = DateTimeOffset.Now;
                record.DurationMs = execResult.DurationMs;
                record.ExitCode = execResult.ExitCode;
                record.Status = execResult.FinalStatus;
                record.OutputSummary = execResult.OutputSummary;
                record.ErrorSummary = execResult.ErrorSummary;

                if (execResult.FinalStatus == RunStatus.TimedOut && string.IsNullOrWhiteSpace(record.ErrorSummary))
                {
                    record.ErrorSummary = $"Timed out after {task.Options.TimeoutSeconds}s (process tree terminated).";
                }
                else if (execResult.FinalStatus == RunStatus.Killed && string.IsNullOrWhiteSpace(record.ErrorSummary))
                {
                    record.ErrorSummary = "Terminated by StopExisting policy or user cancellation.";
                }

                if (logWriter is not null)
                {
                    await logWriter.WriteLineAsync("# ------------------------------------------------------------").ConfigureAwait(false);
                    await logWriter.WriteLineAsync($"# Status: {record.Status} | ExitCode: {record.ExitCode} | Duration: {record.DurationMs} ms").ConfigureAwait(false);
                    await logWriter.FlushAsync().ConfigureAwait(false);
                }

                historyStore.UpdateCompletion(record);

                LogRetentionPolicy policy = task.Options.LogRetentionOverride ?? config.Settings.DefaultLogRetention;
                historyStore.PruneTaskAndGlobalRetention(task.Id, policy);

                return record.Status == RunStatus.Succeeded ? 0 : 1;
            }
            catch (Exception ex)
            {
                record.EndedAt = DateTimeOffset.Now;
                record.DurationMs = (long)(record.EndedAt.Value - record.StartedAt).TotalMilliseconds;
                record.ExitCode = -1;
                record.Status = RunStatus.Failed;
                record.ErrorSummary = ex.Message;

                if (logWriter is not null)
                {
                    await logWriter.WriteLineAsync($"[{DateTime.Now:HH:mm:ss.fff}] [ERR] Failed to start process: {ex.Message}").ConfigureAwait(false);
                    await logWriter.FlushAsync().ConfigureAwait(false);
                }

                historyStore.UpdateCompletion(record);
                logger.Error($"Failed executing task '{task.Name}' ({task.Id}).", ex);
                return 1;
            }
            finally
            {
                killWaitReg?.Unregister(null);
                if (logWriter is not null)
                {
                    await logWriter.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
        finally
        {
            if (instanceLock is not null)
            {
                await instanceLock.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private static FileStream? TryAcquireFileLock(string lockPath)
    {
        try
        {
            return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, bufferSize: 1, FileOptions.DeleteOnClose);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static async Task<FileStream?> WaitAcquireFileLockAsync(string lockPath, TimeSpan timeout)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            FileStream? fs = TryAcquireFileLock(lockPath);
            if (fs is not null)
            {
                return fs;
            }

            await Task.Delay(150).ConfigureAwait(false);
        }

        return null;
    }

    private static int ExecuteElevateSyncCommand(
        PortablePaths paths,
        AppLogger logger,
        Dictionary<string, string?> options)
    {
        ConfigStore configStore = new(paths, logger);
        AppConfig config = configStore.Load();
        InterpreterResolver interpreterResolver = new(paths);
        TaskSyncService syncService = new(paths, configStore, interpreterResolver, logger);

        if (options.ContainsKey("--cleanup"))
        {
            syncService.RemoveAllScheduledTasks(config.TaskFolder, allowElevationPrompt: false);
            return 0;
        }

        if (options.TryGetValue("--delete", out string? toDelete) && !string.IsNullOrWhiteSpace(toDelete))
        {
            syncService.DeleteScheduledTask(config.TaskFolder, toDelete, allowElevationPrompt: false);
            return 0;
        }

        if (options.TryGetValue("--id", out string? singleId) && !string.IsNullOrWhiteSpace(singleId))
        {
            TaskDefinition? task = config.Tasks.FirstOrDefault(t => string.Equals(t.Id, singleId, StringComparison.OrdinalIgnoreCase));
            if (task is not null)
            {
                syncService.SyncSingleTaskDirect(config, task);
            }

            return 0;
        }

        if (options.ContainsKey("--all"))
        {
            bool removeOrphans = options.ContainsKey("--remove-orphans");
            SyncReport report = syncService.SyncAllDirect(config, removeOrphans);
            return report.Errors.Count == 0 ? 0 : 1;
        }

        return 2;
    }

    private static void RecordSkippedRun(HistoryStore historyStore, TaskDefinition task, string triggerSource, string reason)
    {
        RunRecord skipped = new()
        {
            TaskId = task.Id,
            TaskNameSnapshot = task.Name,
            TriggerSource = triggerSource,
            StartedAt = DateTimeOffset.Now,
            EndedAt = DateTimeOffset.Now,
            DurationMs = 0,
            ExitCode = 0,
            Status = RunStatus.Skipped,
            OutputSummary = reason,
        };
        historyStore.InsertStart(skipped);
        historyStore.UpdateCompletion(skipped);
    }

    private static Dictionary<string, string?> ParseOptions(ReadOnlySpan<string> args)
    {
        Dictionary<string, string?> dict = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i++)
        {
            string token = args[i];
            if (!token.StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                dict[token] = args[++i];
            }
            else
            {
                dict[token] = null;
            }
        }

        return dict;
    }
}
