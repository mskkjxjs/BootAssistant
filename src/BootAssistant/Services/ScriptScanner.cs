using BootAssistant.Models;

namespace BootAssistant.Services;

/// <summary>扫描 Task 目录下的 .ps1 脚本，并尝试读取脚本头部的注释作为说明。</summary>
public static class ScriptScanner
{
    public static List<ScriptItem> Scan(string taskDirectory)
    {
        List<ScriptItem> items = [];
        if (!Directory.Exists(taskDirectory))
        {
            return items;
        }

        IEnumerable<string> files = Directory.EnumerateFiles(taskDirectory, "*.ps1", SearchOption.TopDirectoryOnly);
        foreach (string path in files)
        {
            string name = Path.GetFileName(path);
            items.Add(new ScriptItem(name, path, ReadComment(path)));
        }

        items.Sort(static (a, b) => string.Compare(a.FileName, b.FileName, StringComparison.OrdinalIgnoreCase));
        return items;
    }

    private static string ReadComment(string path)
    {
        try
        {
            string[] lines = TextEncodings.Read(path).Split('\n');
            int inspected = 0;
            foreach (string raw in lines)
            {
                if (++inspected > 20)
                {
                    break;
                }

                string line = raw.Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                if (!line.StartsWith('#'))
                {
                    break;
                }

                string text = line.TrimStart('#').Trim();
                if (text.Length == 0 ||
                    text.StartsWith('!') ||
                    text.StartsWith("Requires", StringComparison.OrdinalIgnoreCase) ||
                    text.StartsWith("requires", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                return text.Length > 120 ? string.Concat(text.AsSpan(0, 120), "…") : text;
            }
        }
        catch
        {
            // 读取失败时忽略说明即可。
        }

        return string.Empty;
    }
}
