using System.Text;
using System.Text.RegularExpressions;

namespace BootAssistant.Services;

public enum TaskKind
{
    Login,
    Cron,
}

/// <summary>一条「脚本 → 延迟秒数」的关联记录。</summary>
public readonly record struct ScriptAssignment(string FileName, int DelaySeconds);

/// <summary>
/// 负责生成 / 解析 Task 目录下的 Login.bat 与 Cron.bat。
/// 生成的 bat 会先通过 mshta 以隐藏窗口重新启动自身，因此运行时不会出现命令行黑框；
/// 设置了延迟的脚本会在后台等待指定秒数后再启动，不会拖慢其它脚本。
/// </summary>
public static partial class BatchFileService
{
    public const string LoginFileName = "Login.bat";
    public const string CronFileName = "Cron.bat";

    /// <summary>隐藏启动时传给 bat 自身的标记参数。</summary>
    public const string HiddenMarker = "__assistant_hidden__";

    /// <summary>延迟脚本后台启动时传给 bat 自身的标记参数。</summary>
    public const string DelayArgument = "__assistant_delay";

    private const string Signature = "@assistant:generated";
    private const string ScriptComment = "rem @assistant:script=";
    private const string DelayComment = "rem @assistant:delay=";

    private const string HiddenLauncher =
        "mshta vbscript:createobject(\"wscript.shell\").run(\"cmd /c \"\"%~f0\"\" " + HiddenMarker + "\",0)(window.close)";

    public static string GetFileName(TaskKind kind) => kind == TaskKind.Login ? LoginFileName : CronFileName;

    public static string GetPath(string taskDirectory, TaskKind kind)
        => Path.Combine(taskDirectory, GetFileName(kind));

    /// <summary>生成 bat 文件内容。</summary>
    public static string BuildContent(TaskKind kind, IEnumerable<ScriptAssignment> scripts, DateTime generatedAt, string powerShell)
    {
        List<ScriptAssignment> items = scripts.ToList();
        string title = kind == TaskKind.Login ? "登录启动 (Login)" : "定时任务 (Cron)";
        string shell = powerShell.Contains(' ') ? "\"" + powerShell + "\"" : powerShell;

        StringBuilder sb = new();
        sb.AppendLine("@echo off");
        sb.AppendLine("rem ============================================================");
        sb.Append("rem  开机助手 - ").Append(title).AppendLine(".bat");
        sb.AppendLine("rem  本文件由“开机助手”自动生成，请勿手动修改。");
        sb.Append("rem  ").AppendLine(Signature);
        sb.Append("rem  生成时间: ").AppendLine(generatedAt.ToString("yyyy-MM-dd HH:mm:ss"));
        sb.Append("rem  关联脚本: ").Append(items.Count).AppendLine(" 个");
        sb.AppendLine("rem ============================================================");
        sb.AppendLine();
        sb.AppendLine("rem 首次运行时用 mshta 以隐藏窗口重新启动自身，避免弹出命令行黑框。");
        sb.Append("if \"%~1\"==\"").Append(HiddenMarker).AppendLine("\" goto __assistant_run");
        sb.Append("if \"%~1\"==").Append('"').Append(DelayArgument).AppendLine("\" goto %~2");
        sb.AppendLine(HiddenLauncher);
        sb.AppendLine("exit /b");
        sb.AppendLine();
        sb.AppendLine(":__assistant_run");
        sb.AppendLine("setlocal");
        sb.AppendLine("cd /d \"%~dp0\"");
        sb.AppendLine();

        List<(int Slot, ScriptAssignment Item)> delayed = [];
        int slot = 0;

        foreach (ScriptAssignment item in items)
        {
            string escaped = item.FileName.Replace("%", "%%");
            sb.Append(ScriptComment).AppendLine(item.FileName);

            if (item.DelaySeconds > 0)
            {
                slot++;
                sb.Append(DelayComment).AppendLine(item.DelaySeconds.ToString());
                sb.Append("mshta vbscript:createobject(\"wscript.shell\").run(\"cmd /c \"\"%~f0\"\" ").Append(DelayArgument).Append(" __delay_").Append(slot).AppendLine("\",0)(window.close)");
                delayed.Add((slot, item));
            }
            else
            {
                sb.Append(ShellBase(shell)).Append("-File \"%~dp0").Append(escaped).AppendLine("\"");
            }
        }

        sb.AppendLine();
        sb.AppendLine("endlocal");
        sb.AppendLine("exit /b");

        foreach ((int assignedSlot, ScriptAssignment item) in delayed)
        {
            string escaped = item.FileName.Replace("%", "%%");
            sb.AppendLine();
            sb.Append(":__delay_").AppendLine(assignedSlot.ToString());
            sb.Append("ping -n ").Append(item.DelaySeconds + 1).AppendLine(" 127.0.0.1 >nul");
            sb.Append(ShellBase(shell)).Append("-File \"%~dp0").Append(escaped).AppendLine("\"");
            sb.AppendLine("exit /b");
        }

        return sb.ToString();
    }

    private static string ShellBase(string shell)
        => shell + " -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden ";

    /// <summary>判断 bat 是否由本程序生成。</summary>
    public static bool IsManaged(string content) => content.Contains(Signature, StringComparison.Ordinal);

    /// <summary>从 bat 内容中解析出被关联的脚本及其延迟设置。</summary>
    public static IReadOnlyList<ScriptAssignment> ParseScripts(string content)
    {
        List<ScriptAssignment> result = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach (string raw in content.Split('\n'))
        {
            string line = raw.Trim();

            if (line.StartsWith(ScriptComment, StringComparison.Ordinal))
            {
                string name = line[ScriptComment.Length..].Trim();
                if (name.Length > 0 && seen.Add(name))
                {
                    result.Add(new ScriptAssignment(name, 0));
                }

                continue;
            }

            if (line.StartsWith(DelayComment, StringComparison.Ordinal) && result.Count > 0)
            {
                string value = line[DelayComment.Length..].Trim();
                if (int.TryParse(value, out int seconds) && seconds > 0)
                {
                    result[^1] = result[^1] with { DelaySeconds = seconds };
                }
            }
        }

        if (result.Count == 0)
        {
            // 兼容用户手工编辑后的 bat：从 powershell -File "%~dp0xxx.ps1" 中提取（无法还原延迟）。
            foreach (Match match in FileReferenceRegex().Matches(content))
            {
                string name = match.Groups["name"].Value.Trim();
                if (name.Length > 0 && seen.Add(name))
                {
                    result.Add(new ScriptAssignment(name, 0));
                }
            }
        }

        return result;
    }

    public static string? TryRead(string path) => File.Exists(path) ? TextEncodings.Read(path) : null;

    /// <summary>写入 bat；若目标已存在且不是本程序生成，先备份。</summary>
    public static void Write(string path, string content)
    {
        if (File.Exists(path))
        {
            try
            {
                if (!IsManaged(TextEncodings.Read(path)))
                {
                    File.Copy(path, path + "." + DateTime.Now.ToString("yyyyMMddHHmmss") + ".bak", overwrite: true);
                }
            }
            catch
            {
                // 备份失败不影响正常写入。
            }
        }

        TextEncodings.Write(path, content);
    }

    public static void EnsureExists(string taskDirectory, TaskKind kind, string powerShell)
    {
        string path = GetPath(taskDirectory, kind);
        if (!File.Exists(path))
        {
            Write(path, BuildContent(kind, [], DateTime.Now, powerShell));
        }
    }

    [GeneratedRegex("-File\\s+\"%~dp0(?<name>[^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex FileReferenceRegex();
}
