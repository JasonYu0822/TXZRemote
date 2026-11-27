using System.Text;
using System.Text.Json;
using TXZRemote.Core.Settings;

namespace TXZRemote.Infrastructure.Settings;

public sealed class SettingsStore
{
    private readonly object sync = new();
    private readonly string filePath;
    private PersistedSettings value;

    public SettingsStore(string filePath)
    {
        this.filePath = filePath;
        value = Load();
    }

    public static string DefaultPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "同行者设备测试助手",
            "settings.json");

    public string FilePath => filePath;

    public PersistedSettings Current
    {
        get
        {
            lock (sync)
            {
                return value;
            }
        }
    }

    public void Update(Func<PersistedSettings, PersistedSettings> updater)
    {
        ArgumentNullException.ThrowIfNull(updater);
        lock (sync)
        {
            value = updater(value) with { Version = 1 };
            Save();
        }
    }

    public void Replace(PersistedSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (sync)
        {
            value = settings with { Version = 1 };
            Save();
        }
    }

    private PersistedSettings Load()
    {
        if (!File.Exists(filePath))
        {
            return new PersistedSettings();
        }

        try
        {
            return SettingsJson.Deserialize(File.ReadAllText(filePath, Encoding.UTF8));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return new PersistedSettings();
        }
    }

    private void Save()
    {
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporary = $"{filePath}.tmp";
        File.WriteAllText(temporary, SettingsJson.Serialize(value), new UTF8Encoding(false));
        File.Move(temporary, filePath, overwrite: true);
    }
}
