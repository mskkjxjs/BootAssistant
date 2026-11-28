using BootAssistant.Core.Models;
using BootAssistant.Core.Services;
using BootAssistant.Scheduling;
using Xunit;

namespace BootAssistant.Tests;

public sealed class CronAndSchedulingTests
{
    [Fact]
    public void CronHelper_CalculatesNextFiveRunsAndSummaryAccurately()
    {
        TimeZoneInfo tzUtc8 = TimeZoneInfo.CreateCustomTimeZone("UTC+8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
        DateTimeOffset baseline = new(2026, 11, 28, 8, 0, 0, TimeSpan.FromHours(8)); // Saturday
        IReadOnlyList<DateTimeOffset> next5 = CronHelper.GetNextOccurrences("0 9 * * 1-5", includeSeconds: false, baseline, count: 5, timeZone: tzUtc8);

        Assert.Equal(5, next5.Count);
        // Next Monday is 2026-11-30 09:00
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 9, 0, 0, TimeSpan.FromHours(8)), next5[0]);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(8)), next5[1]);

        string descZh = CronHelper.DescribeCron("0 9 * * 1-5", false, isEnglish: false);
        Assert.Contains("09:00", descZh);
    }

    [Fact]
    public void MonthlyTrigger_RunOnLastDay_HandlesFebruaryCorrectly()
    {
        MonthlyTrigger trigger = new()
        {
            TimeOfDay = new TimeOnly(22, 0),
            DaysOfMonth = [],
            RunOnLastDay = true,
        };

        DateTimeOffset febStart = new(2026, 2, 10, 12, 0, 0, TimeSpan.Zero); // 2026 non-leap year -> Feb 28
        DateTimeOffset? next = CronHelper.ComputeNextTriggerTime(trigger, febStart);
        Assert.Equal(new DateTimeOffset(2026, 2, 28, 22, 0, 0, TimeSpan.Zero), next);
    }

    [Fact]
    public void TaskXmlBuilder_GeneratesValidXmlAndStableHashForCronTasks()
    {
        TaskDefinition task = new()
        {
            Id = "abc123456789",
            Name = "CronSyncTest",
            Description = "Test XML & escaping <tag>",
            ScriptPath = @"data\scripts\job.ps1",
            Options = new TaskExecutionOptions
            {
                TimeoutSeconds = 120,
                MultiInstancePolicy = MultiInstancePolicy.IgnoreNew,
                OnlyOnAcPower = true,
            },
            Triggers =
            [
                new CronTrigger { Expression = "*/5 * * * *", DelaySeconds = 10 },
                new NetworkConnectedTrigger { NetworkNameFilter = "HomeNet" },
            ],
        };

        DateTimeOffset t1 = new(2026, 11, 28, 10, 1, 0, TimeSpan.FromHours(8));
        DateTimeOffset t2 = new(2026, 11, 28, 10, 6, 0, TimeSpan.FromHours(8));

        string xml1 = TaskXmlBuilder.BuildXml(task, @"D:\App\BootAssistant.Runner.exe", @"D:\App", t1, @"PC\User");
        string xml2 = TaskXmlBuilder.BuildXml(task, @"D:\App\BootAssistant.Runner.exe", @"D:\App", t2, @"PC\User");

        (string? id1, string? hash1, string? cmd1) = TaskXmlBuilder.ExtractMetadataFromXml(xml1);
        (string? id2, string? hash2, _) = TaskXmlBuilder.ExtractMetadataFromXml(xml2);

        Assert.Equal("abc123456789", id1);
        Assert.Equal("abc123456789", id2);
        // Hash stays identical even after Cron StartBoundary rolls forward!
        Assert.Equal(hash1, hash2);
        Assert.Equal(@"D:\App\BootAssistant.Runner.exe", cmd1);
        Assert.Contains("<EventTrigger>", xml1);
        Assert.Contains("EventID=10000", xml1);
        Assert.Contains("PT3M", xml1); // 120s + 60s safety limit = 180s = PT3M
    }
}
