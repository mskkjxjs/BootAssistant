using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using BootAssistant.App.Services;
using BootAssistant.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BootAssistant.App.ViewModels;

public sealed record FilterChoice<T>(T Value, string DisplayName)
{
    public override string ToString() => DisplayName;
}

public sealed record LogLineViewModel(
    string RawLine,
    string Timestamp,
    string StreamTag,
    string Content,
    bool IsStderr,
    bool IsHeader);

public sealed record MiniRunBar(string Tooltip, string ColorHex, double BarHeight);

public sealed record HistoryRowViewModel(
    RunRecord Record,
    string StartedAtText,
    string TaskName,
    string TriggerDisplay,
    string DurationDisplay,
    string ExitCodeDisplay,
    string StatusDisplay);

public partial class HistoryViewModel : ViewModelBase
{
    private const int PageSize = 40;
    private readonly AppStateService _state;
    private string _rawFullLog = string.Empty;
    private bool _suppressReload;

    public HistoryViewModel(AppStateService state)
    {
        _state = state;
        _state.StateChanged += OnExternalStateChanged;
        _state.NavigateToHistoryRequested += FilterByTask;
        Localizer.Instance.LanguageChanged += RebuildFilterChoicesAndRefresh;

        RebuildFilterChoicesAndRefresh();
    }

    public ObservableCollection<FilterChoice<string?>> TaskFilters { get; } = [];
    public ObservableCollection<FilterChoice<RunStatus?>> StatusFilters { get; } = [];
    public ObservableCollection<HistoryRowViewModel> Records { get; } = [];
    public ObservableCollection<LogLineViewModel> FilteredLogLines { get; } = [];
    public ObservableCollection<MiniRunBar> TaskTrendBars { get; } = [];

    [ObservableProperty]
    private FilterChoice<string?>? _selectedTaskFilter;

    [ObservableProperty]
    private FilterChoice<RunStatus?>? _selectedStatusFilter;

    [ObservableProperty]
    private string _searchKeyword = string.Empty;

    [ObservableProperty]
    private int _pageIndex;

    [ObservableProperty]
    private int _totalCount;

    [ObservableProperty]
    private string _pageSummary = "1 / 1";

    [ObservableProperty]
    private HistoryRowViewModel? _selectedRecord;

    [ObservableProperty]
    private bool _hasSelectedRecord;

    [ObservableProperty]
    private string _logSearchKeyword = string.Empty;

    [ObservableProperty]
    private bool _onlyStderr;

    [ObservableProperty]
    private string _taskStatsText = string.Empty;

    partial void OnSelectedTaskFilterChanged(FilterChoice<string?>? value)
    {
        if (!_suppressReload)
        {
            PageIndex = 0;
            ReloadRecords();
        }
    }

    partial void OnSelectedStatusFilterChanged(FilterChoice<RunStatus?>? value)
    {
        if (!_suppressReload)
        {
            PageIndex = 0;
            ReloadRecords();
        }
    }

    partial void OnSearchKeywordChanged(string value)
    {
        if (!_suppressReload)
        {
            PageIndex = 0;
            ReloadRecords();
        }
    }

    partial void OnSelectedRecordChanged(HistoryRowViewModel? value)
    {
        HasSelectedRecord = value is not null;
        LoadSelectedRecordDetails(value?.Record);
    }

    partial void OnLogSearchKeywordChanged(string value) => ApplyLogFilter();
    partial void OnOnlyStderrChanged(bool value) => ApplyLogFilter();

    public void FilterByTask(string? taskId)
    {
        RebuildFilterChoices(preserveSelection: false);
        _suppressReload = true;
        SelectedTaskFilter = TaskFilters.FirstOrDefault(f => f.Value == taskId) ?? TaskFilters.FirstOrDefault();
        PageIndex = 0;
        _suppressReload = false;
        ReloadRecords();
    }

    [RelayCommand]
    public void ReloadRecords()
    {
        if (!_state.IsDirectoryWritable)
        {
            return;
        }

        string? previousRunId = SelectedRecord?.Record.RunId;
        HistoryPageResult result = _state.HistoryStore.QueryPage(new HistoryQueryFilter
        {
            TaskId = SelectedTaskFilter?.Value,
            Status = SelectedStatusFilter?.Value,
            SearchKeyword = SearchKeyword,
            PageIndex = PageIndex,
            PageSize = PageSize,
        });

        TotalCount = result.TotalCount;
        int totalPages = Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
        if (PageIndex >= totalPages)
        {
            PageIndex = totalPages - 1;
        }

        PageSummary = $"{PageIndex + 1} / {totalPages} ({TotalCount})";

        Records.Clear();
        foreach (RunRecord r in result.Items)
        {
            Records.Add(new HistoryRowViewModel(
                r,
                r.StartedAt.ToString("MM-dd HH:mm:ss"),
                r.TaskNameSnapshot,
                LocalizeTriggerSource(r.TriggerSource),
                r.DurationMs?.ToString() ?? "-",
                r.ExitCode?.ToString() ?? "-",
                LocalizeRunStatus(r.Status)));
        }

        SelectedRecord = Records.FirstOrDefault(r => r.Record.RunId == previousRunId) ?? Records.FirstOrDefault();
    }

    [RelayCommand]
    private void PrevPage()
    {
        if (PageIndex > 0)
        {
            PageIndex--;
            ReloadRecords();
        }
    }

    [RelayCommand]
    private void NextPage()
    {
        int totalPages = Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
        if (PageIndex + 1 < totalPages)
        {
            PageIndex++;
            ReloadRecords();
        }
    }

    [RelayCommand]
    private async Task CopyFullLogAsync()
    {
        if (string.IsNullOrEmpty(_rawFullLog))
        {
            return;
        }

        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } win } &&
            TopLevel.GetTopLevel(win)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(_rawFullLog);
            _state.Toast.Success(L.Bi("已复制完整日志到剪贴板。", "Copied full log to clipboard."));
        }
    }

    [RelayCommand]
    private async Task ExportLogAsync()
    {
        if (SelectedRecord is null || string.IsNullOrEmpty(_rawFullLog))
        {
            return;
        }

        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } win })
        {
            return;
        }

        RunRecord rec = SelectedRecord.Record;
        IStorageFile? file = await win.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = L["History_ExportLog"],
            SuggestedFileName = $"{rec.TaskNameSnapshot}_{rec.StartedAt:yyyyMMdd_HHmmss}.log",
            DefaultExtension = "log",
        });

        if (file is not null)
        {
            await using Stream stream = await file.OpenWriteAsync();
            await using StreamWriter writer = new(stream, System.Text.Encoding.UTF8);
            await writer.WriteAsync(_rawFullLog);
            _state.Toast.Success(L.Bi("日志已导出。", "Log exported successfully."));
        }
    }

    [RelayCommand]
    private void ClearAllHistory()
    {
        _state.HistoryStore.ClearAllHistory();
        _rawFullLog = string.Empty;
        FilteredLogLines.Clear();
        ReloadRecords();
        _state.NotifyStateChanged();
        _state.Toast.Success(L.Bi("已清空所有历史运行记录与日志文件。", "Cleared all run history and log files."));
    }

    private string LocalizeRunStatus(RunStatus status) => status switch
    {
        RunStatus.Running => L["Status_Running"],
        RunStatus.Succeeded => L["Status_Succeeded"],
        RunStatus.TimedOut => L["Status_TimedOut"],
        RunStatus.Killed => L["Status_Killed"],
        RunStatus.Skipped => L["Status_Skipped"],
        _ => L["Status_Failed"],
    };

    private string LocalizeTriggerSource(string src) => src.ToLowerInvariant() switch
    {
        "manual" => L["TriggerSrc_Manual"],
        "schedule" => L["TriggerSrc_Schedule"],
        "test" => L["TriggerSrc_Test"],
        _ => src,
    };

    private void LoadSelectedRecordDetails(RunRecord? record)
    {
        FilteredLogLines.Clear();
        TaskTrendBars.Clear();
        _rawFullLog = string.Empty;
        TaskStatsText = string.Empty;

        if (record is null)
        {
            return;
        }

        _rawFullLog = _state.HistoryStore.ReadLogText(record);
        if (string.IsNullOrWhiteSpace(_rawFullLog))
        {
            _rawFullLog = string.IsNullOrWhiteSpace(record.ErrorSummary)
                ? record.OutputSummary
                : $"{record.OutputSummary}\n[ERR] {record.ErrorSummary}".Trim();
        }

        ApplyLogFilter();

        TaskRunStats stats = _state.HistoryStore.GetTaskStats(record.TaskId, 20);
        TaskStatsText = L.IsEnglish
            ? $"Task Stats · Total: {stats.TotalRuns} | Success Rate: {stats.SuccessRatePercent:0.#}% | Avg Duration: {stats.AverageDurationMs:0} ms"
            : $"该任务统计 · 累计运行 {stats.TotalRuns} 次 | 成功率 {stats.SuccessRatePercent:0.#}% | 平均耗时 {stats.AverageDurationMs:0} ms";

        long maxDur = stats.RecentRuns.Count > 0 ? Math.Max(100, stats.RecentRuns.Max(static r => r.DurationMs ?? 50)) : 100;
        foreach (RunRecord item in stats.RecentRuns.Reverse())
        {
            double normalized = 8 + 24.0 * Math.Min(1.0, (item.DurationMs ?? 50) / (double)maxDur);
            string color = item.Status switch
            {
                RunStatus.Succeeded => "#10B981",
                RunStatus.Running => "#3B82F6",
                RunStatus.Skipped => "#9CA3AF",
                _ => "#EF4444",
            };
            TaskTrendBars.Add(new MiniRunBar(
                $"{item.StartedAt:MM-dd HH:mm:ss} · {LocalizeRunStatus(item.Status)} ({item.DurationMs ?? 0} ms)",
                color,
                normalized));
        }
    }

    private void ApplyLogFilter()
    {
        FilteredLogLines.Clear();
        if (string.IsNullOrEmpty(_rawFullLog))
        {
            return;
        }

        string kw = LogSearchKeyword.Trim();
        foreach (string raw in _rawFullLog.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            LogLineViewModel parsed = ParseLogLine(line);

            if (OnlyStderr && !parsed.IsStderr)
            {
                continue;
            }

            if (kw.Length > 0 && !line.Contains(kw, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            FilteredLogLines.Add(parsed);
        }
    }

    private static LogLineViewModel ParseLogLine(string line)
    {
        if (line.StartsWith('#'))
        {
            return new LogLineViewModel(line, string.Empty, "META", line, IsStderr: false, IsHeader: true);
        }

        if (line.Length >= 21 && line[0] == '[' && line[13] == ']' && line[15] == '[')
        {
            string ts = line[1..13];
            int endTag = line.IndexOf(']', 16);
            if (endTag > 16)
            {
                string tag = line[16..endTag];
                string body = endTag + 2 <= line.Length ? line[(endTag + 2)..] : string.Empty;
                bool isErr = string.Equals(tag, "ERR", StringComparison.OrdinalIgnoreCase);
                return new LogLineViewModel(line, ts, tag, body, isErr, IsHeader: false);
            }
        }

        bool fallbackErr = line.StartsWith("[ERR]", StringComparison.OrdinalIgnoreCase);
        return new LogLineViewModel(line, string.Empty, fallbackErr ? "ERR" : "OUT", line, fallbackErr, IsHeader: false);
    }

    private void OnExternalStateChanged()
    {
        RebuildFilterChoices(preserveSelection: true);
        ReloadRecords();
    }

    private void RebuildFilterChoicesAndRefresh()
    {
        RebuildFilterChoices(preserveSelection: true);
        ReloadRecords();
    }

    private void RebuildFilterChoices(bool preserveSelection)
    {
        _suppressReload = true;
        string? prevTask = preserveSelection ? SelectedTaskFilter?.Value : null;
        RunStatus? prevStatus = preserveSelection ? SelectedStatusFilter?.Value : null;
        bool isEn = L.IsEnglish;

        TaskFilters.Clear();
        TaskFilters.Add(new FilterChoice<string?>(null, isEn ? "All Tasks" : "全部任务"));
        foreach (TaskDefinition t in _state.Config.Tasks)
        {
            TaskFilters.Add(new FilterChoice<string?>(t.Id, t.Name));
        }

        StatusFilters.Clear();
        StatusFilters.Add(new FilterChoice<RunStatus?>(null, L["Tasks_FilterStatusAll"]));
        StatusFilters.Add(new FilterChoice<RunStatus?>(RunStatus.Succeeded, L["Status_Succeeded"]));
        StatusFilters.Add(new FilterChoice<RunStatus?>(RunStatus.Failed, L["Status_Failed"]));
        StatusFilters.Add(new FilterChoice<RunStatus?>(RunStatus.TimedOut, L["Status_TimedOut"]));
        StatusFilters.Add(new FilterChoice<RunStatus?>(RunStatus.Running, L["Status_Running"]));
        StatusFilters.Add(new FilterChoice<RunStatus?>(RunStatus.Skipped, L["Status_Skipped"]));

        SelectedTaskFilter = TaskFilters.FirstOrDefault(x => x.Value == prevTask) ?? TaskFilters[0];
        SelectedStatusFilter = StatusFilters.FirstOrDefault(x => x.Value == prevStatus) ?? StatusFilters[0];
        _suppressReload = false;
    }
}
