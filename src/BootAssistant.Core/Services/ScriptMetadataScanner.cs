namespace BootAssistant.Core.Services;

/// <summary>
/// Extracts a human-readable description from leading comments of scripts (.ps1, .py, .bat, .cmd, .js, .vbs).
/// </summary>
public static class ScriptMetadataScanner
{
    public static string ExtractDescription(string scriptPath)
    {
        try
        {
            if (!File.Exists(scriptPath))
            {
                return string.Empty;
            }

            string ext = Path.GetExtension(scriptPath).ToLowerInvariant();
            if (ext is ".exe" or ".com" or ".msi")
            {
                return string.Empty;
            }

            string content = TextEncodings.ReadAuto(scriptPath);
            string[] lines = content.Split('\n');
            int inspected = 0;

            foreach (string raw in lines)
            {
                if (++inspected > 25)
                {
                    break;
                }

                string line = raw.Trim();
                if (line.Length == 0 || line.Equals("@echo off", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (TryExtractCommentLine(line, ext, out string? comment))
                {
                    if (string.IsNullOrWhiteSpace(comment))
                    {
                        continue;
                    }

                    // Skip decorative separator lines like "============" or "------------"
                    if (IsDecorativeSeparator(comment))
                    {
                        continue;
                    }

                    return comment.Length > 140 ? string.Concat(comment.AsSpan(0, 140), "…") : comment;
                }

                break;
            }
        }
        catch
        {
            // Ignore unreadable files
        }

        return string.Empty;
    }

    private static bool TryExtractCommentLine(string line, string ext, out string? comment)
    {
        comment = null;

        // # style (.ps1, .py, shell)
        if (line.StartsWith('#'))
        {
            string text = line.TrimStart('#').Trim();
            if (text.StartsWith('!') ||
                text.StartsWith("Requires", StringComparison.OrdinalIgnoreCase) ||
                text.StartsWith("-*-", StringComparison.Ordinal) ||
                text.StartsWith("coding:", StringComparison.OrdinalIgnoreCase))
            {
                return true; // Valid metadata header; keep scanning next comment line
            }

            comment = text;
            return true;
        }

        // Batch style (rem / ::)
        if (ext is ".bat" or ".cmd" or ".vbs")
        {
            if (line.StartsWith("::", StringComparison.Ordinal))
            {
                comment = line[2..].TrimStart(':', ' ', '\t').Trim();
                return true;
            }

            if (line.Equals("rem", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (line.StartsWith("rem ", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("rem\t", StringComparison.OrdinalIgnoreCase))
            {
                comment = line[3..].Trim();
                return true;
            }
        }

        // VBScript ' style
        if (ext == ".vbs" && line.StartsWith('\''))
        {
            comment = line.TrimStart('\'').Trim();
            return true;
        }

        // C/JS // or /* */ style
        if (ext is ".js" or ".mjs" or ".cjs" or ".ts")
        {
            if (line.StartsWith("//", StringComparison.Ordinal))
            {
                comment = line.TrimStart('/').Trim();
                return true;
            }

            if (line.StartsWith("/*", StringComparison.Ordinal))
            {
                string inner = line[2..];
                int close = inner.IndexOf("*/", StringComparison.Ordinal);
                if (close >= 0)
                {
                    inner = inner[..close];
                }

                comment = inner.Trim('*', ' ', '\t');
                return true;
            }
        }

        return false;
    }

    private static bool IsDecorativeSeparator(string text)
    {
        foreach (char c in text)
        {
            if (c is not ('=' or '-' or '*' or '_' or '#' or '/' or ' '))
            {
                return false;
            }
        }

        return true;
    }
}
