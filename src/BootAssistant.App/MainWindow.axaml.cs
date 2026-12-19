using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using BootAssistant.App.ViewModels;
using BootAssistant.Core.Models;
using FluentAvalonia.UI.Controls;
using FluentAvalonia.UI.Windowing;

namespace BootAssistant.App;

public partial class MainWindow : FAAppWindow
{
    public MainWindow()
    {
        InitializeComponent();

        // Enable Mica on Windows 11 (Build 22000+), degrade cleanly to solid color on Windows 10
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            TransparencyLevelHint = [WindowTransparencyLevel.Mica, WindowTransparencyLevel.None];
        }
        else
        {
            TransparencyLevelHint = [WindowTransparencyLevel.None];
        }

        AddHandler(DragDrop.DropEvent, OnWindowDrop);
        Opened += OnWindowOpened;
        Closing += OnWindowClosing;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is MainWindowViewModel vm)
        {
            vm.PropertyChanged += OnViewModelPropertyChanged;
            SyncNavSelection(vm.SelectedPageTag);
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is MainWindowViewModel vm && e.PropertyName == nameof(MainWindowViewModel.SelectedPageTag))
        {
            SyncNavSelection(vm.SelectedPageTag);
        }
    }

    private void SyncNavSelection(string tag)
    {
        foreach (object? obj in RootNav.MenuItems.Concat(RootNav.FooterMenuItems))
        {
            if (obj is FANavigationViewItem nvi && string.Equals(nvi.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
            {
                if (!ReferenceEquals(RootNav.SelectedItem, nvi))
                {
                    RootNav.SelectedItem = nvi;
                }
                break;
            }
        }
    }

    private void OnNavSelectionChanged(object? sender, FANavigationViewSelectionChangedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm &&
            e.SelectedItem is FANavigationViewItem { Tag: string tag })
        {
            vm.NavigateByTag(tag);
        }
    }

    private void OnWindowDrop(object? sender, DragEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        IEnumerable<IStorageItem>? items = e.DataTransfer.TryGetFiles();
        if (items is null)
        {
            return;
        }

        List<string> paths = [];
        foreach (IStorageItem item in items)
        {
            if (item.TryGetLocalPath() is { } local && File.Exists(local))
            {
                paths.Add(local);
            }
        }

        if (paths.Count > 0)
        {
            vm.NavigateByTag("tasks");
            vm.TasksVm.HandleDroppedFiles(paths);
        }
    }

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        if (Program.UpdateSucceeded == true)
            vm.Toast.Success(vm.L.Format("Update_Completed", Services.ReleaseUpdateService.CurrentVersion));
        else if (Program.UpdateSucceeded == false)
            vm.Toast.Error(vm.L["Update_InstallFailed"]);
        else if (vm.SettingsVm.CheckForUpdatesOnStartup)
            _ = vm.SettingsVm.CheckAsync(atStartup: true);

        WindowPlacement? wp = vm.State.Config.Settings.WindowPlacement;
        if (wp is null)
        {
            return;
        }

        if (wp.Width >= MinWidth && wp.Height >= MinHeight)
        {
            Width = wp.Width;
            Height = wp.Height;
        }

        if (wp.X > -1000 && wp.Y > -1000)
        {
            Position = new PixelPoint(wp.X, wp.Y);
        }

        if (wp.IsMaximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        if (vm.SettingsVm.IsDownloading)
        {
            e.Cancel = true;
            if (!vm.SettingsVm.IsRestarting) vm.SettingsVm.InstallUpdateCommand.Cancel();
            return;
        }

        bool isMax = WindowState == WindowState.Maximized;
        WindowPlacement prev = vm.State.Config.Settings.WindowPlacement ?? new WindowPlacement();

        vm.State.Config.Settings.WindowPlacement = new WindowPlacement
        {
            X = isMax ? prev.X : Position.X,
            Y = isMax ? prev.Y : Position.Y,
            Width = isMax ? prev.Width : Width,
            Height = isMax ? prev.Height : Height,
            IsMaximized = isMax,
        };

        if (vm.State.IsDirectoryWritable)
        {
            vm.State.ConfigStore.Save(vm.State.Config);
        }
    }
}
