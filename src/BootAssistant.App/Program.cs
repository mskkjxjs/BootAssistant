using Avalonia;
using BootAssistant.App.Services;
using BootAssistant.Core;

namespace BootAssistant.App;

public static class Program
{
    internal static SingleInstanceGuard? InstanceGuard { get; private set; }
    internal static bool? UpdateSucceeded { get; private set; }

    [STAThread]
    public static void Main(string[] args)
    {
        if (args is [string command, string token, string pid] && command is "--apply-update" or "--finish-update" or "--update-failed")
        {
            if (!Guid.TryParseExact(token, "N", out Guid id) || !int.TryParse(pid, out int parentId)) return;
            using var update = new PreparedUpdate(PortablePaths.Default, id);
            bool isInstaller = command == "--apply-update";
            if (!update.WaitForParent(parentId, isInstaller)) return;
            if (isInstaller)
            {
                update.RunInstaller();
                return;
            }
            UpdateSucceeded = command == "--finish-update";
            if (UpdateSucceeded.Value) update.CleanBackups();
        }

        InstanceGuard = SingleInstanceGuard.AcquireOrNotifyExisting(PortablePaths.Default.BaseDirectory);
        if (!InstanceGuard.IsFirstInstance)
        {
            InstanceGuard.Dispose();
            return;
        }

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            InstanceGuard.Dispose();
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
