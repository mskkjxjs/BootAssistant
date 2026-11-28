using BootAssistant.App.Services;
using BootAssistant.Scheduling;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BootAssistant.App.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    private readonly AppStateService _state;

    public MainWindowViewModel(
        AppStateService state,
        OverviewViewModel overviewVm,
        TasksViewModel tasksVm,
        HistoryViewModel historyVm,
        TemplatesViewModel templatesVm,
        SettingsViewModel settingsVm)
    {
        _state = state;
        OverviewVm = overviewVm;
        TasksVm = tasksVm;
        HistoryVm = historyVm;
        TemplatesVm = templatesVm;
        SettingsVm = settingsVm;

        _currentPage = tasksVm;
        _selectedPageTag = "tasks";

        _state.StateChanged += RefreshGlobalBanners;
        _state.NavigatePageRequested += NavigateByTag;
        Localizer.Instance.LanguageChanged += RefreshGlobalBanners;

        RefreshGlobalBanners();
    }

    public AppStateService State => _state;
    public ToastService Toast => _state.Toast;

    public OverviewViewModel OverviewVm { get; }
    public TasksViewModel TasksVm { get; }
    public HistoryViewModel HistoryVm { get; }
    public TemplatesViewModel TemplatesVm { get; }
    public SettingsViewModel SettingsVm { get; }

    [ObservableProperty]
    private ViewModelBase _currentPage;

    [ObservableProperty]
    private string _selectedPageTag;

    [ObservableProperty]
    private bool _showReadOnlyBanner;

    [ObservableProperty]
    private bool _showDriftBanner;

    [ObservableProperty]
    private string _driftBannerText = string.Empty;

    public void NavigateByTag(string tag)
    {
        SelectedPageTag = tag;
        CurrentPage = tag switch
        {
            "overview" => OverviewVm,
            "tasks" => TasksVm,
            "history" => HistoryVm,
            "templates" => TemplatesVm,
            "settings" => SettingsVm,
            _ => TasksVm,
        };
    }

    [RelayCommand]
    private void RepairDriftNow()
    {
        try
        {
            SyncReport report = _state.SyncService.SyncAll(_state.Config, removeOrphans: true, allowElevationPrompt: true, isEnglish: L.IsEnglish);
            if (report.Errors.Count == 0)
            {
                _state.Toast.Success(L.Bi(
                    $"已修复并同步计划任务（更新 {report.CreatedOrUpdated} 项，移除孤儿 {report.DeletedOrphans} 项）。",
                    $"Repaired and synced scheduled tasks ({report.CreatedOrUpdated} updated, {report.DeletedOrphans} orphan(s) removed)."));
            }
            else
            {
                _state.Toast.Warn(string.Join("; ", report.Errors));
            }

            _state.NotifyStateChanged();
        }
        catch (Exception ex)
        {
            _state.Toast.Error(SchedulerErrorMapper.FormatFriendlyMessage(ex, L.IsEnglish));
        }
    }

    private void RefreshGlobalBanners()
    {
        ShowReadOnlyBanner = !_state.IsDirectoryWritable;

        IReadOnlyList<ConsistencyAlert> alerts = _state.SyncService.DetectDriftAndAlerts(_state.Config, L.IsEnglish);
        int actionable = alerts.Count(static a =>
            a.Kind is DriftKind.RunnerPathMoved or DriftKind.MissingInScheduler or DriftKind.DefinitionOutOfSync or DriftKind.OrphanInScheduler);

        ShowDriftBanner = actionable > 0;
        DriftBannerText = actionable > 0 ? L.Format("Banner_DriftDetected", actionable) : string.Empty;
    }
}
