using System.Globalization;
using System.Security;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using BootAssistant.Core;
using BootAssistant.Core.Models;
using BootAssistant.Core.Services;

namespace BootAssistant.Scheduling;

/// <summary>
/// Deterministically maps a <see cref="TaskDefinition"/> to Windows Task Scheduler 1.2 XML.
/// Embeds a metadata stamp in <c>&lt;Documentation&gt;</c> so sync/drift detection is fast and exact.
/// </summary>
public static partial class TaskXmlBuilder
{
    private const string TaskXmlNamespace = "http://schemas.microsoft.com/windows/2004/02/mit/task";
    private const string DocPrefix = "ba-v2:";

    public static string BuildXml(
        TaskDefinition task,
        string runnerExePath,
        string workingDirectory,
        DateTimeOffset now,
        string? currentUserOverride = null)
    {
        string currentUser = string.IsNullOrWhiteSpace(currentUserOverride)
            ? GetCurrentUserAccountName()
            : currentUserOverride;

        string bodyWithoutDoc = RenderTaskXml(task, runnerExePath, workingDirectory, now, currentUser, documentationStamp: "__HASH_PLACEHOLDER__");
        string hash = ComputeShortSha256(NormalizeCronBoundariesForHash(bodyWithoutDoc, task));
        string stamp = $"{DocPrefix}id={task.Id};hash={hash}";

        return bodyWithoutDoc.Replace("__HASH_PLACEHOLDER__", SecurityElement.Escape(stamp), StringComparison.Ordinal);
    }

    public static string ComputeExpectedHash(
        TaskDefinition task,
        string runnerExePath,
        string workingDirectory,
        DateTimeOffset now,
        string? currentUserOverride = null)
    {
        string currentUser = string.IsNullOrWhiteSpace(currentUserOverride)
            ? GetCurrentUserAccountName()
            : currentUserOverride;

        string bodyWithoutDoc = RenderTaskXml(task, runnerExePath, workingDirectory, now, currentUser, documentationStamp: "__HASH_PLACEHOLDER__");
        return ComputeShortSha256(NormalizeCronBoundariesForHash(bodyWithoutDoc, task));
    }

    public static (string? TaskId, string? ConfigHash, string? CommandPath) ExtractMetadataFromXml(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml))
        {
            return (null, null, null);
        }

        string? taskId = null;
        string? hash = null;
        string? cmd = null;

        Match docMatch = DocumentationRegex().Match(xml);
        if (docMatch.Success)
        {
            string doc = WebDecodeXml(docMatch.Groups["val"].Value.Trim());
            if (doc.StartsWith(DocPrefix, StringComparison.Ordinal))
            {
                foreach (string pair in doc[DocPrefix.Length..].Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = pair.IndexOf('=');
                    if (eq <= 0)
                    {
                        continue;
                    }

                    string k = pair[..eq];
                    string v = pair[(eq + 1)..];
                    if (k == "id")
                    {
                        taskId = v;
                    }
                    else if (k == "hash")
                    {
                        hash = v;
                    }
                }
            }
        }

        Match cmdMatch = CommandRegex().Match(xml);
        if (cmdMatch.Success)
        {
            cmd = WebDecodeXml(cmdMatch.Groups["val"].Value.Trim());
        }

        return (taskId, hash, cmd);
    }

    private static string RenderTaskXml(
        TaskDefinition task,
        string runnerExePath,
        string workingDirectory,
        DateTimeOffset now,
        string currentUser,
        string documentationStamp)
    {
        StringBuilder sb = new(2048);
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-16\"?>");
        sb.Append("<Task version=\"1.2\" xmlns=\"").Append(TaskXmlNamespace).AppendLine("\">");

        // 1. RegistrationInfo
        sb.AppendLine("  <RegistrationInfo>");
        sb.AppendLine("    <Author>BootAssistant</Author>");
        if (!string.IsNullOrWhiteSpace(task.Description))
        {
            sb.Append("    <Description>").Append(Escape(task.Description)).AppendLine("</Description>");
        }
        sb.Append("    <Documentation>").Append(documentationStamp).AppendLine("</Documentation>");
        sb.AppendLine("  </RegistrationInfo>");

        // 2. Triggers
        sb.AppendLine("  <Triggers>");
        foreach (TriggerDefinition trigger in task.Triggers)
        {
            RenderTrigger(sb, trigger, currentUser, now);
        }
        sb.AppendLine("  </Triggers>");

        // 3. Principals
        sb.AppendLine("  <Principals>");
        sb.AppendLine("    <Principal id=\"Author\">");
        if (task.HasBootTrigger)
        {
            sb.AppendLine("      <UserId>S-1-5-18</UserId>");
            sb.AppendLine("      <RunLevel>HighestAvailable</RunLevel>");
        }
        else
        {
            sb.Append("      <UserId>").Append(Escape(currentUser)).AppendLine("</UserId>");
            sb.AppendLine("      <LogonType>InteractiveToken</LogonType>");
            sb.Append("      <RunLevel>")
              .Append(task.Options.RunWithHighestPrivileges ? "HighestAvailable" : "LeastPrivilege")
              .AppendLine("</RunLevel>");
        }
        sb.AppendLine("    </Principal>");
        sb.AppendLine("  </Principals>");

        // 4. Settings (strict XSD sequence for settingsType in Task Scheduler 1.2)
        int? maxIdleMinutes = task.Triggers.OfType<IdleTrigger>().Where(static t => t.IsEnabled).Select(static t => (int?)t.IdleDurationMinutes).Max();

        sb.AppendLine("  <Settings>");
        sb.Append("    <MultipleInstancesPolicy>").Append(MapMultiInstance(task.Options.MultiInstancePolicy)).AppendLine("</MultipleInstancesPolicy>");
        sb.Append("    <DisallowStartIfOnBatteries>").Append(BoolXml(task.Options.OnlyOnAcPower)).AppendLine("</DisallowStartIfOnBatteries>");
        sb.Append("    <StopIfGoingOnBatteries>").Append(BoolXml(task.Options.StopOnBattery)).AppendLine("</StopIfGoingOnBatteries>");
        sb.AppendLine("    <AllowHardTerminate>true</AllowHardTerminate>");
        sb.Append("    <StartWhenAvailable>").Append(BoolXml(task.Options.StartWhenAvailable)).AppendLine("</StartWhenAvailable>");
        sb.AppendLine("    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>");

        if (maxIdleMinutes is { } idleMins)
        {
            sb.AppendLine("    <IdleSettings>");
            sb.Append("      <Duration>").Append(FormatMinutesDuration(Math.Max(1, idleMins))).AppendLine("</Duration>");
            sb.AppendLine("      <WaitTimeout>PT1H</WaitTimeout>");
            sb.AppendLine("      <StopOnIdleEnd>false</StopOnIdleEnd>");
            sb.AppendLine("      <RestartOnIdle>false</RestartOnIdle>");
            sb.AppendLine("    </IdleSettings>");
        }

        sb.AppendLine("    <AllowStartOnDemand>true</AllowStartOnDemand>");
        sb.Append("    <Enabled>").Append(BoolXml(task.IsEnabled)).AppendLine("</Enabled>");
        sb.AppendLine("    <Hidden>false</Hidden>");
        sb.AppendLine("    <RunOnlyIfIdle>false</RunOnlyIfIdle>");
        sb.AppendLine("    <WakeToRun>false</WakeToRun>");

        // Give Runner +60s buffer to kill child process tree cleanly and record TimedOut before OS forcibly terminates Runner
        string execLimit = task.Options.TimeoutSeconds > 0
            ? FormatSecondsDuration(task.Options.TimeoutSeconds + 60)
            : "PT0S";
        sb.Append("    <ExecutionTimeLimit>").Append(execLimit).AppendLine("</ExecutionTimeLimit>");
        sb.AppendLine("    <Priority>7</Priority>");
        sb.AppendLine("  </Settings>");

        // 5. Actions
        sb.AppendLine("  <Actions Context=\"Author\">");
        sb.AppendLine("    <Exec>");
        sb.Append("      <Command>").Append(Escape(runnerExePath)).AppendLine("</Command>");
        sb.Append("      <Arguments>run --id ").Append(Escape(InterpreterResolver.QuoteArgument(task.Id))).AppendLine(" --trigger schedule</Arguments>");
        sb.Append("      <WorkingDirectory>").Append(Escape(workingDirectory)).AppendLine("</WorkingDirectory>");
        sb.AppendLine("    </Exec>");
        sb.AppendLine("  </Actions>");
        sb.AppendLine("</Task>");

        return sb.ToString();
    }

    private static void RenderTrigger(StringBuilder sb, TriggerDefinition trigger, string currentUser, DateTimeOffset now)
    {
        switch (trigger)
        {
            case OneTimeTrigger once:
            {
                DateTimeOffset startAt = once.RunAt.AddSeconds(once.DelaySeconds);
                sb.AppendLine("    <TimeTrigger>");
                AppendStartEndEnabled(sb, startAt, once.EndBoundary, once.IsEnabled);
                AppendRandomDelay(sb, once.RandomDelaySeconds);
                sb.AppendLine("    </TimeTrigger>");
                break;
            }

            case IntervalTrigger interval:
            {
                DateTimeOffset anchor = interval.StartBoundary ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, now.Offset);
                DateTimeOffset startAt = anchor.AddSeconds(interval.DelaySeconds);
                int mins = Math.Clamp(interval.EveryMinutes, 1, 44640); // Task Scheduler Repetition Interval max is 31 days (44640m)
                sb.AppendLine("    <TimeTrigger>");
                sb.AppendLine("      <Repetition>");
                sb.Append("        <Interval>").Append(FormatMinutesDuration(mins)).AppendLine("</Interval>");
                sb.AppendLine("        <StopAtDurationEnd>false</StopAtDurationEnd>");
                sb.AppendLine("      </Repetition>");
                AppendStartEndEnabled(sb, startAt, interval.EndBoundary, interval.IsEnabled);
                AppendRandomDelay(sb, interval.RandomDelaySeconds);
                sb.AppendLine("    </TimeTrigger>");
                break;
            }

            case CronTrigger cron:
            {
                // Scheme B: calculate next Cron occurrence and register a single-shot TimeTrigger; Runner rolls forward on execution
                DateTimeOffset? next = CronHelper.GetNextOccurrence(cron, now);
                if (next is null)
                {
                    // Expired or unparseable: emit disabled placeholder TimeTrigger in the past
                    sb.AppendLine("    <TimeTrigger>");
                    sb.AppendLine("      <StartBoundary>2000-01-01T00:00:00</StartBoundary>");
                    sb.AppendLine("      <Enabled>false</Enabled>");
                    sb.AppendLine("    </TimeTrigger>");
                }
                else
                {
                    sb.AppendLine("    <TimeTrigger>");
                    AppendStartEndEnabled(sb, next.Value, cron.EndBoundary, cron.IsEnabled);
                    AppendRandomDelay(sb, cron.RandomDelaySeconds);
                    sb.AppendLine("    </TimeTrigger>");
                }
                break;
            }

            case DailyTrigger daily:
            {
                DateTimeOffset startAt = BuildCalendarStartBoundary(daily.StartBoundary, daily.TimeOfDay, daily.DelaySeconds, now.Offset);
                sb.AppendLine("    <CalendarTrigger>");
                AppendStartEndEnabled(sb, startAt, daily.EndBoundary, daily.IsEnabled);
                AppendRandomDelay(sb, daily.RandomDelaySeconds);
                sb.AppendLine("      <ScheduleByDay>");
                sb.Append("        <DaysInterval>").Append(Math.Max(1, daily.DaysInterval)).AppendLine("</DaysInterval>");
                sb.AppendLine("      </ScheduleByDay>");
                sb.AppendLine("    </CalendarTrigger>");
                break;
            }

            case WeeklyTrigger weekly:
            {
                DateTimeOffset startAt = BuildCalendarStartBoundary(weekly.StartBoundary, weekly.TimeOfDay, weekly.DelaySeconds, now.Offset);
                sb.AppendLine("    <CalendarTrigger>");
                AppendStartEndEnabled(sb, startAt, weekly.EndBoundary, weekly.IsEnabled);
                AppendRandomDelay(sb, weekly.RandomDelaySeconds);
                sb.AppendLine("      <ScheduleByWeek>");
                sb.Append("        <WeeksInterval>").Append(Math.Max(1, weekly.WeeksInterval)).AppendLine("</WeeksInterval>");
                sb.AppendLine("        <DaysOfWeek>");
                foreach (DayOfWeek day in Enum.GetValues<DayOfWeek>())
                {
                    if (weekly.DaysOfWeek.Contains(day))
                    {
                        sb.Append("          <").Append(day).AppendLine(" />");
                    }
                }
                sb.AppendLine("        </DaysOfWeek>");
                sb.AppendLine("      </ScheduleByWeek>");
                sb.AppendLine("    </CalendarTrigger>");
                break;
            }

            case MonthlyTrigger monthly:
            {
                DateTimeOffset startAt = BuildCalendarStartBoundary(monthly.StartBoundary, monthly.TimeOfDay, monthly.DelaySeconds, now.Offset);
                sb.AppendLine("    <CalendarTrigger>");
                AppendStartEndEnabled(sb, startAt, monthly.EndBoundary, monthly.IsEnabled);
                AppendRandomDelay(sb, monthly.RandomDelaySeconds);
                sb.AppendLine("      <ScheduleByMonth>");
                sb.AppendLine("        <DaysOfMonth>");
                foreach (int d in monthly.DaysOfMonth.Where(static x => x is >= 1 and <= 31).Distinct().OrderBy(static x => x))
                {
                    sb.Append("          <Day>").Append(d).AppendLine("</Day>");
                }
                if (monthly.RunOnLastDay)
                {
                    sb.AppendLine("          <Day>Last</Day>");
                }
                sb.AppendLine("        </DaysOfMonth>");
                sb.AppendLine("        <Months>");
                IReadOnlyList<int> months = monthly.Months.Count > 0
                    ? monthly.Months
                    : [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12];
                for (int m = 1; m <= 12; m++)
                {
                    if (months.Contains(m))
                    {
                        sb.Append("          <").Append(MonthElementName(m)).AppendLine(" />");
                    }
                }
                sb.AppendLine("        </Months>");
                sb.AppendLine("      </ScheduleByMonth>");
                sb.AppendLine("    </CalendarTrigger>");
                break;
            }

            case LogonTrigger logon:
            {
                sb.AppendLine("    <LogonTrigger>");
                AppendOptionalStartEndEnabled(sb, logon.StartBoundary, logon.EndBoundary, logon.IsEnabled);
                if (logon.CurrentUserOnly)
                {
                    sb.Append("      <UserId>").Append(Escape(currentUser)).AppendLine("</UserId>");
                }
                AppendDelay(sb, logon.DelaySeconds);
                sb.AppendLine("    </LogonTrigger>");
                break;
            }

            case BootTrigger boot:
            {
                sb.AppendLine("    <BootTrigger>");
                AppendOptionalStartEndEnabled(sb, boot.StartBoundary, boot.EndBoundary, boot.IsEnabled);
                AppendDelay(sb, boot.DelaySeconds);
                sb.AppendLine("    </BootTrigger>");
                break;
            }

            case SessionUnlockTrigger unlock:
            {
                sb.AppendLine("    <SessionStateChangeTrigger>");
                AppendOptionalStartEndEnabled(sb, unlock.StartBoundary, unlock.EndBoundary, unlock.IsEnabled);
                sb.AppendLine("      <StateChange>SessionUnlock</StateChange>");
                if (unlock.CurrentUserOnly)
                {
                    sb.Append("      <UserId>").Append(Escape(currentUser)).AppendLine("</UserId>");
                }
                AppendDelay(sb, unlock.DelaySeconds);
                sb.AppendLine("    </SessionStateChangeTrigger>");
                break;
            }

            case IdleTrigger idle:
            {
                sb.AppendLine("    <IdleTrigger>");
                AppendOptionalStartEndEnabled(sb, idle.StartBoundary, idle.EndBoundary, idle.IsEnabled);
                sb.AppendLine("    </IdleTrigger>");
                break;
            }

            case NetworkConnectedTrigger network:
            {
                string xpath = string.IsNullOrWhiteSpace(network.NetworkNameFilter)
                    ? "*[System[Provider[@Name='Microsoft-Windows-NetworkProfile'] and EventID=10000]]"
                    : $"*[System[Provider[@Name='Microsoft-Windows-NetworkProfile'] and EventID=10000] and EventData[Data[@Name='Name']='{EscapeSingleQuotes(network.NetworkNameFilter.Trim())}']]";

                string subscriptionRaw =
                    $"<QueryList><Query Id=\"0\" Path=\"Microsoft-Windows-NetworkProfile/Operational\">" +
                    $"<Select Path=\"Microsoft-Windows-NetworkProfile/Operational\">{xpath}</Select>" +
                    $"</Query></QueryList>";

                sb.AppendLine("    <EventTrigger>");
                AppendOptionalStartEndEnabled(sb, network.StartBoundary, network.EndBoundary, network.IsEnabled);
                sb.Append("      <Subscription>").Append(Escape(subscriptionRaw)).AppendLine("</Subscription>");
                AppendDelay(sb, network.DelaySeconds);
                sb.AppendLine("    </EventTrigger>");
                break;
            }
        }
    }

    private static string NormalizeCronBoundariesForHash(string xml, TaskDefinition task)
    {
        if (!task.Triggers.Any(static t => t is CronTrigger))
        {
            return xml;
        }

        // Replace volatile TimeTrigger StartBoundary timestamps with stable Cron expressions for config drift hashing
        StringBuilder cronSummary = new();
        foreach (CronTrigger ct in task.Triggers.OfType<CronTrigger>())
        {
            cronSummary.Append(ct.Expression).Append('|').Append(ct.IncludeSeconds).Append('|').Append(ct.IsEnabled).Append('|').Append(ct.DelaySeconds).Append(';');
        }

        return StartBoundaryRegex().Replace(xml, "<StartBoundary>CRON</StartBoundary>") + cronSummary;
    }

    private static DateTimeOffset BuildCalendarStartBoundary(DateTimeOffset? customStart, TimeOnly timeOfDay, int delaySeconds, TimeSpan offset)
    {
        DateTime baseDate = customStart?.Date ?? new DateTime(2026, 1, 1);
        DateTimeOffset dto = new(baseDate.Year, baseDate.Month, baseDate.Day,
            timeOfDay.Hour, timeOfDay.Minute, timeOfDay.Second, customStart?.Offset ?? offset);
        return dto.AddSeconds(delaySeconds);
    }

    private static void AppendStartEndEnabled(StringBuilder sb, DateTimeOffset start, DateTimeOffset? end, bool enabled)
    {
        sb.Append("      <StartBoundary>").Append(FormatIsoTimestamp(start)).AppendLine("</StartBoundary>");
        if (end is { } e)
        {
            sb.Append("      <EndBoundary>").Append(FormatIsoTimestamp(e)).AppendLine("</EndBoundary>");
        }
        sb.Append("      <Enabled>").Append(BoolXml(enabled)).AppendLine("</Enabled>");
    }

    private static void AppendOptionalStartEndEnabled(StringBuilder sb, DateTimeOffset? start, DateTimeOffset? end, bool enabled)
    {
        if (start is { } s)
        {
            sb.Append("      <StartBoundary>").Append(FormatIsoTimestamp(s)).AppendLine("</StartBoundary>");
        }
        if (end is { } e)
        {
            sb.Append("      <EndBoundary>").Append(FormatIsoTimestamp(e)).AppendLine("</EndBoundary>");
        }
        sb.Append("      <Enabled>").Append(BoolXml(enabled)).AppendLine("</Enabled>");
    }

    private static void AppendDelay(StringBuilder sb, int seconds)
    {
        if (seconds > 0)
        {
            sb.Append("      <Delay>").Append(FormatSecondsDuration(seconds)).AppendLine("</Delay>");
        }
    }

    private static void AppendRandomDelay(StringBuilder sb, int seconds)
    {
        if (seconds > 0)
        {
            sb.Append("      <RandomDelay>").Append(FormatSecondsDuration(seconds)).AppendLine("</RandomDelay>");
        }
    }

    public static string FormatSecondsDuration(int totalSeconds)
    {
        if (totalSeconds <= 0)
        {
            return "PT0S";
        }

        TimeSpan ts = TimeSpan.FromSeconds(totalSeconds);
        StringBuilder sb = new("P");
        if (ts.Days > 0)
        {
            sb.Append(ts.Days).Append('D');
        }

        if (ts.Hours > 0 || ts.Minutes > 0 || ts.Seconds > 0 || ts.Days == 0)
        {
            sb.Append('T');
            if (ts.Hours > 0)
            {
                sb.Append(ts.Hours).Append('H');
            }
            if (ts.Minutes > 0)
            {
                sb.Append(ts.Minutes).Append('M');
            }
            if (ts.Seconds > 0 || (ts.Days == 0 && ts.Hours == 0 && ts.Minutes == 0))
            {
                sb.Append(ts.Seconds).Append('S');
            }
        }

        return sb.ToString();
    }

    public static string FormatMinutesDuration(int totalMinutes) => FormatSecondsDuration(totalMinutes * 60);

    private static string FormatIsoTimestamp(DateTimeOffset dto)
        => dto.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    private static string MapMultiInstance(MultiInstancePolicy policy) => policy switch
    {
        MultiInstancePolicy.IgnoreNew => "IgnoreNew",
        MultiInstancePolicy.Queue => "Queue",
        MultiInstancePolicy.Parallel => "Parallel",
        MultiInstancePolicy.StopExisting => "StopExisting",
        _ => "IgnoreNew",
    };

    private static string MonthElementName(int month) => month switch
    {
        1 => "January",
        2 => "February",
        3 => "March",
        4 => "April",
        5 => "May",
        6 => "June",
        7 => "July",
        8 => "August",
        9 => "September",
        10 => "October",
        11 => "November",
        _ => "December",
    };

    private static string BoolXml(bool val) => val ? "true" : "false";

    private static string Escape(string value) => SecurityElement.Escape(value) ?? string.Empty;

    private static string EscapeSingleQuotes(string value) => value.Replace("'", "&apos;", StringComparison.Ordinal);

    private static string WebDecodeXml(string text) =>
        text.Replace("&lt;", "<", StringComparison.Ordinal)
            .Replace("&gt;", ">", StringComparison.Ordinal)
            .Replace("&quot;", "\"", StringComparison.Ordinal)
            .Replace("&apos;", "'", StringComparison.Ordinal)
            .Replace("&amp;", "&", StringComparison.Ordinal);

    private static string ComputeShortSha256(string content)
    {
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(content));
        return Convert.ToHexStringLower(bytes)[..16];
    }

    public static string GetCurrentUserAccountName()
    {
        try
        {
            using WindowsIdentity id = WindowsIdentity.GetCurrent();
            if (!string.IsNullOrWhiteSpace(id.Name))
            {
                return id.Name;
            }
        }
        catch
        {
            // Fallback below
        }

        string domain = Environment.UserDomainName;
        string user = Environment.UserName;
        return string.IsNullOrWhiteSpace(domain) ? user : $@"{domain}\{user}";
    }

    [GeneratedRegex(@"<Documentation>(?<val>[^<]*)</Documentation>", RegexOptions.IgnoreCase)]
    private static partial Regex DocumentationRegex();

    [GeneratedRegex(@"<Command>(?<val>[^<]*)</Command>", RegexOptions.IgnoreCase)]
    private static partial Regex CommandRegex();

    [GeneratedRegex(@"<StartBoundary>[^<]*</StartBoundary>", RegexOptions.IgnoreCase)]
    private static partial Regex StartBoundaryRegex();
}
