namespace BootAssistant.Core.Models;

public sealed class RunRecord
{
    public string RunId { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string TaskId { get; set; } = string.Empty;
    public string TaskNameSnapshot { get; set; } = string.Empty;
    public string TriggerSource { get; set; } = "schedule";
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset? EndedAt { get; set; }
    public long? DurationMs { get; set; }
    public int? ExitCode { get; set; }
    public RunStatus Status { get; set; } = RunStatus.Running;
    public string? LogRelativePath { get; set; }
    public string OutputSummary { get; set; } = string.Empty;
    public string ErrorSummary { get; set; } = string.Empty;
}

public sealed class HistoryQueryFilter
{
    public string? TaskId { get; set; }
    public RunStatus? Status { get; set; }
    public string? SearchKeyword { get; set; }
    public DateTimeOffset? FromTime { get; set; }
    public DateTimeOffset? ToTime { get; set; }
    public int PageIndex { get; set; }
    public int PageSize { get; set; } = 50;
}

public sealed record HistoryPageResult(IReadOnlyList<RunRecord> Items, int TotalCount);

public sealed record OverviewRunStats(
    int SucceededLast24h,
    int FailedLast24h,
    int RunningNow,
    IReadOnlyList<RunRecord> RecentFailures);

public sealed record TaskRunStats(
    int TotalRuns,
    int SucceededRuns,
    int FailedRuns,
    double SuccessRatePercent,
    double AverageDurationMs,
    IReadOnlyList<RunRecord> RecentRuns);
