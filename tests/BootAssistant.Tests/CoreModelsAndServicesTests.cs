using System.Text;
using System.Text.Json;
using BootAssistant.Core;
using BootAssistant.Core.Models;
using BootAssistant.Core.Services;
using Xunit;

namespace BootAssistant.Tests;

public sealed class CoreModelsAndServicesTests : IDisposable
{
    private readonly string _tempDir;
    private readonly PortablePaths _paths;

    public CoreModelsAndServicesTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"BootAssistantTests_{Guid.NewGuid():N}");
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
            // Ignore cleanup lock
        }
    }

    [Fact]
    public void TriggerPolymorphicJson_RoundTripsAllElevenTriggerTypes()
    {
        TaskDefinition task = new()
        {
            Name = "AllTriggers",
            ScriptPath = @"data\scripts\demo.ps1",
            Triggers =
            [
                new OneTimeTrigger { RunAt = new DateTimeOffset(2027, 5, 1, 8, 30, 0, TimeSpan.FromHours(8)), DelaySeconds = 10 },
                new IntervalTrigger { EveryMinutes = 45 },
                new DailyTrigger { TimeOfDay = new TimeOnly(9, 15), DaysInterval = 2 },
                new WeeklyTrigger { TimeOfDay = new TimeOnly(18, 0), WeeksInterval = 1, DaysOfWeek = [DayOfWeek.Monday, DayOfWeek.Friday] },
                new MonthlyTrigger { TimeOfDay = new TimeOnly(23, 0), DaysOfMonth = [1, 15], RunOnLastDay = true },
                new CronTrigger { Expression = "*/10 * * * *", IncludeSeconds = false },
                new LogonTrigger { CurrentUserOnly = true, DelaySeconds = 15 },
                new BootTrigger { DelaySeconds = 30 },
                new SessionUnlockTrigger { CurrentUserOnly = true },
                new IdleTrigger { IdleDurationMinutes = 20 },
                new NetworkConnectedTrigger { NetworkNameFilter = "CorpWiFi" },
            ],
        };

        string json = JsonSerializer.Serialize(task, CoreJsonContext.Default.TaskDefinition);
        TaskDefinition? restored = JsonSerializer.Deserialize(json, CoreJsonContext.Default.TaskDefinition);

        Assert.NotNull(restored);
        Assert.Equal(11, restored.Triggers.Count);
        Assert.IsType<OneTimeTrigger>(restored.Triggers[0]);
        Assert.IsType<IntervalTrigger>(restored.Triggers[1]);
        Assert.IsType<DailyTrigger>(restored.Triggers[2]);
        Assert.IsType<WeeklyTrigger>(restored.Triggers[3]);
        Assert.IsType<MonthlyTrigger>(restored.Triggers[4]);
        Assert.IsType<CronTrigger>(restored.Triggers[5]);
        Assert.IsType<LogonTrigger>(restored.Triggers[6]);
        Assert.IsType<BootTrigger>(restored.Triggers[7]);
        Assert.IsType<SessionUnlockTrigger>(restored.Triggers[8]);
        Assert.IsType<IdleTrigger>(restored.Triggers[9]);
        Assert.IsType<NetworkConnectedTrigger>(restored.Triggers[10]);

        Assert.True(restored.RequiresElevation);
        Assert.True(restored.HasBootTrigger);
        Assert.Equal("CorpWiFi", ((NetworkConnectedTrigger)restored.Triggers[10]).NetworkNameFilter);
    }

    [Fact]
    public void InterpreterResolver_HandlesSpacesChineseQuotesAndPeSubsystem()
    {
        string subDir = Path.Combine(_paths.ScriptsDirectory, "中文 空格目录");
        Directory.CreateDirectory(subDir);
        string psScript = Path.Combine(subDir, "测试 脚本(1).ps1");
        File.WriteAllText(psScript, "# 中文脚本说明\nWrite-Output 'ok'", new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        TaskDefinition psTask = new()
        {
            Name = "中文任务",
            ScriptPath = _paths.ToPortablePath(psScript),
            Arguments = "-Name \"Hello World\" -Pct 100%",
        };

        InterpreterResolver resolver = new(_paths);
        ResolvedInvocation resolved = resolver.Resolve(psTask, new GlobalSettings());

        Assert.Equal(ScriptType.PowerShell, resolved.EffectiveType);
        Assert.Contains($"\"{psScript}\"", resolved.RawArguments);
        Assert.Contains("-Name \"Hello World\" -Pct 100%", resolved.RawArguments);
        Assert.False(resolved.IsGuiSubsystemExecutable);

        // Verify PE header detection: notepad.exe is GUI subsystem, cmd.exe is Console subsystem
        string notepad = Path.Combine(Environment.SystemDirectory, "notepad.exe");
        string cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        if (File.Exists(notepad))
        {
            Assert.True(InterpreterResolver.IsPeGuiSubsystem(notepad));
        }

        Assert.False(InterpreterResolver.IsPeGuiSubsystem(cmd));
    }

    [Fact]
    public void TaskValidator_DetectsUtf8NoBomWithChineseForPs51_AndVbscriptDeprecation()
    {
        string psNoBom = Path.Combine(_paths.ScriptsDirectory, "nobom.ps1");
        File.WriteAllBytes(psNoBom, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes("# 中文无BOM\nWrite-Output '你好'"));

        InterpreterResolver resolver = new(_paths);
        TaskValidator validator = new(_paths, resolver);

        TaskDefinition task = new()
        {
            Name = "NoBomCheck",
            ScriptPath = _paths.ToPortablePath(psNoBom),
            PowerShellEdition = PowerShellEdition.WindowsPowerShell51,
            Triggers = [new LogonTrigger()],
        };

        IReadOnlyList<ValidationIssue> issues = validator.Validate(task, new GlobalSettings(), isEnglish: true);
        Assert.Contains(issues, i => i.Severity == ValidationSeverity.Warning && i.Message.Contains("UTF-8 without BOM"));

        string vbsPath = Path.Combine(_paths.ScriptsDirectory, "legacy.vbs");
        File.WriteAllText(vbsPath, "' Legacy VBS comment\nWScript.Echo 1");
        TaskDefinition vbsTask = new()
        {
            Name = "LegacyVbs",
            ScriptPath = _paths.ToPortablePath(vbsPath),
            Triggers = [new LogonTrigger()],
        };

        IReadOnlyList<ValidationIssue> vbsIssues = validator.Validate(vbsTask, new GlobalSettings(), isEnglish: true);
        Assert.Contains(vbsIssues, i => i.Severity == ValidationSeverity.Warning && i.Message.Contains("VBScript is deprecated"));
        Assert.Equal("Legacy VBS comment", ScriptMetadataScanner.ExtractDescription(vbsPath));
    }

    [Fact]
    public void ConfigStore_RecoversGracefullyFromCorruptedJson()
    {
        ConfigStore store = new(_paths);
        File.WriteAllText(_paths.ConfigFilePath, "{ broken json !!!");

        AppConfig fallback = store.Load();
        Assert.NotNull(fallback);
        Assert.Equal(AppConfig.CurrentSchemaVersion, fallback.SchemaVersion);
        Assert.NotEmpty(Directory.GetFiles(_paths.DataDirectory, "*.corrupt.bak"));
    }

    [Fact]
    public void TemplateService_MaterializesBuiltInAndCustomTemplates()
    {
        TemplateService svc = new(_paths);
        IReadOnlyList<ScriptTemplate> all = svc.LoadAll();
        Assert.True(all.Count >= 6);

        ScriptTemplate hideTpl = all.First(t => t.Id == "builtin-hide-window");
        TaskDefinition draft = svc.MaterializeTemplate(
            hideTpl,
            new Dictionary<string, string> { ["ProcessNames"] = "QQ, WeChat", ["WaitSeconds"] = "15" },
            "HideChatLogins",
            delaySeconds: 15,
            isEnglish: false);

        Assert.Equal(15, draft.DelaySeconds);
        string generatedPath = _paths.ResolvePath(draft.ScriptPath);
        Assert.True(File.Exists(generatedPath));
        string scriptText = File.ReadAllText(generatedPath);
        Assert.Contains("QQ, WeChat", scriptText);
        Assert.Contains("Start-Sleep -Seconds 15", scriptText);
        Assert.Equal(15, Ps1DelaySynchronizer.TryReadEmbeddedDelaySeconds(generatedPath));

        // Updating delay to 5 updates Start-Sleep in-place; updating to 0 removes the block cleanly
        Ps1DelaySynchronizer.TrySyncPs1File(_paths, draft.ScriptPath, 5);
        Assert.Contains("Start-Sleep -Seconds 5", File.ReadAllText(generatedPath));
        Assert.DoesNotContain("Start-Sleep -Seconds 15", File.ReadAllText(generatedPath));

        Ps1DelaySynchronizer.TrySyncPs1File(_paths, draft.ScriptPath, 0);
        Assert.DoesNotContain("BootAssistant:DelayStart", File.ReadAllText(generatedPath));

        // Save as custom template and reload
        ScriptTemplate custom = svc.SaveTaskAsTemplate(draft, "MySavedTemplate", "Custom desc", "Custom");
        Assert.Contains(svc.LoadAll(), t => t.Id == custom.Id && !t.IsBuiltIn);

        // Verify DelayedLaunch template supports file browser & window mode syncing to TaskDefinition + env var
        ScriptTemplate launchTpl = all.First(t => t.Id == "builtin-delayed-launch");
        Assert.Equal(TemplateParamKind.FilePath, launchTpl.Parameters.First(p => p.Key == "AppPath").Kind);
        Assert.Equal(TemplateParamKind.Select, launchTpl.Parameters.First(p => p.Key == "WindowStyle").Kind);

        TaskDefinition appTask = svc.MaterializeTemplate(
            launchTpl,
            new Dictionary<string, string> { ["AppPath"] = @"C:\Windows\notepad.exe", ["WindowStyle"] = "Minimized" },
            "LaunchNotepad",
            delaySeconds: 12,
            isEnglish: false);
        Assert.Equal(TaskWindowStyle.Minimized, appTask.Options.WindowStyle);
        Assert.Equal(12, appTask.DelaySeconds);
        Assert.Contains("Start-Sleep -Seconds 12", File.ReadAllText(_paths.ResolvePath(appTask.ScriptPath)));

        // Changing WindowStyle in Task Management updates BOOTASSISTANT_WINDOW_STYLE injected at runtime
        appTask.Options.WindowStyle = TaskWindowStyle.Normal;
        InterpreterResolver resolver = new(_paths);
        ResolvedInvocation inv = resolver.Resolve(appTask, new GlobalSettings());
        Assert.Equal("Normal", inv.InjectedEnvironment["BOOTASSISTANT_WINDOW_STYLE"]);
    }
}
