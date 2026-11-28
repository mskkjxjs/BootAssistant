using Avalonia;
using BootAssistant.App.Services;
using BootAssistant.Core;

namespace BootAssistant.App;

public static class Program
{
    internal static SingleInstanceGuard? InstanceGuard { get; private set; }

    [STAThread]
    public static void Main(string[] args)
    {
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
