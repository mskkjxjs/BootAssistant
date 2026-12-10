using System.Text.Json.Serialization;

namespace BootAssistant.Core.Models;

public sealed class ScriptTemplate
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string DescriptionEn { get; set; } = string.Empty;
    public string Category { get; set; } = "General";
    public string CategoryEn { get; set; } = "General";
    public string ScriptFileName { get; set; } = "script.ps1";
    public string ScriptExtension { get; set; } = ".ps1";
    public List<TemplateParameter> Parameters { get; set; } = [];
    public List<TriggerDefinition> RecommendedTriggers { get; set; } = [];
    public int RecommendedDelaySeconds { get; set; }
    public bool RecommendedHideWindow { get; set; } = true;
    public TaskWindowStyle RecommendedWindowStyle { get; set; } = TaskWindowStyle.Hidden;

    [JsonIgnore]
    public string ScriptContent { get; set; } = string.Empty;

    [JsonIgnore]
    public bool IsBuiltIn { get; set; }

    public string GetDisplayName(bool isEnglish) =>
        isEnglish && !string.IsNullOrWhiteSpace(NameEn) ? NameEn : Name;

    public string GetDisplayDescription(bool isEnglish) =>
        isEnglish && !string.IsNullOrWhiteSpace(DescriptionEn) ? DescriptionEn : Description;

    public string GetDisplayCategory(bool isEnglish) =>
        isEnglish && !string.IsNullOrWhiteSpace(CategoryEn) ? CategoryEn : Category;
}

public sealed class TemplateParameter
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string LabelEn { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string DescriptionEn { get; set; } = string.Empty;
    public string DefaultValue { get; set; } = string.Empty;
    public string Placeholder { get; set; } = string.Empty;
    public bool Required { get; set; } = true;
    public TemplateParamKind Kind { get; set; } = TemplateParamKind.Text;
    public List<TemplateParamOption> Options { get; set; } = [];

    public string GetDisplayLabel(bool isEnglish) =>
        isEnglish && !string.IsNullOrWhiteSpace(LabelEn) ? LabelEn : Label;

    public string GetDisplayDescription(bool isEnglish) =>
        isEnglish && !string.IsNullOrWhiteSpace(DescriptionEn) ? DescriptionEn : Description;
}

public sealed class TemplateParamOption
{
    public string Value { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string LabelEn { get; set; } = string.Empty;

    public string GetDisplayLabel(bool isEnglish) =>
        isEnglish && !string.IsNullOrWhiteSpace(LabelEn) ? LabelEn : Label;
}
