using Cronos;
using BootAssistant.Core.Models;

namespace BootAssistant.Core.Services;

/// <summary>
/// Cron expression parsing, next-occurrence calculation, human-readable summary, and trigger next-run computation.
/// </summary>
public static class CronHelper
{
    public static bool TryParse(string expression, bool includeSeconds, out CronExpression? cron, out string? errorMessage)
    {
        cron = null;
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(expression))
        {
            errorMessage = "Cron expression cannot be empty.";
            return false;
        }

        try
        {
            CronFormat format = includeSeconds ? CronFormat.IncludeSeconds : CronFormat.Standard;
            cron = CronExpression.Parse(expression.Trim(), format);
            return true;
        }
        catch (CronFormatException ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    public static DateTimeOffset? GetNextOccurrence(CronTrigger trigger, DateTimeOffset from, TimeZoneInfo? timeZone = null)
    {
        if (!TryParse(trigger.Expression, trigger.IncludeSeconds, out CronExpression? cron, out _) || cron is null)
        {
            return null;
        }

        TimeZoneInfo tz = timeZone ?? TimeZoneInfo.Local;
        DateTimeOffset effectiveFrom = trigger.StartBoundary is { } start && start > from ? start.AddSeconds(-1) : from;
        DateTimeOffset? next = cron.GetNextOccurrence(effectiveFrom, tz);
        if (next is null)
        {
            return null;
        }

        if (trigger.DelaySeconds > 0)
        {
            next = next.Value.AddSeconds(trigger.DelaySeconds);
        }

        if (trigger.EndBoundary is { } end && next.Value > end)
        {
            return null;
        }

        return next;
    }

    public static IReadOnlyList<DateTimeOffset> GetNextOccurrences(
        string expression,
        bool includeSeconds,
        DateTimeOffset from,
        int count = 5,
        TimeZoneInfo? timeZone = null)
    {
        if (!TryParse(expression, includeSeconds, out CronExpression? cron, out _) || cron is null || count <= 0)
        {
            return [];
        }

        TimeZoneInfo tz = timeZone ?? TimeZoneInfo.Local;
        List<DateTimeOffset> results = new(count);
        DateTimeOffset cursor = from;

        for (int i = 0; i < count; i++)
        {
            DateTimeOffset? next = cron.GetNextOccurrence(cursor, tz);
            if (next is null)
            {
                break;
            }

            results.Add(next.Value);
            cursor = next.Value;
        }

        return results;
    }

    public static string DescribeCron(string expression, bool includeSeconds, bool isEnglish)
    {
        if (!TryParse(expression, includeSeconds, out _, out string? error))
        {
            return isEnglish ? $"Invalid Cron: {error}" : $"无效的 Cron 表达式：{error}";
        }

        string[] parts = expression.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int offset = includeSeconds ? 1 : 0;
        if (parts.Length < 5 + offset)
        {
            return expression;
        }

        string sec = includeSeconds ? parts[0] : "0";
        string min = parts[offset];
        string hour = parts[offset + 1];
        string dom = parts[offset + 2];
        string mon = parts[offset + 3];
        string dow = parts[offset + 4];

        if (min.StartsWith("*/", StringComparison.Ordinal) && hour == "*" && dom == "*" && mon == "*" && dow == "*")
        {
            string step = min[2..];
            return isEnglish ? $"Every {step} minute(s)" : $"每隔 {step} 分钟运行";
        }

        if (min == "*" && hour == "*" && dom == "*" && mon == "*" && dow == "*")
        {
            return isEnglish ? "Every minute" : "每分钟运行";
        }

        if (int.TryParse(min, out int m) && int.TryParse(hour, out int h) && (!includeSeconds || sec == "0"))
        {
            string timeText = $"{h:D2}:{m:D2}";
            if (dom == "*" && mon == "*" && dow == "*")
            {
                return isEnglish ? $"Daily at {timeText}" : $"每天 {timeText} 运行";
            }

            if (dom == "*" && mon == "*" && dow == "1-5")
            {
                return isEnglish ? $"Weekdays (Mon–Fri) at {timeText}" : $"工作日（周一至周五）{timeText} 运行";
            }

            if (dom != "*" && mon == "*" && dow == "*")
            {
                return isEnglish ? $"Day {dom} of every month at {timeText}" : $"每月 {dom} 日 {timeText} 运行";
            }
        }

        return isEnglish ? $"Cron schedule ({expression.Trim()})" : $"Cron 计划（{expression.Trim()}）";
    }

    public static DateTimeOffset? ComputeNextTriggerTime(TriggerDefinition trigger, DateTimeOffset now)
    {
        if (!trigger.IsEnabled)
        {
            return null;
        }

        if (trigger.EndBoundary is { } end && end <= now)
        {
            return null;
        }

        DateTimeOffset baseline = trigger.StartBoundary is { } start && start > now ? start : now;

        return trigger switch
        {
            OneTimeTrigger once => once.RunAt.AddSeconds(once.DelaySeconds) > now
                ? once.RunAt.AddSeconds(once.DelaySeconds)
                : null,

            IntervalTrigger interval => ComputeNextInterval(interval, now),

            DailyTrigger daily => ComputeNextDaily(daily, baseline),

            WeeklyTrigger weekly => ComputeNextWeekly(weekly, baseline),

            MonthlyTrigger monthly => ComputeNextMonthly(monthly, baseline),

            CronTrigger cron => GetNextOccurrence(cron, now),

            _ => null, // Event-driven triggers (Logon, Boot, Unlock, Idle, Network) do not have a fixed calendar time
        };
    }

    public static DateTimeOffset? ComputeNextTaskTime(TaskDefinition task, DateTimeOffset now)
    {
        if (!task.IsEnabled)
        {
            return null;
        }

        DateTimeOffset? earliest = null;
        foreach (TriggerDefinition trigger in task.Triggers)
        {
            DateTimeOffset? candidate = ComputeNextTriggerTime(trigger, now);
            if (candidate is not null && (earliest is null || candidate.Value < earliest.Value))
            {
                earliest = candidate;
            }
        }

        return earliest;
    }

    public static string SummarizeTrigger(TriggerDefinition trigger, bool isEnglish)
    {
        string core = trigger switch
        {
            LogonTrigger logon => logon.CurrentUserOnly
                ? (isEnglish ? "At logon" : "用户登录时")
                : (isEnglish ? "At any user logon" : "任意用户登录时"),
            BootTrigger => isEnglish ? "At system startup" : "系统开机时",
            SessionUnlockTrigger => isEnglish ? "On workstation unlock" : "工作站解锁时",
            IdleTrigger idle => isEnglish ? $"When idle ({idle.IdleDurationMinutes}m)" : $"系统空闲 {idle.IdleDurationMinutes} 分钟时",
            NetworkConnectedTrigger net => string.IsNullOrWhiteSpace(net.NetworkNameFilter)
                ? (isEnglish ? "On network connected" : "网络连接成功时")
                : (isEnglish ? $"On network '{net.NetworkNameFilter}'" : $"连接网络「{net.NetworkNameFilter}」时"),
            OneTimeTrigger once => isEnglish
                ? $"Once at {once.RunAt:yyyy-MM-dd HH:mm}"
                : $"单次：{once.RunAt:yyyy-MM-dd HH:mm}",
            IntervalTrigger interval => interval.EveryMinutes % 60 == 0 && interval.EveryMinutes >= 60
                ? (isEnglish ? $"Every {interval.EveryMinutes / 60}h" : $"每 {interval.EveryMinutes / 60} 小时")
                : (isEnglish ? $"Every {interval.EveryMinutes}m" : $"每 {interval.EveryMinutes} 分钟"),
            DailyTrigger daily => daily.DaysInterval <= 1
                ? (isEnglish ? $"Daily at {daily.TimeOfDay:HH:mm}" : $"每天 {daily.TimeOfDay:HH:mm}")
                : (isEnglish ? $"Every {daily.DaysInterval}d at {daily.TimeOfDay:HH:mm}" : $"每 {daily.DaysInterval} 天 {daily.TimeOfDay:HH:mm}"),
            WeeklyTrigger weekly => isEnglish
                ? $"Weekly ({FormatDays(weekly.DaysOfWeek, true)}) {weekly.TimeOfDay:HH:mm}"
                : $"每周（{FormatDays(weekly.DaysOfWeek, false)}）{weekly.TimeOfDay:HH:mm}",
            MonthlyTrigger monthly => isEnglish
                ? $"Monthly ({FormatMonthDays(monthly, true)}) {monthly.TimeOfDay:HH:mm}"
                : $"每月（{FormatMonthDays(monthly, false)}）{monthly.TimeOfDay:HH:mm}",
            CronTrigger cron => DescribeCron(cron.Expression, cron.IncludeSeconds, isEnglish),
            _ => trigger.KindKey,
        };

        if (trigger.DelaySeconds > 0)
        {
            core += isEnglish ? $" (+{trigger.DelaySeconds}s)" : $"（延迟 {trigger.DelaySeconds}s）";
        }

        return core;
    }

    public static string SummarizeTriggers(IReadOnlyList<TriggerDefinition> triggers, bool isEnglish)
    {
        List<TriggerDefinition> enabled = triggers.Where(static t => t.IsEnabled).ToList();
        if (enabled.Count == 0)
        {
            return isEnglish ? "No active triggers" : "无启用触发器";
        }

        if (enabled.Count == 1)
        {
            return SummarizeTrigger(enabled[0], isEnglish);
        }

        return isEnglish
            ? $"{SummarizeTrigger(enabled[0], true)} +{enabled.Count - 1} more"
            : $"{SummarizeTrigger(enabled[0], false)} 等 {enabled.Count} 个";
    }

    private static DateTimeOffset ComputeNextInterval(IntervalTrigger interval, DateTimeOffset now)
    {
        int mins = Math.Max(1, interval.EveryMinutes);
        DateTimeOffset anchor = interval.StartBoundary ?? new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, now.Offset);
        if (anchor > now)
        {
            return anchor.AddSeconds(interval.DelaySeconds);
        }

        double elapsedMinutes = (now - anchor).TotalMinutes;
        long steps = (long)Math.Floor(elapsedMinutes / mins) + 1;
        return anchor.AddMinutes(steps * mins).AddSeconds(interval.DelaySeconds);
    }

    private static DateTimeOffset ComputeNextDaily(DailyTrigger daily, DateTimeOffset baseline)
    {
        int interval = Math.Max(1, daily.DaysInterval);
        DateTime candidateDate = baseline.Date;
        DateTimeOffset candidate = new(candidateDate.Year, candidateDate.Month, candidateDate.Day,
            daily.TimeOfDay.Hour, daily.TimeOfDay.Minute, daily.TimeOfDay.Second, baseline.Offset);

        if (candidate <= baseline)
        {
            candidate = candidate.AddDays(interval);
        }

        return candidate.AddSeconds(daily.DelaySeconds);
    }

    private static DateTimeOffset? ComputeNextWeekly(WeeklyTrigger weekly, DateTimeOffset baseline)
    {
        if (weekly.DaysOfWeek.Count == 0)
        {
            return null;
        }

        for (int dayOffset = 0; dayOffset <= 14 * Math.Max(1, weekly.WeeksInterval); dayOffset++)
        {
            DateTime date = baseline.Date.AddDays(dayOffset);
            if (!weekly.DaysOfWeek.Contains(date.DayOfWeek))
            {
                continue;
            }

            DateTimeOffset candidate = new(date.Year, date.Month, date.Day,
                weekly.TimeOfDay.Hour, weekly.TimeOfDay.Minute, weekly.TimeOfDay.Second, baseline.Offset);
            if (candidate > baseline)
            {
                return candidate.AddSeconds(weekly.DelaySeconds);
            }
        }

        return null;
    }

    private static DateTimeOffset? ComputeNextMonthly(MonthlyTrigger monthly, DateTimeOffset baseline)
    {
        if (monthly.DaysOfMonth.Count == 0 && !monthly.RunOnLastDay)
        {
            return null;
        }

        for (int monthOffset = 0; monthOffset <= 24; monthOffset++)
        {
            DateTime firstOfMonth = new DateTime(baseline.Year, baseline.Month, 1).AddMonths(monthOffset);
            if (monthly.Months.Count > 0 && !monthly.Months.Contains(firstOfMonth.Month))
            {
                continue;
            }

            int daysInMonth = DateTime.DaysInMonth(firstOfMonth.Year, firstOfMonth.Month);
            SortedSet<int> validDays = [];
            foreach (int d in monthly.DaysOfMonth)
            {
                if (d >= 1 && d <= daysInMonth)
                {
                    validDays.Add(d);
                }
            }

            if (monthly.RunOnLastDay)
            {
                validDays.Add(daysInMonth);
            }

            foreach (int day in validDays)
            {
                DateTimeOffset candidate = new(firstOfMonth.Year, firstOfMonth.Month, day,
                    monthly.TimeOfDay.Hour, monthly.TimeOfDay.Minute, monthly.TimeOfDay.Second, baseline.Offset);
                if (candidate > baseline)
                {
                    return candidate.AddSeconds(monthly.DelaySeconds);
                }
            }
        }

        return null;
    }

    private static string FormatDays(IReadOnlyList<DayOfWeek> days, bool isEnglish)
    {
        if (days.Count == 0)
        {
            return "-";
        }

        return string.Join(isEnglish ? "," : "、", days.OrderBy(static d => ((int)d + 6) % 7).Select(d => (d, isEnglish) switch
        {
            (DayOfWeek.Monday, true) => "Mon",
            (DayOfWeek.Tuesday, true) => "Tue",
            (DayOfWeek.Wednesday, true) => "Wed",
            (DayOfWeek.Thursday, true) => "Thu",
            (DayOfWeek.Friday, true) => "Fri",
            (DayOfWeek.Saturday, true) => "Sat",
            (DayOfWeek.Sunday, true) => "Sun",
            (DayOfWeek.Monday, false) => "一",
            (DayOfWeek.Tuesday, false) => "二",
            (DayOfWeek.Wednesday, false) => "三",
            (DayOfWeek.Thursday, false) => "四",
            (DayOfWeek.Friday, false) => "五",
            (DayOfWeek.Saturday, false) => "六",
            _ => "日",
        }));
    }

    private static string FormatMonthDays(MonthlyTrigger monthly, bool isEnglish)
    {
        List<string> parts = monthly.DaysOfMonth.OrderBy(static x => x).Select(x => isEnglish ? $"{x}" : $"{x}日").ToList();
        if (monthly.RunOnLastDay)
        {
            parts.Add(isEnglish ? "Last" : "月末");
        }

        return parts.Count == 0 ? "-" : string.Join(",", parts);
    }
}
