using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using BootAssistant.App.Services;
using BootAssistant.Core.Models;
using BootAssistant.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BootAssistant.App.ViewModels;

public partial class TemplateParamInputViewModel : ViewModelBase
{
    private readonly Action _onChanged;
    private readonly Action<string>? _onFilePicked;

    public TemplateParamInputViewModel(
        TemplateParameter definition,
        bool isEnglish,
        Action onChanged,
        Action<string>? onFilePicked = null)
    {
        _onChanged = onChanged;
        _onFilePicked = onFilePicked;
        Key = definition.Key;
        Label = definition.GetDisplayLabel(isEnglish);
        Description = definition.GetDisplayDescription(isEnglish);
        Placeholder = definition.Placeholder;
        Required = definition.Required;
        Kind = definition.Kind;
        _value = definition.DefaultValue;

        if (Kind == TemplateParamKind.Select)
        {
            foreach (TemplateParamOption opt in definition.Options)
            {
                SelectOptions.Add(new FilterChoice<string>(opt.Value, opt.GetDisplayLabel(isEnglish)));
            }

            _selectedOption = SelectOptions.FirstOrDefault(o => string.Equals(o.Value, _value, StringComparison.OrdinalIgnoreCase))
                ?? SelectOptions.FirstOrDefault();
            if (_selectedOption is not null)
            {
                _value = _selectedOption.Value;
            }
        }
    }

    public string Key { get; }
    public string Label { get; }
    public string Description { get; }
    public string Placeholder { get; }
    public bool Required { get; }
    public TemplateParamKind Kind { get; }

    public bool IsPlainText => Kind == TemplateParamKind.Text;
    public bool IsPathPicker => Kind is TemplateParamKind.FilePath or TemplateParamKind.FolderPath;
    public bool IsSelect => Kind == TemplateParamKind.Select;

    public ObservableCollection<FilterChoice<string>> SelectOptions { get; } = [];

    [ObservableProperty]
    private string _value;

    [ObservableProperty]
    private FilterChoice<string>? _selectedOption;

    partial void OnValueChanged(string value) => _onChanged();

    partial void OnSelectedOptionChanged(FilterChoice<string>? value)
    {
        if (value is not null && Value != value.Value)
        {
            Value = value.Value;
        }
    }

    [RelayCommand]
    private async Task BrowseAsync()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } win })
        {
            return;
        }

        if (Kind == TemplateParamKind.FilePath)
        {
            IReadOnlyList<IStorageFile> picked = await win.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = Label,
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new FilePickerFileType(L.Bi("应用程序与脚本 (*.exe;*.bat;*.cmd;*.ps1)", "Programs & Scripts (*.exe;*.bat;*.cmd;*.ps1)"))
                    {
                        Patterns = ["*.exe", "*.bat", "*.cmd", "*.ps1", "*.lnk"],
                    },
                    FilePickerFileTypes.All,
                ],
            });

            if (picked.Count > 0 && picked[0].TryGetLocalPath() is { } localFile)
            {
                Value = localFile;
                _onFilePicked?.Invoke(localFile);
            }
        }
        else if (Kind == TemplateParamKind.FolderPath)
        {
            IReadOnlyList<IStorageFolder> folders = await win.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = Label,
                AllowMultiple = false,
            });

            if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } localDir)
            {
                Value = localDir;
            }
        }
    }
}

public sealed record TemplateCardViewModel(
    ScriptTemplate Model,
    string DisplayName,
    string DisplayDescription,
    string DisplayCategory,
    string BadgeText,
    string TriggerHint);

public partial class TemplatesViewModel : ViewModelBase
{
    private readonly AppStateService _state;
    private string _defaultTemplateTaskName = string.Empty;

    public TemplatesViewModel(AppStateService state)
    {
        _state = state;
        _state.StateChanged += ReloadTemplates;
        Localizer.Instance.LanguageChanged += ReloadTemplates;
        ReloadTemplates();
    }

    public ObservableCollection<TemplateCardViewModel> Templates { get; } = [];
    public ObservableCollection<TemplateParamInputViewModel> ParameterInputs { get; } = [];

    [ObservableProperty]
    private TemplateCardViewModel? _selectedTemplate;

    [ObservableProperty]
    private bool _hasSelectedTemplate;

    [ObservableProperty]
    private bool _hasParameters;

    [ObservableProperty]
    private string _taskNameInput = string.Empty;

    [ObservableProperty]
    private decimal _delaySecondsInput;

    [ObservableProperty]
    private string _scriptPreviewText = string.Empty;

    partial void OnDelaySecondsInputChanged(decimal value) => UpdatePreview();

    partial void OnSelectedTemplateChanged(TemplateCardViewModel? value)
    {
        HasSelectedTemplate = value is not null;
        ParameterInputs.Clear();

        if (value is null)
        {
            TaskNameInput = string.Empty;
            _defaultTemplateTaskName = string.Empty;
            DelaySecondsInput = 0;
            ScriptPreviewText = string.Empty;
            HasParameters = false;
            return;
        }

        bool isEn = L.IsEnglish;
        _defaultTemplateTaskName = value.DisplayName;
        TaskNameInput = value.DisplayName;
        DelaySecondsInput = value.Model.RecommendedDelaySeconds;

        foreach (TemplateParameter p in value.Model.Parameters)
        {
            Action<string>? fileHook = p.Key == "AppPath" ? OnAppPathPicked : null;
            ParameterInputs.Add(new TemplateParamInputViewModel(p, isEn, UpdatePreview, fileHook));
        }

        HasParameters = ParameterInputs.Count > 0;
        UpdatePreview();
    }

    private void OnAppPathPicked(string filePath)
    {
        if (string.IsNullOrWhiteSpace(TaskNameInput) ||
            string.Equals(TaskNameInput.Trim(), _defaultTemplateTaskName, StringComparison.OrdinalIgnoreCase))
        {
            string stem = Path.GetFileNameWithoutExtension(filePath);
            if (!string.IsNullOrWhiteSpace(stem))
            {
                TaskNameInput = stem;
            }
        }
    }

    [RelayCommand]
    public void ReloadTemplates()
    {
        string? prevId = SelectedTemplate?.Model.Id;
        bool isEn = L.IsEnglish;

        Templates.Clear();
        foreach (ScriptTemplate tpl in _state.TemplateService.LoadAll())
        {
            Templates.Add(new TemplateCardViewModel(
                tpl,
                tpl.GetDisplayName(isEn),
                tpl.GetDisplayDescription(isEn),
                tpl.GetDisplayCategory(isEn),
                tpl.IsBuiltIn ? L["Templates_BuiltInBadge"] : L["Templates_CustomBadge"],
                CronHelper.SummarizeTriggers(tpl.RecommendedTriggers, isEn)));
        }

        SelectedTemplate = Templates.FirstOrDefault(t => t.Model.Id == prevId) ?? Templates.FirstOrDefault();
    }

    [RelayCommand]
    private void GenerateAndEdit()
    {
        if (SelectedTemplate is null)
        {
            return;
        }

        foreach (TemplateParamInputViewModel p in ParameterInputs)
        {
            if (p.Required && string.IsNullOrWhiteSpace(p.Value))
            {
                _state.Toast.Warn(L.Bi($"请填写必填参数：{p.Label}", $"Please fill in required parameter: {p.Label}"));
                return;
            }
        }

        try
        {
            Dictionary<string, string> values = ParameterInputs.ToDictionary(static p => p.Key, static p => p.Value);
            TaskDefinition draft = _state.TemplateService.MaterializeTemplate(
                SelectedTemplate.Model,
                values,
                TaskNameInput.Trim(),
                (int)Math.Max(0, DelaySecondsInput),
                L.IsEnglish);

            _state.Toast.Success(L.Bi(
                $"已生成脚本 {draft.ScriptPath}，请确认任务配置并保存。",
                $"Generated script '{draft.ScriptPath}'. Review and save the task."));
            _state.RequestOpenEditor(draft, isNew: true);
        }
        catch (Exception ex)
        {
            _state.Toast.Error(ex.Message);
        }
    }

    private void UpdatePreview()
    {
        if (SelectedTemplate is null)
        {
            ScriptPreviewText = string.Empty;
            return;
        }

        string rendered = SelectedTemplate.Model.ScriptContent;
        foreach (TemplateParamInputViewModel p in ParameterInputs)
        {
            rendered = rendered.Replace("{{" + p.Key + "}}", p.Value ?? string.Empty, StringComparison.Ordinal);
        }

        if (SelectedTemplate.Model.ScriptExtension.Equals(".ps1", StringComparison.OrdinalIgnoreCase))
        {
            rendered = Ps1DelaySynchronizer.ApplyDelayBlockToContent(rendered, (int)Math.Max(0, DelaySecondsInput));
        }

        ScriptPreviewText = rendered;
    }
}
