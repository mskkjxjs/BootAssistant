namespace BootAssistant.Core;

/// <summary>
/// Resolves all portable paths relative to the application base directory.
/// Everything lives inside <c>&lt;baseDir&gt;\data\</c> so the entire directory can be moved freely.
/// </summary>
public sealed class PortablePaths
{
    public const string RunnerExeFileName = "BootAssistant.Runner.exe";
    public const string GuiExeFileName = "BootAssistant.exe";

    public PortablePaths(string? baseDirectory = null)
    {
        string rawBase = string.IsNullOrWhiteSpace(baseDirectory)
            ? AppContext.BaseDirectory
            : Path.GetFullPath(baseDirectory);

        BaseDirectory = Path.TrimEndingDirectorySeparator(rawBase);
        DataDirectory = Path.Combine(BaseDirectory, "data");
        ConfigFilePath = Path.Combine(DataDirectory, "config.json");
        HistoryDbPath = Path.Combine(DataDirectory, "history.db");
        AppLogPath = Path.Combine(DataDirectory, "app.log");
        LogsDirectory = Path.Combine(DataDirectory, "logs");
        ScriptsDirectory = Path.Combine(DataDirectory, "scripts");
        TemplatesDirectory = Path.Combine(DataDirectory, "templates");
    }

    public static PortablePaths Default { get; } = new();

    public string BaseDirectory { get; }
    public string DataDirectory { get; }
    public string ConfigFilePath { get; }
    public string HistoryDbPath { get; }
    public string AppLogPath { get; }
    public string LogsDirectory { get; }
    public string ScriptsDirectory { get; }
    public string TemplatesDirectory { get; }

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(ScriptsDirectory);
        Directory.CreateDirectory(TemplatesDirectory);
    }

    public string ResolveRunnerExePath()
    {
        string sideBySide = Path.Combine(BaseDirectory, RunnerExeFileName);
        if (IsCompleteRunnerExecutable(sideBySide))
        {
            return sideBySide;
        }

        // Fallback during local IDE / dotnet run when BootAssistant.App and BootAssistant.Runner output to sibling bin folders
        string? dir = BaseDirectory;
        for (int i = 0; i < 6 && !string.IsNullOrEmpty(dir); i++)
        {
            string srcRunner = Path.Combine(dir, "BootAssistant.Runner", "bin");
            if (Directory.Exists(srcRunner))
            {
                string[] candidates = Directory.GetFiles(srcRunner, RunnerExeFileName, SearchOption.AllDirectories)
                    .Where(IsCompleteRunnerExecutable)
                    .ToArray();
                if (candidates.Length > 0)
                {
                    Array.Sort(candidates, static (a, b) => File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a)));
                    return candidates[0];
                }
            }

            dir = Path.GetDirectoryName(dir);
        }

        return sideBySide;
    }

    private static bool IsCompleteRunnerExecutable(string exePath)
    {
        if (!File.Exists(exePath))
        {
            return false;
        }

        // If a .runtimeconfig.json sits next to the apphost exe (framework-dependent build), the managed .dll must also be present
        string dir = Path.GetDirectoryName(exePath) ?? string.Empty;
        string runtimeConfig = Path.Combine(dir, "BootAssistant.Runner.runtimeconfig.json");
        string managedDll = Path.Combine(dir, "BootAssistant.Runner.dll");
        if (File.Exists(runtimeConfig) && !File.Exists(managedDll))
        {
            return false;
        }

        return true;
    }

    public string ResolvePath(string configuredPath)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            return string.Empty;
        }

        string expanded = Environment.ExpandEnvironmentVariables(configuredPath.Trim());
        if (Path.IsPathRooted(expanded))
        {
            return Path.GetFullPath(expanded);
        }

        return Path.GetFullPath(Path.Combine(BaseDirectory, expanded));
    }

    public string ToPortablePath(string fullOrRelativePath, bool forceRelative = false)
    {
        if (string.IsNullOrWhiteSpace(fullOrRelativePath))
        {
            return string.Empty;
        }

        if (!Path.IsPathRooted(fullOrRelativePath))
        {
            return fullOrRelativePath;
        }

        string full = Path.GetFullPath(fullOrRelativePath);
        string baseWithSep = BaseDirectory + Path.DirectorySeparatorChar;
        if (forceRelative || full.StartsWith(baseWithSep, StringComparison.OrdinalIgnoreCase))
        {
            return Path.GetRelativePath(BaseDirectory, full);
        }

        return full;
    }

    public bool IsInsideBaseDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string full = ResolvePath(path);
        string baseWithSep = BaseDirectory + Path.DirectorySeparatorChar;
        return full.StartsWith(baseWithSep, StringComparison.OrdinalIgnoreCase)
            || string.Equals(full, BaseDirectory, StringComparison.OrdinalIgnoreCase);
    }

    public string GetTaskLogDirectory(string taskId) => Path.Combine(LogsDirectory, SanitizeFileSegment(taskId));

    public string GetRunLogRelativePath(string taskId, string runId)
        => Path.Combine("logs", SanitizeFileSegment(taskId), $"{SanitizeFileSegment(runId)}.log");

    public string ResolveDataRelativePath(string dataRelativePath)
        => Path.GetFullPath(Path.Combine(DataDirectory, dataRelativePath));

    public bool IsDataDirectoryWritable(out string? errorMessage)
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            string probeFile = Path.Combine(DataDirectory, $".write_probe_{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probeFile, "ok");
            File.Delete(probeFile);
            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    public static string SanitizeFileSegment(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "unknown";
        }

        char[] invalid = Path.GetInvalidFileNameChars();
        Span<char> buffer = stackalloc char[Math.Min(value.Length, 80)];
        int idx = 0;
        foreach (char c in value)
        {
            if (idx >= buffer.Length)
            {
                break;
            }

            buffer[idx++] = Array.IndexOf(invalid, c) >= 0 ? '_' : c;
        }

        return new string(buffer[..idx]);
    }
}
