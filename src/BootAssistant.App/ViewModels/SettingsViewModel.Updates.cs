using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using BootAssistant.App.Services;
using BootAssistant.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BootAssistant.App.ViewModels;

public partial class SettingsViewModel
{
    private readonly ReleaseUpdateService _updates;
    private ReleaseInfo? _available;
    private string _statusKey = "Update_Hint";

    [ObservableProperty] private bool _checkForUpdatesOnStartup;
    [ObservableProperty] private bool _isChecking;
    [ObservableProperty] private bool _isDownloading;
    [ObservableProperty] private bool _isRestarting;
    [ObservableProperty] private int _downloadProgress;
    public bool CanSavePreferences => _state.IsDirectoryWritable;

    public string UpdateStatus => _statusKey == "Update_Available" && _available is not null
        ? L.Format(_statusKey, _available.Version, _available.Size / 1048576d)
        : L[_statusKey];

    // Only replace the two executables in a published, self-contained portable bundle.
    public bool CanInstall => _available is not null && _state.IsDirectoryWritable &&
        string.Equals(Environment.ProcessPath, Path.Combine(_state.Paths.BaseDirectory, PortablePaths.GuiExeFileName),
            StringComparison.OrdinalIgnoreCase) &&
        !File.Exists(Path.Combine(_state.Paths.BaseDirectory, "BootAssistant.dll")) &&
        File.Exists(Path.Combine(_state.Paths.BaseDirectory, PortablePaths.RunnerExeFileName));

    partial void OnCheckForUpdatesOnStartupChanged(bool value)
    {
        _state.Config.Settings.CheckForUpdatesOnStartup = value;
        try
        {
            _state.SaveConfig();
        }
        catch (Exception ex)
        {
            _checkForUpdatesOnStartup = _state.Config.Settings.CheckForUpdatesOnStartup = !value;
            _state.Toast.Error(ex.Message);
        }
    }

    private void ShowUpdateStatus(string key)
    {
        _statusKey = key;
        OnPropertyChanged(nameof(UpdateStatus));
        OnPropertyChanged(nameof(CanInstall));
    }

    [RelayCommand]
    private Task CheckForUpdatesAsync() => CheckAsync(atStartup: false);

    public async Task CheckAsync(bool atStartup)
    {
        if (IsChecking || IsDownloading) return;
        IsChecking = true;
        _available = null;
        ShowUpdateStatus("Update_Checking");
        try
        {
            _available = await _updates.CheckAsync(CancellationToken.None);
            ShowUpdateStatus(_available is null ? "Update_Current" : CanInstall ? "Update_Available" : "Update_Manual");
            if (atStartup && _available is not null)
                _state.Toast.Info(L.Format("Update_Notification", _available.Version));
        }
        catch (Exception ex)
        {
            _state.Logger.Error("Failed to check for updates.", ex);
            ShowUpdateStatus("Update_CheckFailed");
        }
        finally
        {
            IsChecking = false;
        }
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task InstallUpdateAsync(CancellationToken cancellationToken)
    {
        if (!CanInstall || _available is null || IsChecking ||
            Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop ||
            desktop.MainWindow?.DataContext is not MainWindowViewModel main) return;

        bool HasDraft() => main.TasksVm.Editor.IsOpen || main.TasksVm.IsOrganizerOpen || main.TasksVm.IsSaveTemplateOpen;
        if (HasDraft())
        {
            _state.Toast.Warn(L["Update_CloseEditor"]);
            return;
        }

        IsDownloading = true;
        DownloadProgress = 0;
        ShowUpdateStatus("Update_Downloading");
        try
        {
            var progress = new Progress<int>(value => DownloadProgress = value);
            using PreparedUpdate update = await _updates.DownloadAsync(_available, _state.Paths, progress, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (HasDraft())
            {
                _state.Toast.Warn(L["Update_CloseEditor"]);
                ShowUpdateStatus("Update_Available");
                return;
            }

            IsRestarting = true;
            ShowUpdateStatus("Update_Restarting");
            await Task.Run(update.StartInstaller);
            IsRestarting = false;
            IsDownloading = false;
            desktop.Shutdown();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            ShowUpdateStatus("Update_Available");
        }
        catch (Exception ex)
        {
            _state.Logger.Error("Failed to update BootAssistant.", ex);
            ShowUpdateStatus("Update_InstallFailed");
            _state.Toast.Error(ex.Message);
        }
        finally
        {
            IsDownloading = false;
            IsRestarting = false;
        }
    }
}
