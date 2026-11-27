using System.Text;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Settings;
using TXZRemote.Infrastructure.Settings;
using Xunit;

namespace TXZRemote.Infrastructure.Tests.Settings;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string root = Path.Combine(
        Path.GetTempPath(),
        $"txzremote-settings-tests-{Guid.NewGuid():N}");

    public SettingsStoreTests()
    {
        Directory.CreateDirectory(root);
    }

    [Fact]
    public void MissingFileUsesDefaults()
    {
        var store = new SettingsStore(Path.Combine(root, "settings.json"));

        Assert.True(store.Current.RestartAdbOnLaunch);
        Assert.False(store.Current.CaptureLogcatOnLog);
        Assert.Equal("com.txzing.voiceassistant", store.Current.VirtualMicTargetPackage);
    }

    [Fact]
    public void UpdateWritesAtomicallyAndPreservesUnknownFields()
    {
        var path = Path.Combine(root, "settings.json");
        File.WriteAllText(
            path,
            """
            {
              "version": 1,
              "captureLogcatOnLog": false,
              "nicknames": { "device|model": "旧昵称" },
              "futureField": { "value": 42 }
            }
            """,
            new UTF8Encoding(false));

        var store = new SettingsStore(path);
        store.Update(settings => settings with
        {
            CaptureLogcatOnLog = true,
            Nicknames = new Dictionary<string, string>(settings.Nicknames)
            {
                ["device|model"] = "新昵称"
            }
        });

        Assert.False(File.Exists($"{path}.tmp"));
        var reloaded = new SettingsStore(path);
        Assert.True(reloaded.Current.CaptureLogcatOnLog);
        Assert.Equal("新昵称", reloaded.Current.Nicknames["device|model"]);
        Assert.True(reloaded.Current.AdditionalProperties!.ContainsKey("futureField"));
    }

    [Fact]
    public void CorruptJsonFallsBackWithoutDeletingFile()
    {
        var path = Path.Combine(root, "settings.json");
        File.WriteAllText(path, "{ not json", new UTF8Encoding(false));

        var store = new SettingsStore(path);

        Assert.False(store.Current.CaptureLogcatOnLog);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void ReplaceNormalizesVersion()
    {
        var path = Path.Combine(root, "settings.json");
        var store = new SettingsStore(path);
        store.Replace(new PersistedSettings
        {
            Version = 99,
            VirtualMicVoiceIdentifier = "zh-CN-YunxiNeural"
        });

        var reloaded = new SettingsStore(path);
        Assert.Equal(1, reloaded.Current.Version);
        Assert.Equal("zh-CN-YunxiNeural", reloaded.Current.VirtualMicVoiceIdentifier);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(root, recursive: true);
        }
        catch
        {
        }
    }
}
