using System.Text.Json.Serialization;

namespace BootAssistant.Core.Models;

public sealed class TaskDefinition
{
    public string Id { get; set; } = NewTaskId();
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public string? GroupId { get; set; }
    public List<string> TagIds { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;

    public string ScriptPath { get; set; } = string.Empty;
    public int DelaySeconds { get; set; }
    public ScriptType ScriptType { get; set; } = ScriptType.Auto;
    public PowerShellEdition PowerShellEdition { get; set; } = PowerShellEdition.Default;
    public string? InterpreterOverride { get; set; }
    public string Arguments { get; set; } = string.Empty;
    public string? WorkingDirectory { get; set; }
    public Dictionary<string, string> EnvironmentVariables { get; set; } = [];

    public TaskExecutionOptions Options { get; set; } = new();
    public List<TriggerDefinition> Triggers { get; set; } = [];

    [JsonIgnore]
    public string ShortId => Id.Length <= 8 ? Id : Id[..8];

    [JsonIgnore]
    public bool ShouldSchedule => IsEnabled && Triggers.Any(static t => t.IsEnabled);

    [JsonIgnore]
    public bool RequiresElevation =>
        Options.RunWithHighestPrivileges || Triggers.Any(static t => t.IsEnabled && t.RequiresElevation);

    [JsonIgnore]
    public bool HasBootTrigger => Triggers.Any(static t => t.IsEnabled && t is BootTrigger);

    public string BuildScheduledTaskName()
    {
        string safeName = SanitizeScheduledTaskName(Name);
        if (string.IsNullOrWhiteSpace(safeName))
        {
            safeName = "Task";
        }

        if (safeName.Length > 40)
        {
            safeName = safeName[..40].TrimEnd('_', '-', ' ');
        }

        return $"{safeName}_{ShortId}";
    }

    public static string SanitizeScheduledTaskName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        // Windows Task Scheduler disallows \ / : * ? " < > |
        ReadOnlySpan<char> forbidden = ['\\', '/', ':', '*', '?', '"', '<', '>', '|', '\r', '\n', '\t'];
        Span<char> buf = stackalloc char[name.Length];
        int len = 0;
        foreach (char ch in name.Trim())
        {
            buf[len++] = forbidden.IndexOf(ch) >= 0 ? '_' : ch;
        }

        return new string(buf[..len]).Trim();
    }

    public static string NewTaskId() => Guid.NewGuid().ToString("N")[..12];
}

public sealed class TaskExecutionOptions
{
    private TaskWindowStyle _windowStyle = TaskWindowStyle.Hidden;

    public TaskWindowStyle WindowStyle
    {
        get => _windowStyle;
        set => _windowStyle = value;
    }

    public bool HideWindow
    {
        get => _windowStyle == TaskWindowStyle.Hidden;
        set
        {
            if (value)
            {
                _windowStyle = TaskWindowStyle.Hidden;
            }
            else if (_windowStyle == TaskWindowStyle.Hidden)
            {
                _windowStyle = TaskWindowStyle.Normal;
            }
        }
    }

    public int TimeoutSeconds { get; set; } = 0;
    public bool CaptureOutput { get; set; } = true;
    public MultiInstancePolicy MultiInstancePolicy { get; set; } = MultiInstancePolicy.IgnoreNew;
    public bool OnlyOnAcPower { get; set; }
    public bool StopOnBattery { get; set; }
    public bool StartWhenAvailable { get; set; } = true;
    public bool RunWithHighestPrivileges { get; set; }
    public LogRetentionPolicy? LogRetentionOverride { get; set; }
}

public sealed class LogRetentionPolicy
{
    public int MaxRunsPerTask { get; set; } = 50;
    public int MaxAgeDays { get; set; } = 30;
    public int MaxTotalSizeMb { get; set; } = 100;
}

public sealed class TaskGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public bool IsCollapsed { get; set; }
}

public sealed class TaskTag
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = string.Empty;
    public string ColorHex { get; set; } = "#3B82F6";
}
