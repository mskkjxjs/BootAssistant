using System.Diagnostics;
using BootAssistant.Core;
using BootAssistant.Core.Services;

namespace BootAssistant.App.Services;

/// <summary>
/// The single-file runtime may load more assemblies from its original path until exit.
/// A temporary copy of the current app waits for shutdown before replacing either file.
/// </summary>
public sealed class PreparedUpdate : IDisposable
{
    internal static readonly string[] Executables = [PortablePaths.RunnerExeFileName, PortablePaths.GuiExeFileName];
    private readonly PortablePaths _paths;
    private bool _handedOff;
    internal Guid Id { get; }

    internal PreparedUpdate(PortablePaths paths, Guid? id = null)
    {
        _paths = paths;
        Id = id ?? Guid.NewGuid();
    }

    private string Gui => Path.Combine(_paths.BaseDirectory, PortablePaths.GuiExeFileName);
    private string Helper => Path.Combine(_paths.BaseDirectory, $"BootAssistant.Update.{Id:N}.exe");
    private string Backup(string name) => Path.Combine(_paths.BaseDirectory, $"{name}.{Id:N}.bak");
    internal string StagedFile(string name) => Path.Combine(_paths.BaseDirectory, $"{name}.{Id:N}.new");

    public void StartInstaller()
    {
        File.Copy(Gui, Helper);
        StartAndWaitForReady(Helper, "--apply-update");
        _handedOff = true;
    }

    internal void RunInstaller()
    {
        var logger = new AppLogger(_paths, "Updater");
        try
        {
            Install(() => StartAndWaitForReady(Gui, "--finish-update"));
        }
        catch (Exception ex)
        {
            logger.Error("Could not install the update. Restarting the previous version.", ex);
            try { StartAndWaitForReady(Gui, "--update-failed"); }
            catch (Exception restartError) { logger.Error("Could not restart BootAssistant.", restartError); }
        }
    }

    public void Install(Action startReplacement)
    {
        try
        {
            foreach (string name in Executables)
            {
                File.Replace(StagedFile(name), Path.Combine(_paths.BaseDirectory, name), Backup(name));
            }
            startReplacement();
        }
        catch
        {
            foreach (string name in Executables.Reverse())
            {
                string backup = Backup(name);
                if (File.Exists(backup))
                    File.Move(backup, Path.Combine(_paths.BaseDirectory, name), overwrite: true);
            }
            throw;
        }
    }

    private string EventName(int pid) => $@"Local\BootAssistant_Update_{Id:N}_{pid}";

    private void StartAndWaitForReady(string exe, string command)
    {
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, EventName(Environment.ProcessId));
        ProcessStartInfo start = new(exe)
        {
            WorkingDirectory = _paths.BaseDirectory,
            UseShellExecute = false,
            ArgumentList = { command, Id.ToString("N"), Environment.ProcessId.ToString() },
        };
        using Process child = Process.Start(start) ?? throw new InvalidOperationException("Could not start BootAssistant.");
        Stopwatch timer = Stopwatch.StartNew();
        while (!ready.WaitOne(100))
        {
            if (child.HasExited || timer.Elapsed > TimeSpan.FromSeconds(20))
                throw new InvalidOperationException("The update process did not start.");
        }
    }

    internal bool WaitForParent(int pid, bool isInstaller)
    {
        if (!string.Equals(Environment.ProcessPath, isInstaller ? Helper : Gui, StringComparison.OrdinalIgnoreCase) ||
            !EventWaitHandle.TryOpenExisting(EventName(pid), out var ready))
            return false;

        using (ready)
        using (Process parent = Process.GetProcessById(pid))
        {
            if (!string.Equals(parent.MainModule?.FileName, isInstaller ? Gui : Helper, StringComparison.OrdinalIgnoreCase))
                return false;
            ready.Set();
            return parent.WaitForExit(30_000);
        }
    }

    internal void CleanBackups()
    {
        foreach (string name in Executables) TryDelete(Backup(name));
    }

    public void Dispose()
    {
        if (_handedOff) return;
        foreach (string name in Executables) TryDelete(StagedFile(name));
        if (!string.Equals(Environment.ProcessPath, Helper, StringComparison.OrdinalIgnoreCase)) TryDelete(Helper);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
