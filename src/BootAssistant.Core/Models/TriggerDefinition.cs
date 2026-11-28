using System.Text.Json.Serialization;

namespace BootAssistant.Core.Models;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(OneTimeTrigger), "once")]
[JsonDerivedType(typeof(IntervalTrigger), "interval")]
[JsonDerivedType(typeof(DailyTrigger), "daily")]
[JsonDerivedType(typeof(WeeklyTrigger), "weekly")]
[JsonDerivedType(typeof(MonthlyTrigger), "monthly")]
[JsonDerivedType(typeof(CronTrigger), "cron")]
[JsonDerivedType(typeof(LogonTrigger), "logon")]
[JsonDerivedType(typeof(BootTrigger), "boot")]
[JsonDerivedType(typeof(SessionUnlockTrigger), "unlock")]
[JsonDerivedType(typeof(IdleTrigger), "idle")]
[JsonDerivedType(typeof(NetworkConnectedTrigger), "network")]
public abstract class TriggerDefinition
{
    public string Id { get; set; } = NewShortId();
    public bool IsEnabled { get; set; } = true;
    public int DelaySeconds { get; set; }
    public int RandomDelaySeconds { get; set; }
    public DateTimeOffset? StartBoundary { get; set; }
    public DateTimeOffset? EndBoundary { get; set; }

    [JsonIgnore]
    public virtual bool RequiresElevation => false;

    [JsonIgnore]
    public abstract string KindKey { get; }

    public static string NewShortId() => Guid.NewGuid().ToString("N")[..8];
}

public sealed class OneTimeTrigger : TriggerDefinition
{
    public DateTimeOffset RunAt { get; set; } = DateTimeOffset.Now.AddHours(1);

    [JsonIgnore]
    public override string KindKey => "once";
}

public sealed class IntervalTrigger : TriggerDefinition
{
    public int EveryMinutes { get; set; } = 30;

    [JsonIgnore]
    public override string KindKey => "interval";
}

public sealed class DailyTrigger : TriggerDefinition
{
    public TimeOnly TimeOfDay { get; set; } = new(9, 0);
    public int DaysInterval { get; set; } = 1;

    [JsonIgnore]
    public override string KindKey => "daily";
}

public sealed class WeeklyTrigger : TriggerDefinition
{
    public TimeOnly TimeOfDay { get; set; } = new(9, 0);
    public int WeeksInterval { get; set; } = 1;
    public List<DayOfWeek> DaysOfWeek { get; set; } = [DayOfWeek.Monday];

    [JsonIgnore]
    public override string KindKey => "weekly";
}

public sealed class MonthlyTrigger : TriggerDefinition
{
    public TimeOnly TimeOfDay { get; set; } = new(9, 0);
    public List<int> DaysOfMonth { get; set; } = [1];
    public bool RunOnLastDay { get; set; }
    public List<int> Months { get; set; } = [];

    [JsonIgnore]
    public override string KindKey => "monthly";
}

public sealed class CronTrigger : TriggerDefinition
{
    public string Expression { get; set; } = "0 9 * * 1-5";
    public bool IncludeSeconds { get; set; }

    [JsonIgnore]
    public override string KindKey => "cron";
}

public sealed class LogonTrigger : TriggerDefinition
{
    public bool CurrentUserOnly { get; set; } = true;

    [JsonIgnore]
    public override bool RequiresElevation => !CurrentUserOnly;

    [JsonIgnore]
    public override string KindKey => "logon";
}

public sealed class BootTrigger : TriggerDefinition
{
    [JsonIgnore]
    public override bool RequiresElevation => true;

    [JsonIgnore]
    public override string KindKey => "boot";
}

public sealed class SessionUnlockTrigger : TriggerDefinition
{
    public bool CurrentUserOnly { get; set; } = true;

    /// <summary>Windows Task Scheduler requires elevation to register SessionStateChangeTrigger.</summary>
    [JsonIgnore]
    public override bool RequiresElevation => true;

    [JsonIgnore]
    public override string KindKey => "unlock";
}

public sealed class IdleTrigger : TriggerDefinition
{
    public int IdleDurationMinutes { get; set; } = 10;

    [JsonIgnore]
    public override string KindKey => "idle";
}

public sealed class NetworkConnectedTrigger : TriggerDefinition
{
    /// <summary>Optional SSID / network profile name filter (matches Event ID 10000 Data[@Name='Name']).</summary>
    public string? NetworkNameFilter { get; set; }

    [JsonIgnore]
    public override string KindKey => "network";
}
