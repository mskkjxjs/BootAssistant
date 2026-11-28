using System.Text;
using BootAssistant.Core.Models;
using Microsoft.Win32;

namespace BootAssistant.Core.Services;

public sealed record DetectedInterpreter(
    string Key,
    string DisplayName,
    string? FullPath,
    bool IsAvailable);

public sealed record ResolvedInvocation(
    string ExecutablePath,
    string RawArguments,
    string WorkingDirectory,
    ScriptType EffectiveType,
    bool IsGuiSubsystemExecutable,
    Dictionary<string, string> InjectedEnvironment);

/// <summary>
/// Probes installed script interpreters on Windows and resolves a <see cref="TaskDefinition"/> into a concrete child process launch spec.
/// </summary>
public sealed class InterpreterResolver
{
    private readonly PortablePaths _paths;

    public InterpreterResolver(PortablePaths paths)
    {
        _paths = paths;
    }

    public static ScriptType InferScriptType(string scriptPath, IReadOnlyList<InterpreterMapping>? mappings = null)
    {
        string ext = Path.GetExtension(scriptPath).ToLowerInvariant();
        if (mappings is not null)
        {
            InterpreterMapping? found = mappings.FirstOrDefault(m => string.Equals(m.Extension, ext, StringComparison.OrdinalIgnoreCase));
            if (found is not null)
            {
                return found.ScriptType;
            }
        }

        return ext switch
        {
            ".ps1" => ScriptType.PowerShell,
            ".bat" or ".cmd" => ScriptType.Batch,
            ".py" or ".pyw" => ScriptType.Python,
            ".js" or ".mjs" or ".cjs" => ScriptType.JavaScript,
            ".vbs" => ScriptType.VBScript,
            ".exe" or ".com" => ScriptType.Executable,
            _ => ScriptType.Custom,
        };
    }

    public IReadOnlyList<DetectedInterpreter> ProbeAll()
    {
        return
        [
            ProbeOne("powershell", "Windows PowerShell 5.1 (powershell.exe)", FindPowerShell51()),
            ProbeOne("pwsh", "PowerShell 7+ (pwsh.exe)", FindPwsh7()),
            ProbeOne("cmd", "Command Prompt (cmd.exe)", FindInSystemOrPath("cmd.exe")),
            ProbeOne("python", "Python (python.exe / py.exe)", FindPython(windowless: false)),
            ProbeOne("pythonw", "Python Windowless (pythonw.exe)", FindPython(windowless: true)),
            ProbeOne("node", "Node.js (node.exe)", FindNode()),
            ProbeOne("cscript", "Windows Script Host (cscript.exe)", FindInSystemOrPath("cscript.exe")),
        ];
    }

    public ResolvedInvocation Resolve(TaskDefinition task, GlobalSettings settings)
    {
        string fullScriptPath = _paths.ResolvePath(task.ScriptPath);
        string ext = Path.GetExtension(fullScriptPath).ToLowerInvariant();
        ScriptType effectiveType = task.ScriptType == ScriptType.Auto
            ? InferScriptType(fullScriptPath, settings.InterpreterMappings)
            : task.ScriptType;

        string workingDir = !string.IsNullOrWhiteSpace(task.WorkingDirectory)
            ? _paths.ResolvePath(task.WorkingDirectory)
            : (Path.GetDirectoryName(fullScriptPath) ?? _paths.BaseDirectory);

        Dictionary<string, string> env = new(StringComparer.OrdinalIgnoreCase);
        env["BOOTASSISTANT_WINDOW_STYLE"] = task.Options.WindowStyle.ToString();
        foreach ((string k, string v) in task.EnvironmentVariables)
        {
            if (!string.IsNullOrWhiteSpace(k))
            {
                env[k] = v;
            }
        }

        // Custom interpreter override on the task takes precedence
        if (!string.IsNullOrWhiteSpace(task.InterpreterOverride))
        {
            string overrideTrimmed = task.InterpreterOverride.Trim();
            if (overrideTrimmed.Contains("{script}", StringComparison.OrdinalIgnoreCase))
            {
                (string exe, string args) = ExpandCustomTemplate(overrideTrimmed, fullScriptPath, task.Arguments);
                string resolvedExe = ResolveExecutablePath(exe);
                return new ResolvedInvocation(
                    resolvedExe,
                    args,
                    workingDir,
                    effectiveType,
                    IsPeGuiSubsystem(resolvedExe),
                    env);
            }

            string customExe = ResolveExecutablePath(overrideTrimmed);
            string customArgs = BuildStandardArguments(effectiveType, ext, fullScriptPath, task.Arguments, task.Options.HideWindow, settings);
            if (effectiveType == ScriptType.Python)
            {
                EnsurePythonUtf8Env(env);
            }

            return new ResolvedInvocation(
                customExe,
                customArgs,
                workingDir,
                effectiveType,
                IsPeGuiSubsystem(customExe),
                env);
        }

        // Check if user customized the mapping in GlobalSettings
        InterpreterMapping? mapping = settings.InterpreterMappings
            .FirstOrDefault(m => string.Equals(m.Extension, ext, StringComparison.OrdinalIgnoreCase));

        switch (effectiveType)
        {
            case ScriptType.Executable:
                return new ResolvedInvocation(
                    fullScriptPath,
                    task.Arguments.Trim(),
                    workingDir,
                    ScriptType.Executable,
                    IsPeGuiSubsystem(fullScriptPath),
                    env);

            case ScriptType.PowerShell:
            {
                string psExe = ResolvePowerShellExecutable(task.PowerShellEdition, mapping?.Interpreter, settings.DefaultPowerShell);
                string psArgs = BuildPowerShellArguments(fullScriptPath, task.Arguments, task.Options.HideWindow);
                return new ResolvedInvocation(psExe, psArgs, workingDir, ScriptType.PowerShell, false, env);
            }

            case ScriptType.Batch:
            {
                string cmdExe = !string.IsNullOrWhiteSpace(mapping?.Interpreter)
                    ? ResolveExecutablePath(mapping.Interpreter)
                    : (FindInSystemOrPath("cmd.exe") ?? "cmd.exe");
                string batchArgs = BuildCmdBatchArguments(fullScriptPath, task.Arguments);
                return new ResolvedInvocation(cmdExe, batchArgs, workingDir, ScriptType.Batch, false, env);
            }

            case ScriptType.Python:
            {
                EnsurePythonUtf8Env(env);
                bool useWindowless = ext == ".pyw" && !task.Options.CaptureOutput;
                string pyExe = !string.IsNullOrWhiteSpace(mapping?.Interpreter)
                    ? ResolveExecutablePath(mapping.Interpreter)
                    : (FindPython(useWindowless) ?? (useWindowless ? "pythonw.exe" : "python.exe"));
                string pyArgs = AppendExtraArguments($"-u {QuoteArgument(fullScriptPath)}", task.Arguments);
                return new ResolvedInvocation(pyExe, pyArgs, workingDir, ScriptType.Python, IsPeGuiSubsystem(pyExe), env);
            }

            case ScriptType.JavaScript:
            {
                string? jsExe = !string.IsNullOrWhiteSpace(mapping?.Interpreter)
                    ? ResolveExecutablePath(mapping.Interpreter)
                    : FindNode();

                if (!string.IsNullOrWhiteSpace(jsExe))
                {
                    string nodeArgs = AppendExtraArguments(QuoteArgument(fullScriptPath), task.Arguments);
                    return new ResolvedInvocation(jsExe, nodeArgs, workingDir, ScriptType.JavaScript, false, env);
                }

                string cscript = FindInSystemOrPath("cscript.exe") ?? "cscript.exe";
                string wshArgs = AppendExtraArguments($"//nologo //E:jscript {QuoteArgument(fullScriptPath)}", task.Arguments);
                return new ResolvedInvocation(cscript, wshArgs, workingDir, ScriptType.JavaScript, false, env);
            }

            case ScriptType.VBScript:
            {
                string vbsExe = !string.IsNullOrWhiteSpace(mapping?.Interpreter)
                    ? ResolveExecutablePath(mapping.Interpreter)
                    : (FindInSystemOrPath("cscript.exe") ?? "cscript.exe");
                string vbsArgs = AppendExtraArguments($"//nologo {QuoteArgument(fullScriptPath)}", task.Arguments);
                return new ResolvedInvocation(vbsExe, vbsArgs, workingDir, ScriptType.VBScript, false, env);
            }

            default:
            {
                if (mapping is not null && !string.IsNullOrWhiteSpace(mapping.Interpreter))
                {
                    string exe = ResolveExecutablePath(mapping.Interpreter);
                    string templatedArgs = ExpandArgumentsTemplate(mapping.ArgumentsTemplate, fullScriptPath, task.Arguments);
                    return new ResolvedInvocation(exe, templatedArgs, workingDir, ScriptType.Custom, IsPeGuiSubsystem(exe), env);
                }

                // Direct fallback
                return new ResolvedInvocation(
                    fullScriptPath,
                    task.Arguments.Trim(),
                    workingDir,
                    ScriptType.Custom,
                    IsPeGuiSubsystem(fullScriptPath),
                    env);
            }
        }
    }

    public string ResolvePowerShellExecutable(PowerShellEdition edition, string? mappingInterpreter, string defaultPowerShell)
    {
        if (edition == PowerShellEdition.WindowsPowerShell51)
        {
            return FindPowerShell51() ?? "powershell.exe";
        }

        if (edition == PowerShellEdition.PowerShell7)
        {
            return FindPwsh7() ?? "pwsh.exe";
        }

        string candidate = !string.IsNullOrWhiteSpace(mappingInterpreter)
            ? mappingInterpreter
            : defaultPowerShell;

        if (candidate.EndsWith("pwsh.exe", StringComparison.OrdinalIgnoreCase) ||
            candidate.Equals("pwsh", StringComparison.OrdinalIgnoreCase))
        {
            return FindPwsh7() ?? ResolveExecutablePath(candidate);
        }

        if (candidate.EndsWith("powershell.exe", StringComparison.OrdinalIgnoreCase) ||
            candidate.Equals("powershell", StringComparison.OrdinalIgnoreCase))
        {
            return FindPowerShell51() ?? ResolveExecutablePath(candidate);
        }

        return ResolveExecutablePath(candidate);
    }

    public string ResolveExecutablePath(string executableOrCommand)
    {
        if (string.IsNullOrWhiteSpace(executableOrCommand))
        {
            return string.Empty;
        }

        string trimmed = Environment.ExpandEnvironmentVariables(executableOrCommand.Trim().Trim('"'));
        if (Path.IsPathRooted(trimmed))
        {
            return trimmed;
        }

        if (trimmed.Contains(Path.DirectorySeparatorChar) || trimmed.Contains(Path.AltDirectorySeparatorChar))
        {
            return _paths.ResolvePath(trimmed);
        }

        return FindInSystemOrPath(trimmed) ?? trimmed;
    }

    public static string QuoteArgument(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "\"\"";
        }

        bool needsQuotes = false;
        foreach (char c in value)
        {
            if (char.IsWhiteSpace(c) || c == '"')
            {
                needsQuotes = true;
                break;
            }
        }

        if (!needsQuotes)
        {
            return value;
        }

        StringBuilder sb = new(value.Length + 4);
        sb.Append('"');
        int backslashes = 0;
        foreach (char c in value)
        {
            if (c == '\\')
            {
                backslashes++;
            }
            else if (c == '"')
            {
                sb.Append('\\', backslashes * 2 + 1);
                sb.Append('"');
                backslashes = 0;
            }
            else
            {
                if (backslashes > 0)
                {
                    sb.Append('\\', backslashes);
                    backslashes = 0;
                }

                sb.Append(c);
            }
        }

        if (backslashes > 0)
        {
            sb.Append('\\', backslashes * 2);
        }

        sb.Append('"');
        return sb.ToString();
    }

    public static string BuildPowerShellArguments(string scriptFullPath, string extraArguments, bool hideWindow)
    {
        StringBuilder sb = new();
        sb.Append("-NoProfile -NonInteractive -ExecutionPolicy Bypass ");
        if (hideWindow)
        {
            sb.Append("-WindowStyle Hidden ");
        }

        sb.Append("-File ").Append(QuoteArgument(scriptFullPath));
        if (!string.IsNullOrWhiteSpace(extraArguments))
        {
            sb.Append(' ').Append(extraArguments.Trim());
        }

        return sb.ToString();
    }

    /// <summary>
    /// Builds cmd.exe arguments using <c>/d /s /c ""script.bat" args"</c> so paths with spaces, Chinese characters, and quoted parameters work reliably.
    /// </summary>
    public static string BuildCmdBatchArguments(string scriptFullPath, string extraArguments)
    {
        string inner = string.IsNullOrWhiteSpace(extraArguments)
            ? $"\"{scriptFullPath}\""
            : $"\"{scriptFullPath}\" {extraArguments.Trim()}";
        return $"/d /s /c \"{inner}\"";
    }

    /// <summary>
    /// Reads the PE header of an executable to determine whether its Windows Subsystem is WINDOWS_GUI (2).
    /// CreateNoWindow only hides console apps (WINDOWS_CUI = 3); GUI apps need STARTUPINFO wShowWindow = SW_HIDE.
    /// </summary>
    public static bool IsPeGuiSubsystem(string executablePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
            {
                return false;
            }

            using FileStream fs = new(executablePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Length < 0x100)
            {
                return false;
            }

            Span<byte> dosHeader = stackalloc byte[64];
            if (fs.Read(dosHeader) < 64 || dosHeader[0] != 'M' || dosHeader[1] != 'Z')
            {
                return false;
            }

            int peOffset = BitConverter.ToInt32(dosHeader.Slice(0x3C, 4));
            if (peOffset < 0 || peOffset + 0x5E > fs.Length)
            {
                return false;
            }

            fs.Position = peOffset;
            Span<byte> peHeader = stackalloc byte[0x5E];
            if (fs.Read(peHeader) < 0x5E)
            {
                return false;
            }

            // "PE\0\0" signature + 20-byte COFF header -> OptionalHeader starts at +24, Subsystem is at OptionalHeader+68 = +92 (0x5C)
            if (peHeader[0] != 'P' || peHeader[1] != 'E' || peHeader[2] != 0 || peHeader[3] != 0)
            {
                return false;
            }

            ushort subsystem = BitConverter.ToUInt16(peHeader.Slice(0x5C, 2));
            return subsystem == 2; // IMAGE_SUBSYSTEM_WINDOWS_GUI
        }
        catch
        {
            return false;
        }
    }

    private static string BuildStandardArguments(
        ScriptType effectiveType,
        string ext,
        string fullScriptPath,
        string extraArguments,
        bool hideWindow,
        GlobalSettings settings)
    {
        return effectiveType switch
        {
            ScriptType.PowerShell => BuildPowerShellArguments(fullScriptPath, extraArguments, hideWindow),
            ScriptType.Batch => BuildCmdBatchArguments(fullScriptPath, extraArguments),
            ScriptType.Python => AppendExtraArguments($"-u {QuoteArgument(fullScriptPath)}", extraArguments),
            ScriptType.VBScript => AppendExtraArguments($"//nologo {QuoteArgument(fullScriptPath)}", extraArguments),
            ScriptType.JavaScript => AppendExtraArguments(QuoteArgument(fullScriptPath), extraArguments),
            ScriptType.Executable => extraArguments.Trim(),
            _ => ExpandArgumentsTemplate(
                settings.InterpreterMappings.FirstOrDefault(m => string.Equals(m.Extension, ext, StringComparison.OrdinalIgnoreCase))?.ArgumentsTemplate
                ?? "\"{script}\" {args}",
                fullScriptPath,
                extraArguments),
        };
    }

    private static string AppendExtraArguments(string prefix, string extraArguments)
    {
        return string.IsNullOrWhiteSpace(extraArguments)
            ? prefix
            : $"{prefix} {extraArguments.Trim()}";
    }

    private static string ExpandArgumentsTemplate(string template, string scriptPath, string extraArgs)
    {
        string result = template
            .Replace("\"{script}\"", QuoteArgument(scriptPath), StringComparison.OrdinalIgnoreCase)
            .Replace("{script}", QuoteArgument(scriptPath), StringComparison.OrdinalIgnoreCase)
            .Replace("{args}", extraArgs.Trim(), StringComparison.OrdinalIgnoreCase);
        return result.Trim();
    }

    private static (string Exe, string Args) ExpandCustomTemplate(string template, string scriptPath, string extraArgs)
    {
        string trimmed = template.Trim();
        string exe;
        string rest;

        if (trimmed.StartsWith('"'))
        {
            int endQuote = trimmed.IndexOf('"', 1);
            if (endQuote > 1)
            {
                exe = trimmed[1..endQuote];
                rest = trimmed[(endQuote + 1)..].Trim();
            }
            else
            {
                exe = trimmed.Trim('"');
                rest = string.Empty;
            }
        }
        else
        {
            int space = trimmed.IndexOf(' ');
            if (space > 0)
            {
                exe = trimmed[..space];
                rest = trimmed[(space + 1)..].Trim();
            }
            else
            {
                exe = trimmed;
                rest = "\"{script}\" {args}";
            }
        }

        return (exe, ExpandArgumentsTemplate(rest, scriptPath, extraArgs));
    }

    private static void EnsurePythonUtf8Env(Dictionary<string, string> env)
    {
        if (!env.ContainsKey("PYTHONIOENCODING"))
        {
            env["PYTHONIOENCODING"] = "utf-8";
        }
    }

    private static DetectedInterpreter ProbeOne(string key, string displayName, string? path)
        => new(key, displayName, path, !string.IsNullOrWhiteSpace(path) && File.Exists(path));

    public static string? FindPowerShell51()
    {
        string sys = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        if (File.Exists(sys))
        {
            return sys;
        }

        return FindInSystemOrPath("powershell.exe");
    }

    public static string? FindPwsh7()
    {
        string? inPath = FindInSystemOrPath("pwsh.exe");
        if (inPath is not null)
        {
            return inPath;
        }

        string pf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"PowerShell\7\pwsh.exe");
        if (File.Exists(pf))
        {
            return pf;
        }

        string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\pwsh.exe");
        return File.Exists(local) ? local : null;
    }

    public static string? FindNode()
    {
        string? inPath = FindInSystemOrPath("node.exe");
        if (inPath is not null)
        {
            return inPath;
        }

        string pf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"nodejs\node.exe");
        return File.Exists(pf) ? pf : null;
    }

    public static string? FindPython(bool windowless)
    {
        string exeName = windowless ? "pythonw.exe" : "python.exe";
        string? fromPath = FindInSystemOrPath(exeName);
        if (fromPath is not null && !IsWindowsStoreStub(fromPath))
        {
            return fromPath;
        }

        // Probe Registry HKCU & HKLM PythonCore
        foreach (RegistryKey root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using RegistryKey? coreKey = root.OpenSubKey(@"SOFTWARE\Python\PythonCore");
                if (coreKey is not null)
                {
                    foreach (string ver in coreKey.GetSubKeyNames().OrderByDescending(static s => s))
                    {
                        using RegistryKey? installPathKey = coreKey.OpenSubKey($@"{ver}\InstallPath");
                        string? dir = installPathKey?.GetValue(null) as string;
                        if (!string.IsNullOrWhiteSpace(dir))
                        {
                            string candidate = Path.Combine(dir, exeName);
                            if (File.Exists(candidate))
                            {
                                return candidate;
                            }
                        }
                    }
                }
            }
            catch
            {
                // Ignore registry access error
            }
        }

        // Common LocalAppData Programs\Python
        string localPrograms = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Python");
        if (Directory.Exists(localPrograms))
        {
            foreach (string dir in Directory.GetDirectories(localPrograms, "Python*").OrderByDescending(static s => s))
            {
                string candidate = Path.Combine(dir, exeName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        if (!windowless)
        {
            string? pyLauncher = FindInSystemOrPath("py.exe");
            if (pyLauncher is not null)
            {
                return pyLauncher;
            }
        }

        return null;
    }

    private static bool IsWindowsStoreStub(string path)
    {
        try
        {
            if (!path.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            FileInfo fi = new(path);
            return fi.Exists && fi.Length == 0;
        }
        catch
        {
            return false;
        }
    }

    public static string? FindInSystemOrPath(string fileName)
    {
        string withExt = Path.HasExtension(fileName) ? fileName : fileName + ".exe";
        string sysCandidate = Path.Combine(Environment.SystemDirectory, withExt);
        if (File.Exists(sysCandidate))
        {
            return sysCandidate;
        }

        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
        {
            return null;
        }

        foreach (string rawDir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                string dir = rawDir.Trim().Trim('"');
                if (dir.Length == 0)
                {
                    continue;
                }

                string full = Path.Combine(dir, withExt);
                if (File.Exists(full))
                {
                    return full;
                }
            }
            catch
            {
                // Ignore malformed PATH entries
            }
        }

        return null;
    }
}
