using System.Text.Json;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Settings;
using Xunit;

namespace TXZRemote.Core.Tests.Settings;

public sealed class SettingsJsonTests
{
    [Fact]
    public void DefaultsMatchWindowsBaseline()
    {
        var settings = new PersistedSettings();

        Assert.Equal(AdbMode.Bundled, settings.AdbMode);
        Assert.True(settings.RestartAdbOnLaunch);
        Assert.False(settings.CaptureLogcatOnLog);
        Assert.Equal("com.txzing.voiceassistant", settings.VirtualMicTargetPackage);
        Assert.Equal("zh-CN-XiaoxiaoNeural", settings.VirtualMicVoiceIdentifier);
        Assert.False(settings.VirtualMicIsolateDeviceMicrophone);
        Assert.False(settings.ScreenMirrorControlEnabled);
    }

    [Fact]
    public void ExistingElectronJsonRoundTrips()
    {
        const string json = """
            {
              "version": 1,
              "adbMode": "custom",
              "adbCustomPath": "C:\\adb\\adb.exe",
              "restartAdbOnLaunch": false,
              "captureLogcatOnLog": true,
              "nicknames": { "device|model": "测试设备" },
              "pairHost": "10.0.0.5",
              "pairPort": "37123",
              "connectHost": "10.0.0.5",
              "connectPort": "5555",
              "voiceHistory": [
                {
                  "text": "你好小踢",
                  "useCount": 2,
                  "lastUsed": "2026-11-24T08:00:00.000Z",
                  "isFavorite": true
                }
              ],
              "micMuteStates": {
                "device|model": {
                  "mode": "app",
                  "packageName": "com.txzing.voiceassistant",
                  "serial": "device-1",
                  "updatedAt": "2026-11-24T08:01:00.000Z"
                }
              },
              "mockLocationStates": {},
              "mockLocationLastPlace": {
                "name": "深圳北站",
                "address": "广东省深圳市龙华区",
                "coordinate": { "latitude": 22.6103, "longitude": 114.0294 }
              },
              "virtualMicTargetPackage": "com.txzing.voiceassistant",
              "virtualMicVoiceIdentifier": "zh-CN-YunxiNeural",
              "virtualMicIsolateDeviceMicrophone": true,
              "virtualMicMicIsolationPendingSerial": "device-1",
              "screenMirrorControlEnabled": true
            }
            """;

        var settings = SettingsJson.Deserialize(json);
        Assert.Equal(AdbMode.Custom, settings.AdbMode);
        Assert.Equal(@"C:\adb\adb.exe", settings.AdbCustomPath);
        Assert.True(settings.CaptureLogcatOnLog);
        Assert.Equal("测试设备", settings.Nicknames["device|model"]);
        Assert.Equal(MicMuteMode.App, settings.MicMuteStates["device|model"].Mode);
        Assert.Equal(22.6103, settings.MockLocationLastPlace!.Coordinate.Latitude, 7);
        Assert.True(settings.ScreenMirrorControlEnabled);

        var serialized = SettingsJson.Serialize(settings);
        using var document = JsonDocument.Parse(serialized);
        Assert.Equal("custom", document.RootElement.GetProperty("adbMode").GetString());
        Assert.Equal("app", document.RootElement.GetProperty("micMuteStates")
            .GetProperty("device|model").GetProperty("mode").GetString());
        Assert.Equal("C:\\adb\\adb.exe", document.RootElement.GetProperty("adbCustomPath").GetString());
    }

    [Fact]
    public void MissingFieldsUseDefaults()
    {
        var settings = SettingsJson.Deserialize("""{"version":1}""");

        Assert.True(settings.RestartAdbOnLaunch);
        Assert.False(settings.CaptureLogcatOnLog);
        Assert.Empty(settings.Nicknames);
        Assert.Equal("zh-CN-XiaoxiaoNeural", settings.VirtualMicVoiceIdentifier);
    }
}
