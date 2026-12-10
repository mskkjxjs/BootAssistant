using System.Diagnostics;
using System.Text;
using BootAssistant.Core;
using BootAssistant.Core.Models;
using BootAssistant.Core.Services;
using BootAssistant.Runner;
using BootAssistant.Scheduling;
using Xunit;

namespace BootAssistant.Tests;

public sealed class RunnerAndSchedulerIntegrationTests : IDisposable
{
    private readonly string _tempDir;
    private readonly PortablePaths _paths;

    public RunnerAndSchedulerIntegrationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"BootAssistantInt_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _paths = new PortablePaths(_tempDir);
        _paths.EnsureDirectories();
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore temp lock
        }
    }

    [Fact]
    public async Task Runner_CapturesChineseStdoutAndStderr_AndPersistsRunRecord()
    {
        string scriptPath = Path.Combine(_paths.ScriptsDirectory, "echo_zh.ps1");
        File.WriteAllText(
            scriptPath,
            """
            [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
            Write-Output "你好世界 Hello BootAssistant"
            [Console]::Error.WriteLine("警告输出 stderr line")
            exit 0
            """,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        TaskDefinition task = new()
        {
            Id = "runtest001",
            Name = "中文输出测试",
            ScriptPath = _paths.ToPortablePath(scriptPath),
            Triggers = [new LogonTrigger()],
        };

        ConfigStore cfgStore = new(_paths);
        AppConfig cfg = cfgStore.Load();
        cfg.Tasks.Add(task);
        cfgStore.Save(cfg);

        int code = await Program.Main(["run", "--id", task.Id, "--trigger", "test", "--base", _tempDir]);
        Assert.Equal(0, code);

        HistoryStore history = new(_paths);
        RunRecord? rec = history.GetLatestForTask(task.Id);
        Assert.NotNull(rec);
        Assert.Equal(RunStatus.Succeeded, rec.Status);
        Assert.Equal(0, rec.ExitCode);
        Assert.Contains("你好世界", rec.OutputSummary);
        Assert.Contains("警告输出", rec.ErrorSummary);

        string fullLog = history.ReadLogText(rec);
        Assert.Contains("[OUT] 你好世界 Hello BootAssistant", fullLog);
        Assert.Contains("[ERR] 警告输出 stderr line", fullLog);
    }

    [Fact]
    public void Runner_OutOfProcessExecutable_SucceedsOnRealMainThread()
    {
        string scriptPath = Path.Combine(_paths.ScriptsDirectory, "oop_check.ps1");
        File.WriteAllText(scriptPath, "Write-Output 'OutOfProcessOK'\nexit 0", new UTF8Encoding(true));

        TaskDefinition task = new()
        {
            Id = "ooptest001",
            Name = "OutOfProcessRunnerTest",
            ScriptPath = _paths.ToPortablePath(scriptPath),
        };

        ConfigStore cfgStore = new(_paths);
        AppConfig cfg = cfgStore.Load();
        cfg.Tasks.Add(task);
        cfgStore.Save(cfg);

        string runnerExe = Path.Combine(AppContext.BaseDirectory, "BootAssistant.Runner.exe");
        Assert.True(File.Exists(runnerExe), $"Expected Runner exe at {runnerExe}");

        ProcessStartInfo psi = new(runnerExe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = _tempDir,
        };
        psi.ArgumentList.Add("run");
        psi.ArgumentList.Add("--id");
        psi.ArgumentList.Add(task.Id);
        psi.ArgumentList.Add("--trigger");
        psi.ArgumentList.Add("manual");
        psi.ArgumentList.Add("--force");
        psi.ArgumentList.Add("--base");
        psi.ArgumentList.Add(_tempDir);

        using Process proc = Process.Start(psi)!;
        Assert.True(proc.WaitForExit(15_000));
        Assert.Equal(0, proc.ExitCode);

        HistoryStore history = new(_paths);
        RunRecord? rec = history.GetLatestForTask(task.Id);
        Assert.NotNull(rec);
        Assert.Equal(RunStatus.Succeeded, rec.Status);
        Assert.Contains("OutOfProcessOK", rec.OutputSummary);
    }

    [Fact]
    public async Task Runner_AppliesStartupDelayForBatch_AndAvoidsDoubleDelayForManagedPs1()
    {
        // 1. Batch file without embedded sleep -> Runner must wait DelaySeconds (1s) even on manual trigger
        string batPath = Path.Combine(_paths.ScriptsDirectory, "delayed.bat");
        File.WriteAllText(batPath, "@echo off\r\necho BatchDelayedDone\r\n");

        TaskDefinition batTask = new()
        {
            Id = "delaybat01",
            Name = "DelayedBatch",
            ScriptPath = _paths.ToPortablePath(batPath),
            DelaySeconds = 1,
        };

        // 2. Managed .ps1 with embedded Start-Sleep -Seconds 1 -> must sleep ~1s total (NOT 1s + 1s = 2s!)
        string ps1Path = Path.Combine(_paths.ScriptsDirectory, "delayed.ps1");
        File.WriteAllText(ps1Path, "# Header\r\nWrite-Output 'Ps1DelayedDone'\r\n", new UTF8Encoding(true));
        Ps1DelaySynchronizer.TrySyncPs1File(_paths, _paths.ToPortablePath(ps1Path), 1);

        TaskDefinition ps1Task = new()
        {
            Id = "delayps101",
            Name = "DelayedPs1",
            ScriptPath = _paths.ToPortablePath(ps1Path),
            DelaySeconds = 1,
        };

        ConfigStore cfgStore = new(_paths);
        AppConfig cfg = cfgStore.Load();
        cfg.Tasks.Add(batTask);
        cfg.Tasks.Add(ps1Task);
        cfgStore.Save(cfg);

        Stopwatch swBat = Stopwatch.StartNew();
        int batCode = await Program.Main(["run", "--id", batTask.Id, "--trigger", "manual", "--force", "--base", _tempDir]);
        swBat.Stop();
        Assert.Equal(0, batCode);
        Assert.True(swBat.ElapsedMilliseconds >= 850, $"Expected Runner pre-launch delay >= 850ms for .bat, got {swBat.ElapsedMilliseconds}ms");

        HistoryStore history = new(_paths);
        RunRecord? batRec = history.GetLatestForTask(batTask.Id);
        Assert.NotNull(batRec);
        Assert.Contains("# Delay: runner pre-launch wait 1s", history.ReadLogText(batRec));

        Stopwatch swPs1 = Stopwatch.StartNew();
        int ps1Code = await Program.Main(["run", "--id", ps1Task.Id, "--trigger", "manual", "--force", "--base", _tempDir]);
        swPs1.Stop();
        Assert.Equal(0, ps1Code);
        Assert.True(swPs1.ElapsedMilliseconds >= 850, $"Expected embedded ps1 delay >= 850ms, got {swPs1.ElapsedMilliseconds}ms");

        RunRecord? ps1Rec = history.GetLatestForTask(ps1Task.Id);
        Assert.NotNull(ps1Rec);
        Assert.Contains("# Delay: embedded Start-Sleep -Seconds 1 in .ps1", history.ReadLogText(ps1Rec));
    }

    [Fact]
    public async Task Runner_TimeoutTerminatesEntireChildProcessTreeViaJobObject()
    {
        string pidFile = Path.Combine(_tempDir, "grandchild.pid");
        string scriptPath = Path.Combine(_paths.ScriptsDirectory, "spawn_tree.ps1");
        File.WriteAllText(
            scriptPath,
            $"""
            $child = Start-Process -FilePath "powershell.exe" -ArgumentList "-NoProfile -Command Start-Sleep -Seconds 120" -WindowStyle Hidden -PassThru
            Set-Content -LiteralPath "{pidFile}" -Value $child.Id
            Start-Sleep -Seconds 120
            """,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        TaskDefinition task = new()
        {
            Id = "timeouttree1",
            Name = "TimeoutTreeKill",
            ScriptPath = _paths.ToPortablePath(scriptPath),
            Options = new TaskExecutionOptions
            {
                HideWindow = true,
                TimeoutSeconds = 2,
                CaptureOutput = true,
            },
        };

        ConfigStore cfgStore = new(_paths);
        AppConfig cfg = cfgStore.Load();
        cfg.Tasks.Add(task);
        cfgStore.Save(cfg);

        int exitCode = await Program.Main(["run", "--id", task.Id, "--trigger", "test", "--base", _tempDir]);
        Assert.NotEqual(0, exitCode);

        HistoryStore history = new(_paths);
        RunRecord? rec = history.GetLatestForTask(task.Id);
        Assert.NotNull(rec);
        Assert.Equal(RunStatus.TimedOut, rec.Status);

        if (File.Exists(pidFile) && int.TryParse(File.ReadAllText(pidFile).Trim(), out int grandchildPid))
        {
            // Give OS up to 500ms to reap process table entry after Job Object termination
            await Task.Delay(300);
            bool stillRunning = false;
            try
            {
                using Process p = Process.GetProcessById(grandchildPid);
                stillRunning = !p.HasExited;
            }
            catch (ArgumentException)
            {
                stillRunning = false;
            }

            Assert.False(stillRunning, $"Grandchild process {grandchildPid} should have been terminated by the Job Object.");
        }
    }

    [Fact]
    public async Task Runner_NormalScriptExit_PreservesDetachedBackgroundChildProcess()
    {
        string pidFile = Path.Combine(_tempDir, "detached.pid");
        string scriptPath = Path.Combine(_paths.ScriptsDirectory, "launch_detached.ps1");
        File.WriteAllText(
            scriptPath,
            $"""
            $child = Start-Process -FilePath "powershell.exe" -ArgumentList "-NoProfile -Command Start-Sleep -Seconds 30" -WindowStyle Hidden -PassThru
            Set-Content -LiteralPath "{pidFile}" -Value $child.Id
            exit 0
            """,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        TaskDefinition task = new()
        {
            Id = "detached01",
            Name = "DetachedAppLaunch",
            ScriptPath = _paths.ToPortablePath(scriptPath),
        };

        ConfigStore cfgStore = new(_paths);
        AppConfig cfg = cfgStore.Load();
        cfg.Tasks.Add(task);
        cfgStore.Save(cfg);

        int detachedPid = 0;
        try
        {
            int exitCode = await Program.Main(["run", "--id", task.Id, "--trigger", "test", "--base", _tempDir]);
            Assert.Equal(0, exitCode);
            Assert.True(File.Exists(pidFile));
            detachedPid = int.Parse(File.ReadAllText(pidFile).Trim());

            await Task.Delay(300);
            using Process spawned = Process.GetProcessById(detachedPid);
            Assert.False(spawned.HasExited, "Detached app spawned by a normally-exiting script must remain alive after Runner exits!");
        }
        finally
        {
            if (detachedPid > 0)
            {
                try
                {
                    using Process p = Process.GetProcessById(detachedPid);
                    p.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Already exited
                }
            }
        }
    }

    [Fact]
    public async Task HistoryStore_SupportsConcurrentReadsAndWritesUnderWal()
    {
        HistoryStore store = new(_paths);
        store.EnsureInitialized();

        Task[] writers = Enumerable.Range(0, 12).Select(i => Task.Run(() =>
        {
            RunRecord rec = new()
            {
                TaskId = $"task_{i % 3}",
                TaskNameSnapshot = $"ConcurrentTask_{i % 3}",
                TriggerSource = "stress",
                StartedAt = DateTimeOffset.Now,
                Status = RunStatus.Running,
            };
            store.InsertStart(rec);
            rec.EndedAt = DateTimeOffset.Now.AddMilliseconds(25);
            rec.DurationMs = 25;
            rec.ExitCode = 0;
            rec.Status = RunStatus.Succeeded;
            store.UpdateCompletion(rec);
        })).ToArray();

        await Task.WhenAll(writers);

        HistoryPageResult page = store.QueryPage(new HistoryQueryFilter { PageSize = 50 });
        Assert.Equal(12, page.TotalCount);
    }

    [Fact]
    public void TaskSyncService_RegistersQueriesDetectsDriftAndCleansUpInRealTaskScheduler()
    {
        string testFolder = $@"\BootAssistant.Test_{Guid.NewGuid().ToString("N")[..8]}";
        string scriptPath = Path.Combine(_paths.ScriptsDirectory, "noop.ps1");
        File.WriteAllText(scriptPath, "Write-Output 'hello'");

        ConfigStore cfgStore = new(_paths);
        InterpreterResolver resolver = new(_paths);
        TaskSyncService sync = new(_paths, cfgStore, resolver);

        AppConfig cfg = new()
        {
            TaskFolder = testFolder,
            Tasks =
            [
                new TaskDefinition
                {
                    Id = "schedint01",
                    Name = "RealLogonAndDaily",
                    ScriptPath = _paths.ToPortablePath(scriptPath),
                    Triggers =
                    [
                        new LogonTrigger { CurrentUserOnly = true, DelaySeconds = 15 },
                        new DailyTrigger { TimeOfDay = new TimeOnly(10, 30) },
                        new MonthlyTrigger { TimeOfDay = new TimeOnly(21, 0), DaysOfMonth = [1], RunOnLastDay = true },
                        new IdleTrigger { IdleDurationMinutes = 15 },
                        new NetworkConnectedTrigger(),
                    ],
                },
                new TaskDefinition
                {
                    Id = "schedcron02",
                    Name = "RealCronTask",
                    ScriptPath = _paths.ToPortablePath(scriptPath),
                    Triggers = [new CronTrigger { Expression = "*/15 * * * *" }],
                },
            ],
        };
        cfgStore.Save(cfg);

        try
        {
            SyncReport report = sync.SyncAllDirect(cfg, removeOrphans: true);
            Assert.Empty(report.Errors);
            Assert.Equal(2, report.CreatedOrUpdated);

            IReadOnlyList<RegisteredTaskSnapshot> snaps = sync.QueryRegisteredTasks(testFolder);
            Assert.Equal(2, snaps.Count);

            // Second sync without changes should report 2 unchanged, 0 updated
            SyncReport second = sync.SyncAllDirect(cfg, removeOrphans: true);
            Assert.Equal(0, second.CreatedOrUpdated);
            Assert.Equal(2, second.Unchanged);

            // Drift check when synced should report 0 alerts
            Assert.Empty(sync.DetectDriftAndAlerts(cfg));

            // Simulate moving the portable folder to another path -> must detect RunnerPathMoved!
            string movedDir = Path.Combine(_tempDir, "MovedPortableFolder");
            Directory.CreateDirectory(movedDir);
            PortablePaths movedPaths = new(movedDir);
            TaskSyncService movedSync = new(movedPaths, new ConfigStore(movedPaths), new InterpreterResolver(movedPaths));
            IReadOnlyList<ConsistencyAlert> movedAlerts = movedSync.DetectDriftAndAlerts(cfg);
            Assert.Contains(movedAlerts, a => a.Kind == DriftKind.RunnerPathMoved);
        }
        finally
        {
            sync.RemoveAllScheduledTasks(testFolder, allowElevationPrompt: false);
            Assert.Empty(sync.QueryRegisteredTasks(testFolder));
        }
    }
}
