using System.Text;

namespace BootAssistant.Core.Services;

/// <summary>
/// Lightweight cross-process file logger writing to <c>data/app.log</c> with automatic size rotation.
/// </summary>
public sealed class AppLogger
{
    private const long MaxLogBytes = 5 * 1024 * 1024;
    private readonly string _logPath;
    private readonly string _component;
    private readonly Lock _sync = new();

    public AppLogger(PortablePaths paths, string component)
    {
        _logPath = paths.AppLogPath;
        _component = component;
    }

    public void Info(string message) => Write("INFO", message, null);
    public void Warn(string message) => Write("WARN", message, null);
    public void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private void Write(string level, string message, Exception? ex)
    {
        try
        {
            lock (_sync)
            {
                string? dir = Path.GetDirectoryName(_logPath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                RotateIfNeeded();

                StringBuilder sb = new();
                sb.Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz"))
                  .Append(" [").Append(level).Append("] [")
                  .Append(_component).Append(':').Append(Environment.ProcessId).Append("] ")
                  .AppendLine(message);

                if (ex is not null)
                {
                    sb.AppendLine(ex.ToString());
                }

                byte[] bytes = Encoding.UTF8.GetBytes(sb.ToString());
                using FileStream stream = new(_logPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                stream.Write(bytes, 0, bytes.Length);
            }
        }
        catch
        {
            // Logging failures must never crash GUI or Runner.
        }
    }

    private void RotateIfNeeded()
    {
        try
        {
            FileInfo info = new(_logPath);
            if (info.Exists && info.Length >= MaxLogBytes)
            {
                string backup = _logPath + ".1";
                File.Move(_logPath, backup, overwrite: true);
            }
        }
        catch
        {
            // Ignore contention if another process is writing simultaneously.
        }
    }
}
