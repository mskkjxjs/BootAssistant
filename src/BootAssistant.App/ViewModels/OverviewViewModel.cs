using System.Collections.ObjectModel;
using BootAssistant.App.Services;
using BootAssistant.Core.Models;
using BootAssistant.Core.Services;
using BootAssistant.Scheduling;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BootAssistant.App.ViewModels;

public sealed record UpcomingTaskItem(
    string TaskId,
    string TaskName,
    string TriggerSummary,
    string NextRunFormatted,
    string RelativeHint);

public sealed class FailureItemViewModel
{
    public required string RunId { get; init; }
    public required string TaskId { get; init; }
    public required string TaskName { get; init; }
    public required string TimeText { get; init; }
    public required string StatusText { get; init; }
    public required string Summary { get; init; }
    public required IRelayCommand ViewHistoryCommand { get; init; }
}

public partial class OverviewViewModel : ViewModelBase
{
    private readonly AppStateService _state;

    public OverviewViewModel(AppStateService state)
    {
        _state = state;
        _state.StateChanged += Refresh;
        Localizer.Instance.LanguageChanged += Refresh;
        Refresh();
    }

    [ObservableProperty]
    private int _totalTasks;

    [ObservableProperty]
    private int _enabledTasks;

    [ObservableProperty]
    private int _succeeded24h;

    [ObservableProperty]
    private int _failed24h;

    [ObservableProperty]
    private bool _hasAlerts;

    [ObservableProperty]
    private bool _hasUpcoming;

    [ObservableProperty]
    private bool _hasFailures;

    public ObservableCollection<ConsistencyAlert> Alerts { get; } = [];
    public ObservableCollection<UpcomingTaskItem> UpcomingTasks { get; } = [];
    public ObservableCollection<FailureItemViewModel> RecentFailures { get; } = [];

    [RelayCommand]
    public void Refresh()
    {
        AppConfig cfg = _state.Config;
        bool isEn = L.IsEnglish;
        DateTimeOffset now = DateTimeOffset.Now;

        TotalTasks = cfg.Tasks.Count;
        EnabledTasks = cfg.Tasks.Count(static t => t.IsEnabled);

        OverviewRunStats stats = _state.IsDirectoryWritable
            ? _state.HistoryStore.GetOverviewStats(now)
            : new OverviewRunStats(0, 0, 0, []);

        Succeeded24h = stats.SucceededLast24h;
        Failed24h = stats.FailedLast24h;

        Alerts.Clear();
        foreach (ConsistencyAlert alert in _state.SyncService.DetectDriftAndAlerts(cfg, isEn))
        {
            Alerts.Add(alert);
        }
        HasAlerts = Alerts.Count > 0;

        UpcomingTasks.Clear();
        var upcoming = cfg.Tasks
            .Where(static t => t.IsEnabled)
            .Select(t => (Task: t, Next: CronHelper.ComputeNextTaskTime(t, now)))
            .Where(static x => x.Next is not null)
            .OrderBy(static x => x.Next!.Value)
            .Take(8);

        foreach ((TaskDefinition t, DateTimeOffset? next) in upcoming)
        {
            DateTimeOffset ts = next!.Value;
            TimeSpan delta = ts - now;
            string rel = FormatRelative(delta, isEn);
            UpcomingTasks.Add(new UpcomingTaskItem(
                t.Id,
                t.Name,
                CronHelper.SummarizeTriggers(t.Triggers, isEn),
                ts.ToString("yyyy-MM-dd HH:mm:ss"),
                rel));
        }
        HasUpcoming = UpcomingTasks.Count > 0;

        RecentFailures.Clear();
        foreach (RunRecord rec in stats.RecentFailures)
        {
            string err = !string.IsNullOrWhiteSpace(rec.ErrorSummary)
                ? rec.ErrorSummary
                : $"ExitCode: {rec.ExitCode?.ToString() ?? "-"}";

            string statusLabel = rec.Status switch
            {
                RunStatus.TimedOut => L["Status_TimedOut"],
                RunStatus.Killed => L["Status_Killed"],
                _ => L["Status_Failed"],
            };

            RecentFailures.Add(new FailureItemViewModel
            {
                RunId = rec.RunId,
                TaskId = rec.TaskId,
                TaskName = rec.TaskNameSnapshot,
                TimeText = rec.StartedAt.ToString("MM-dd HH:mm:ss"),
                StatusText = $"{statusLabel} ({rec.ExitCode?.ToString() ?? "-"})",
                Summary = err,
                ViewHistoryCommand = new RelayCommand(() => _state.RequestNavigateHistory(rec.TaskId)),
            });
        }
        HasFailures = RecentFailures.Count > 0;
    }

    [RelayCommand]
    private void RepairAll()
    {
        try
        {
            SyncReport report = _state.SyncService.SyncAll(_state.Config, removeOrphans: true, allowElevationPrompt: true, isEnglish: L.IsEnglish);
            if (report.Errors.Count == 0)
            {
                _state.Toast.Success(L.Bi(
                    $"计划任务同步完成：更新 {report.CreatedOrUpdated} 项，清理孤儿 {report.DeletedOrphans} 项。",
                    $"Sync complete: {report.CreatedOrUpdated} updated, {report.DeletedOrphans} orphan(s) removed."));
            }
            else
            {
                _state.Toast.Warn(string.Join("; ", report.Errors));
            }

            _state.NotifyStateChanged();
        }
        catch (Exception ex)
        {
            _state.Toast.Error(SchedulerErrorMapper.FormatFriendlyMessage(ex, L.IsEnglish));
        }
    }

    private static string FormatRelative(TimeSpan delta, bool isEn)
    {
        if (delta.TotalMinutes < 1)
        {
            return isEn ? "< 1 min" : "1 分钟内";
        }

        if (delta.TotalHours < 1)
        {
            return isEn ? $"in {(int)delta.TotalMinutes}m" : $"{(int)delta.TotalMinutes} 分钟后";
        }

        if (delta.TotalDays < 1)
        {
            return isEn ? $"in {(int)delta.TotalHours}h {delta.Minutes}m" : $"{(int)delta.TotalHours} 小时 {delta.Minutes} 分后";
        }

        return isEn ? $"in {(int)delta.TotalDays}d" : $"{(int)delta.TotalDays} 天后";
    }
}
