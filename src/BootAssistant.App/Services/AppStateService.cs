using System.Diagnostics;
using Avalonia;
using Avalonia.Styling;
using Avalonia.Threading;
using BootAssistant.Core;
using BootAssistant.Core.Models;
using BootAssistant.Core.Services;
using BootAssistant.Scheduling;

namespace BootAssistant.App.Services;

/// <summary>
/// Central application coordinator shared by all pages in the Avalonia GUI.
/// </summary>
public sealed class AppStateService
{
    public AppStateService(
        PortablePaths paths,
        ConfigStore configStore,
        HistoryStore historyStore,
        InterpreterResolver interpreterResolver,
        TaskValidator taskValidator,
        TemplateService templateService,
        TaskSyncService syncService,
        ToastService toastService,
        AppLogger logger)
    {
        Paths = paths;
        ConfigStore = configStore;
        HistoryStore = historyStore;
        InterpreterResolver = interpreterResolver;
        TaskValidator = taskValidator;
        TemplateService = templateService;
        SyncService = syncService;
        Toast = toastService;
        Logger = logger;

        IsDirectoryWritable = Paths.IsDataDirectoryWritable(out string? writeErr);
        WriteErrorMessage = writeErr;

        if (IsDirectoryWritable)
        {
            Paths.EnsureDirectories();
            HistoryStore.EnsureInitialized();
        }

        Config = ConfigStore.Load();
        Localizer.Instance.LanguageCode = Config.Settings.Language;
    }

    public PortablePaths Paths { get; }
    public ConfigStore ConfigStore { get; }
    public HistoryStore HistoryStore { get; }
    public InterpreterResolver InterpreterResolver { get; }
    public TaskValidator TaskValidator { get; }
    public TemplateService TemplateService { get; }
    public TaskSyncService SyncService { get; }
    public ToastService Toast { get; }
    public AppLogger Logger { get; }

    public bool IsDirectoryWritable { get; }
    public string? WriteErrorMessage { get; }

    public AppConfig Config { get; private set; }

    public HashSet<string> ActiveRunningTaskIds { get; } = new(StringComparer.OrdinalIgnoreCase);

    public event Action? StateChanged;
    public event Action<TaskDefinition, bool>? OpenEditorRequested;
    public event Action<string?>? NavigateToHistoryRequested;
    public event Action<string>? NavigatePageRequested;

    public void NotifyStateChanged()
    {
        Dispatcher.UIThread.Post(() => StateChanged?.Invoke());
    }

    public void ReloadConfig()
    {
        Config = ConfigStore.Load();
        NotifyStateChanged();
    }

    public void SaveConfig()
    {
        ConfigStore.Save(Config);
        NotifyStateChanged();
    }

    public void ApplyThemePreference(AppThemePreference pref)
    {
        if (Application.Current is null)
        {
            return;
        }

        Application.Current.RequestedThemeVariant = pref switch
        {
            AppThemePreference.Light => ThemeVariant.Light,
            AppThemePreference.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
    }

    public void RequestOpenEditor(TaskDefinition task, bool isNew)
    {
        NavigatePageRequested?.Invoke("tasks");
        OpenEditorRequested?.Invoke(task, isNew);
    }

    public void RequestNavigateHistory(string? taskId = null)
    {
        NavigatePageRequested?.Invoke("history");
        NavigateToHistoryRequested?.Invoke(taskId);
    }

    public async Task RunTaskManuallyAsync(TaskDefinition task)
    {
        Localizer l = Localizer.Instance;
        string runnerExe = Paths.ResolveRunnerExePath();
        if (!File.Exists(runnerExe))
        {
            Toast.Error(l.Bi($"未找到启动器：{runnerExe}", $"Runner not found: {runnerExe}"));
            return;
        }

        ActiveRunningTaskIds.Add(task.Id);
        NotifyStateChanged();
        if (task.DelaySeconds > 0)
        {
            Toast.Info(l.Bi(
                $"已启动任务「{task.Name}」（将按配置延迟 {task.DelaySeconds} 秒后执行）…",
                $"Started task '{task.Name}' (waiting {task.DelaySeconds}s delay before execution)…"));
        }
        else
        {
            Toast.Info(l.Bi($"已后台启动任务「{task.Name}」…", $"Started task '{task.Name}' in background…"));
        }

        try
        {
            (int exitCode, string runnerStderr) = await Task.Run(() =>
            {
                ProcessStartInfo psi = new(runnerExe)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    WorkingDirectory = Paths.BaseDirectory,
                };
                psi.ArgumentList.Add("run");
                psi.ArgumentList.Add("--id");
                psi.ArgumentList.Add(task.Id);
                psi.ArgumentList.Add("--trigger");
                psi.ArgumentList.Add("manual");
                psi.ArgumentList.Add("--force");
                psi.ArgumentList.Add("--base");
                psi.ArgumentList.Add(Paths.BaseDirectory);

                using Process proc = Process.Start(psi)
                    ?? throw new InvalidOperationException("Failed to start BootAssistant.Runner.exe.");
                string stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                return (proc.ExitCode, stderr);
            });

            RunRecord? latest = HistoryStore.GetLatestForTask(task.Id);
            if (exitCode == 0 || latest?.Status == RunStatus.Succeeded)
            {
                Toast.Success(l.Bi(
                    $"任务「{task.Name}」执行成功（耗时 {latest?.DurationMs ?? 0} ms）。",
                    $"Task '{task.Name}' succeeded ({latest?.DurationMs ?? 0} ms)."));
            }
            else
            {
                string detail = !string.IsNullOrWhiteSpace(latest?.ErrorSummary)
                    ? latest.ErrorSummary
                    : !string.IsNullOrWhiteSpace(runnerStderr)
                        ? runnerStderr.Trim()
                        : $"ExitCode={latest?.ExitCode ?? exitCode} (0x{(latest?.ExitCode ?? exitCode):X8})";
                Toast.Error(l.Bi(
                    $"任务「{task.Name}」执行失败：{detail}",
                    $"Task '{task.Name}' failed: {detail}"));
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"Manual run failed for task {task.Id}.", ex);
            Toast.Error(ex.Message);
        }
        finally
        {
            ActiveRunningTaskIds.Remove(task.Id);
            NotifyStateChanged();
        }
    }
}
