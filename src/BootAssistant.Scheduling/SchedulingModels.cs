namespace BootAssistant.Scheduling;

public enum ScheduledTaskState
{
    Unknown = 0,
    Disabled = 1,
    Queued = 2,
    Ready = 3,
    Running = 4,
}

public sealed record RegisteredTaskSnapshot(
    string Name,
    string FullPath,
    ScheduledTaskState State,
    bool IsEnabled,
    DateTimeOffset? LastRunTime,
    DateTimeOffset? NextRunTime,
    int LastTaskResult,
    int MissedRuns,
    string Xml,
    string? ManagedTaskId,
    string? ManagedConfigHash,
    string? CommandPath);

public enum DriftKind
{
    RunnerPathMoved,
    MissingInScheduler,
    DefinitionOutOfSync,
    OrphanInScheduler,
    ScriptFileMissing,
    InterpreterMissing,
}

public sealed record ConsistencyAlert(
    DriftKind Kind,
    string? TaskId,
    string TaskName,
    string ScheduledTaskName,
    string Message,
    bool RequiresElevation);

public sealed record SyncReport(
    int CreatedOrUpdated,
    int DeletedOrphans,
    int Unchanged,
    bool UsedElevation,
    IReadOnlyList<string> Errors);
