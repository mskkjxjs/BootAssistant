using System.Text;
using System.Text.RegularExpressions;

namespace BootAssistant.Core.Services;

/// <summary>
/// Reads, injects, updates, or removes a managed <c>Start-Sleep -Seconds N</c> block inside PowerShell (<c>.ps1</c>) scripts
/// so the delay lives directly inside the <c>.ps1</c> file while remaining editable from the BootAssistant GUI.
/// </summary>
public static partial class Ps1DelaySynchronizer
{
    public const string StartMarker = "# [BootAssistant:DelayStart]";
    public const string EndMarker = "# [BootAssistant:DelayEnd]";

    public static bool IsPowerShellScriptPath(string path) =>
        !string.IsNullOrWhiteSpace(path) &&
        path.Trim().EndsWith(".ps1", StringComparison.OrdinalIgnoreCase);

    public static bool HasEmbeddedManagedDelay(string fullScriptPath)
    {
        try
        {
            if (!IsPowerShellScriptPath(fullScriptPath) || !File.Exists(fullScriptPath))
            {
                return false;
            }

            string content = TextEncodings.ReadAuto(fullScriptPath);
            return ManagedBlockRegex().IsMatch(content);
        }
        catch
        {
            return false;
        }
    }

    public static int? TryReadEmbeddedDelaySeconds(string fullScriptPath)
    {
        try
        {
            if (!IsPowerShellScriptPath(fullScriptPath) || !File.Exists(fullScriptPath))
            {
                return null;
            }

            string content = TextEncodings.ReadAuto(fullScriptPath);
            Match m = ManagedBlockRegex().Match(content);
            if (m.Success && int.TryParse(m.Groups["sec"].Value, out int sec))
            {
                return Math.Max(0, sec);
            }
        }
        catch
        {
            // Ignore read errors
        }

        return null;
    }

    /// <summary>
    /// Returns updated PowerShell script text with the managed <c>Start-Sleep</c> block inserted, updated, or removed (when <paramref name="delaySeconds"/> &lt;= 0).
    /// </summary>
    public static string ApplyDelayBlockToContent(string scriptContent, int delaySeconds)
    {
        string normalized = scriptContent.Replace("\r\n", "\n", StringComparison.Ordinal);

        // Strip any existing managed delay block first
        string stripped = ManagedBlockWithTrailingNewlineRegex().Replace(normalized, string.Empty);

        if (delaySeconds <= 0)
        {
            return stripped.Replace("\n", Environment.NewLine, StringComparison.Ordinal);
        }

        string block = $"{StartMarker}\nStart-Sleep -Seconds {delaySeconds}\n{EndMarker}\n";

        // Insert right after leading comment lines / blank lines (preserving header description comments & #Requires at top)
        string[] lines = stripped.Split('\n');
        int insertIndex = 0;
        while (insertIndex < lines.Length)
        {
            string trimmed = lines[insertIndex].Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                insertIndex++;
                continue;
            }

            break;
        }

        StringBuilder sb = new(stripped.Length + block.Length + 8);
        for (int i = 0; i < insertIndex; i++)
        {
            sb.Append(lines[i]).Append('\n');
        }

        sb.Append(block);

        for (int i = insertIndex; i < lines.Length; i++)
        {
            sb.Append(lines[i]);
            if (i < lines.Length - 1)
            {
                sb.Append('\n');
            }
        }

        return sb.ToString().Replace("\n", Environment.NewLine, StringComparison.Ordinal);
    }

    /// <summary>
    /// Synchronizes the <c>Start-Sleep</c> block on disk for managed <c>.ps1</c> scripts (or external <c>.ps1</c> scripts that already have the marker).
    /// Writes with UTF-8 BOM for Windows PowerShell 5.1 Chinese compatibility.
    /// </summary>
    public static bool TrySyncPs1File(PortablePaths paths, string scriptPath, int delaySeconds)
    {
        if (!IsPowerShellScriptPath(scriptPath))
        {
            return false;
        }

        string fullPath = paths.ResolvePath(scriptPath);
        if (!File.Exists(fullPath))
        {
            return false;
        }

        bool isInsidePortableDir = paths.IsInsideBaseDirectory(fullPath);
        bool alreadyHasMarker = HasEmbeddedManagedDelay(fullPath);
        if (!isInsidePortableDir && !alreadyHasMarker)
        {
            return false;
        }

        string current = TextEncodings.ReadAuto(fullPath);
        string updated = ApplyDelayBlockToContent(current, delaySeconds);
        if (!string.Equals(current, updated, StringComparison.Ordinal))
        {
            File.WriteAllText(fullPath, updated, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }

        return delaySeconds > 0;
    }

    [GeneratedRegex(
        @"#\s*\[BootAssistant:DelayStart\]\s*\r?\n\s*Start-Sleep\s+-Seconds\s+(?<sec>\d+)\s*\r?\n\s*#\s*\[BootAssistant:DelayEnd\]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ManagedBlockRegex();

    [GeneratedRegex(
        @"#\s*\[BootAssistant:DelayStart\]\s*\n\s*Start-Sleep\s+-Seconds\s+\d+\s*\n\s*#\s*\[BootAssistant:DelayEnd\]\s*\n?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ManagedBlockWithTrailingNewlineRegex();
}
