using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using BootAssistant.App.Services;
using BootAssistant.App.ViewModels;
using BootAssistant.Core;
using BootAssistant.Core.Services;
using BootAssistant.Scheduling;
using Microsoft.Extensions.DependencyInjection;

namespace BootAssistant.App;

public partial class App : Application
{
    public IServiceProvider? Services { get; private set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        ServiceCollection services = new();
        ConfigureServices(services);
        Services = services.BuildServiceProvider();

        AppStateService state = Services.GetRequiredService<AppStateService>();
        state.ApplyThemePreference(state.Config.Settings.Theme);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            MainWindowViewModel mainVm = Services.GetRequiredService<MainWindowViewModel>();
            MainWindow mainWindow = new()
            {
                DataContext = mainVm,
            };
            desktop.MainWindow = mainWindow;

            Program.InstanceGuard?.StartListeningForActivation(() =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (mainWindow.WindowState == WindowState.Minimized)
                    {
                        mainWindow.WindowState = WindowState.Normal;
                    }

                    mainWindow.Show();
                    mainWindow.Activate();
                });
            });
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton(_ => PortablePaths.Default);
        services.AddSingleton(sp => new AppLogger(sp.GetRequiredService<PortablePaths>(), "GUI"));
        services.AddSingleton<ConfigStore>();
        services.AddSingleton<HistoryStore>();
        services.AddSingleton<InterpreterResolver>();
        services.AddSingleton<TaskValidator>();
        services.AddSingleton<TemplateService>();
        services.AddSingleton<TaskSyncService>();
        services.AddSingleton(_ => new ReleaseUpdateService(new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(25),
            MaxResponseContentBufferSize = 16 * 1024, // Manifest only. Packages are streamed.
        }));
        services.AddSingleton<ToastService>();
        services.AddSingleton<AppStateService>();

        services.AddSingleton<OverviewViewModel>();
        services.AddSingleton<TasksViewModel>();
        services.AddSingleton<HistoryViewModel>();
        services.AddSingleton<TemplatesViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<MainWindowViewModel>();
    }
}
