using System.Text.Json.Serialization;

namespace BootAssistant.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter<ScriptType>))]
public enum ScriptType
{
    Auto,
    PowerShell,
    Batch,
    Python,
    JavaScript,
    VBScript,
    Executable,
    Custom,
}

[JsonConverter(typeof(JsonStringEnumConverter<PowerShellEdition>))]
public enum PowerShellEdition
{
    Default,
    WindowsPowerShell51,
    PowerShell7,
}

[JsonConverter(typeof(JsonStringEnumConverter<MultiInstancePolicy>))]
public enum MultiInstancePolicy
{
    IgnoreNew,
    Queue,
    Parallel,
    StopExisting,
}

[JsonConverter(typeof(JsonStringEnumConverter<RunStatus>))]
public enum RunStatus
{
    Running,
    Succeeded,
    Failed,
    TimedOut,
    Killed,
    Skipped,
}

[JsonConverter(typeof(JsonStringEnumConverter<AppThemePreference>))]
public enum AppThemePreference
{
    System,
    Light,
    Dark,
}

[JsonConverter(typeof(JsonStringEnumConverter<TaskWindowStyle>))]
public enum TaskWindowStyle
{
    Hidden,
    Minimized,
    Normal,
    Maximized,
}

[JsonConverter(typeof(JsonStringEnumConverter<TemplateParamKind>))]
public enum TemplateParamKind
{
    Text,
    FilePath,
    FolderPath,
    Select,
}
