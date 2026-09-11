using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using BootAssistant.Models;
using BootAssistant.Services;
using BootAssistant.ViewModels;

namespace BootAssistant;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            AppSettings settings = SettingsStore.Load();
            desktop.MainWindow = new MainWindow(new MainWindowViewModel(settings));
        }

        base.OnFrameworkInitializationCompleted();
    }
}
