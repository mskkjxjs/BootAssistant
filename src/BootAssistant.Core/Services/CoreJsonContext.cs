using System.Text.Json;
using System.Text.Json.Serialization;
using BootAssistant.Core.Models;

namespace BootAssistant.Core.Services;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    AllowTrailingCommas = true,
    ReadCommentHandling = JsonCommentHandling.Skip)]
[JsonSerializable(typeof(AppConfig))]
[JsonSerializable(typeof(TaskDefinition))]
[JsonSerializable(typeof(TriggerDefinition))]
[JsonSerializable(typeof(RunRecord))]
[JsonSerializable(typeof(ScriptTemplate))]
[JsonSerializable(typeof(List<ScriptTemplate>))]
public partial class CoreJsonContext : JsonSerializerContext
{
}
