using System.Text.Json;
using System.Text.Json.Serialization;

namespace TXZRemote.Core.Settings;

public static class SettingsJson
{
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    public static PersistedSettings Deserialize(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        return JsonSerializer.Deserialize<PersistedSettings>(json, Options)
            ?? new PersistedSettings();
    }

    public static string Serialize(PersistedSettings settings, bool indented = true)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var options = new JsonSerializerOptions(Options)
        {
            WriteIndented = indented
        };
        return JsonSerializer.Serialize(settings, options);
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = true
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return options;
    }
}
