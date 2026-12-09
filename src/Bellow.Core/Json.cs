using System.Text.Json.Serialization;

namespace Bellow.Core;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(RequestSpec))]
[JsonSerializable(typeof(EnvironmentSpec))]
[JsonSerializable(typeof(List<HistoryEntry>))]
[JsonSerializable(typeof(Settings))]
[JsonSerializable(typeof(Session))]
public partial class BellowJson : JsonSerializerContext {
}
