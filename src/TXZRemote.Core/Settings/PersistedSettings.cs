using TXZRemote.Core.Domain;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TXZRemote.Core.Settings;

public enum AdbMode
{
    Bundled,
    Custom
}

public sealed record PersistedSettings
{
    public int Version { get; init; } = 1;
    public AdbMode AdbMode { get; init; } = AdbMode.Bundled;
    public string AdbCustomPath { get; init; } = "";
    public bool RestartAdbOnLaunch { get; init; } = true;
    public bool CaptureLogcatOnLog { get; init; }
    public Dictionary<string, string> Nicknames { get; init; } = [];
    public string PairHost { get; init; } = "";
    public string PairPort { get; init; } = "";
    public string ConnectHost { get; init; } = "";
    public string ConnectPort { get; init; } = "";
    public List<VoiceHistoryEntry> VoiceHistory { get; init; } = [];
    public Dictionary<string, StoredMicMuteState> MicMuteStates { get; init; } = [];
    public Dictionary<string, StoredMockLocationState> MockLocationStates { get; init; } = [];
    public MockLocationPlace? MockLocationLastPlace { get; init; }
    public string VirtualMicTargetPackage { get; init; } = SettingsDefaults.VirtualMicTargetPackage;
    public string VirtualMicVoiceIdentifier { get; init; } = SettingsDefaults.VirtualMicVoiceIdentifier;
    public bool VirtualMicIsolateDeviceMicrophone { get; init; }
    public string? VirtualMicMicIsolationPendingSerial { get; init; }
    public bool ScreenMirrorControlEnabled { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalProperties { get; init; }
}

public static class SettingsDefaults
{
    public const string VirtualMicTargetPackage = "com.txzing.voiceassistant";
    public const string VirtualMicVoiceIdentifier = "zh-CN-XiaoxiaoNeural";
}
