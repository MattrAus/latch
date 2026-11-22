using System.Text.Json;
using System.Text.Json.Serialization;

namespace Latch.Core.Config;

public static class ConfigSerializer
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static string Serialize(LatchConfig config) =>
        JsonSerializer.Serialize(config, Options);

    public static LatchConfig Deserialize(string json) =>
        JsonSerializer.Deserialize<LatchConfig>(json, Options) ?? new LatchConfig();
}
