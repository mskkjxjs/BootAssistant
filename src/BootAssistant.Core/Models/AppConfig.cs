namespace BootAssistant.Core.Models;

public sealed class AppConfig
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string TaskFolder { get; set; } = @"\BootAssistant";
    public string? LastSyncedBaseDirectory { get; set; }
    public GlobalSettings Settings { get; set; } = new();
    public List<TaskGroup> Groups { get; set; } = [];
    public List<TaskTag> Tags { get; set; } = [];
    public List<TaskDefinition> Tasks { get; set; } = [];
}

public sealed class GlobalSettings
{
    public string Language { get; set; } = "zh-CN";
    public bool CheckForUpdatesOnStartup { get; set; }
    public AppThemePreference Theme { get; set; } = AppThemePreference.System;
    public string DefaultPowerShell { get; set; } = "powershell.exe";
    public List<InterpreterMapping> InterpreterMappings { get; set; } = InterpreterMapping.CreateDefaults();
    public LogRetentionPolicy DefaultLogRetention { get; set; } = new();
    public WindowPlacement? WindowPlacement { get; set; }
}

public sealed class InterpreterMapping
{
    public string Extension { get; set; } = string.Empty;
    public ScriptType ScriptType { get; set; } = ScriptType.Custom;
    public string Interpreter { get; set; } = string.Empty;
    public string ArgumentsTemplate { get; set; } = "\"{script}\" {args}";

    public static List<InterpreterMapping> CreateDefaults() =>
    [
        new()
        {
            Extension = ".ps1",
            ScriptType = ScriptType.PowerShell,
            Interpreter = string.Empty, // Uses DefaultPowerShell or task PowerShellEdition
            ArgumentsTemplate = "-NoProfile -ExecutionPolicy Bypass -File \"{script}\" {args}",
        },
        new()
        {
            Extension = ".bat",
            ScriptType = ScriptType.Batch,
            Interpreter = "cmd.exe",
            ArgumentsTemplate = "/c \"\"{script}\" {args}\"",
        },
        new()
        {
            Extension = ".cmd",
            ScriptType = ScriptType.Batch,
            Interpreter = "cmd.exe",
            ArgumentsTemplate = "/c \"\"{script}\" {args}\"",
        },
        new()
        {
            Extension = ".py",
            ScriptType = ScriptType.Python,
            Interpreter = string.Empty, // Auto-detected python.exe / py.exe
            ArgumentsTemplate = "\"{script}\" {args}",
        },
        new()
        {
            Extension = ".pyw",
            ScriptType = ScriptType.Python,
            Interpreter = string.Empty, // Auto-detected pythonw.exe / python.exe
            ArgumentsTemplate = "\"{script}\" {args}",
        },
        new()
        {
            Extension = ".js",
            ScriptType = ScriptType.JavaScript,
            Interpreter = string.Empty, // Auto-detected node.exe, fallback cscript.exe
            ArgumentsTemplate = "\"{script}\" {args}",
        },
        new()
        {
            Extension = ".vbs",
            ScriptType = ScriptType.VBScript,
            Interpreter = "cscript.exe",
            ArgumentsTemplate = "//nologo \"{script}\" {args}",
        },
        new()
        {
            Extension = ".exe",
            ScriptType = ScriptType.Executable,
            Interpreter = string.Empty, // Direct execution
            ArgumentsTemplate = "{args}",
        },
    ];
}

public sealed class WindowPlacement
{
    public int X { get; set; }
    public int Y { get; set; }
    public double Width { get; set; } = 1220;
    public double Height { get; set; } = 780;
    public bool IsMaximized { get; set; }
}
