using TXZRemote.Core.Domain;
using TXZRemote.Core.VirtualMic;
using Xunit;

namespace TXZRemote.Core.Tests.VirtualMic;

public sealed class VirtualMicProtocolTests
{
    [Fact]
    public void ParsesSdkShellUidRoutingPermissionSubmixUidAndInstallState()
    {
        Assert.Equal(33, VirtualMicCapabilityParser.ParseSdk("33\n"));
        Assert.Equal(2000, VirtualMicCapabilityParser.ParseShellUid(
            "uid=2000(shell) gid=2000(shell)"));
        Assert.True(VirtualMicCapabilityParser.ShellHasModifyAudioRouting(
            "android.permission.MODIFY_AUDIO_ROUTING: granted=true, flags=0x0"));
        Assert.False(VirtualMicCapabilityParser.ShellHasModifyAudioRouting(
            "android.permission.MODIFY_AUDIO_ROUTING: granted=false, flags=0x0"));
        Assert.True(VirtualMicCapabilityParser.HasRemoteSubmix(
            "Module r_submix\naudio.r_submix.default"));
        Assert.Equal(10123, VirtualMicCapabilityParser.ParseTargetUid(
            "userId=10123\n"));
        Assert.True(VirtualMicCapabilityParser.TargetIsInstalled(
            "Package [com.txzing.voiceassistant] (abc):\n  userId=10123"));
        Assert.False(VirtualMicCapabilityParser.TargetIsInstalled(
            "Unable to find package: com.foo"));
    }

    [Fact]
    public void ParsesPermissionSpanningLinesAndRejectsMalformedValues()
    {
        Assert.True(VirtualMicCapabilityParser.ShellHasModifyAudioRouting(
            """
            android.permission.MODIFY_AUDIO_ROUTING:
              granted=true, flags=0x0
            android.permission.OTHER:
              granted=false
            """));
        Assert.False(VirtualMicCapabilityParser.ShellHasModifyAudioRouting(
            "android.permission.MODIFY_AUDIO_ROUTING: granted=false"));
        Assert.Null(VirtualMicCapabilityParser.ParseSdk("sdk unknown"));
        Assert.Null(VirtualMicCapabilityParser.ParseShellUid("uid=(shell)"));
        Assert.Null(VirtualMicCapabilityParser.ParseTargetUid("userId=none"));
    }

    [Fact]
    public void RequiresAndroid13RoutingSubmixInstallAndPositiveUid()
    {
        var capabilities = new VirtualMicCapabilities(
            SdkInt: 33,
            Release: "13",
            ShellHasRouting: true,
            HasRemoteSubmix: true,
            TargetInstalled: true,
            TargetUid: 10126,
            ShellUid: 2000);
        Assert.True(VirtualMicCapabilityParser.CanInject(capabilities));
        Assert.Null(VirtualMicCapabilityParser.CapabilityFailureReason(capabilities));
        Assert.Contains(
            "Android 13+",
            VirtualMicCapabilityParser.CapabilityFailureReason(
                capabilities with { SdkInt = 32 })!);
        Assert.Contains(
            "MODIFY_AUDIO_ROUTING",
            VirtualMicCapabilityParser.CapabilityFailureReason(
                capabilities with { ShellHasRouting = false })!);
        Assert.Contains(
            "r_submix",
            VirtualMicCapabilityParser.CapabilityFailureReason(
                capabilities with { HasRemoteSubmix = false })!);
        Assert.Contains(
            "未安装",
            VirtualMicCapabilityParser.CapabilityFailureReason(
                capabilities with { TargetInstalled = false })!);
        Assert.Contains(
            "UID",
            VirtualMicCapabilityParser.CapabilityFailureReason(
                capabilities with { TargetUid = 0 })!);
    }

    [Fact]
    public void BuildsTheSameBoundedCapabilityCommandSet()
    {
        var commands = VirtualMicCommandBuilder.CapabilityCommands(
            "S",
            "com.example");
        Assert.Equal(
            new[] { "-s", "S", "shell", "getprop", "ro.build.version.sdk" },
            commands.Sdk);
        Assert.Equal(
            new[] { "-s", "S", "shell", "getprop", "ro.build.version.release" },
            commands.Release);
        Assert.Equal(
            new[] { "-s", "S", "shell", "dumpsys", "package", "com.android.shell" },
            commands.ShellPackage);
        Assert.Equal(
            new[] { "-s", "S", "shell", "dumpsys", "media.audio_policy" },
            commands.AudioPolicy);
        Assert.Equal(
            new[] { "-s", "S", "shell", "dumpsys", "package", "com.example" },
            commands.TargetPackage);
        Assert.Equal(
            new[] { "-s", "S", "shell", "id" },
            commands.Id);
        Assert.Equal(
            new[] { "-s", "S", "shell", "ls", "/vendor/lib/hw/audio.r_submix.default.so" },
            commands.SubmixLib32);
        Assert.Equal(
            new[] { "-s", "S", "shell", "ls", "/vendor/lib64/hw/audio.r_submix.default.so" },
            commands.SubmixLib64);
        Assert.Equal(
            new[]
            {
                "-s",
                "S",
                "shell",
                "pm",
                "check-permission",
                "android.permission.MODIFY_AUDIO_ROUTING",
                "com.android.shell"
            },
            commands.PermissionCheck);
        Assert.Equal(
            new[]
            {
                "-s",
                "S",
                "shell",
                "cmd",
                "sensor_privacy",
                "enable",
                "0",
                "microphone"
            },
            VirtualMicCommandBuilder.SensorPrivacyArgs("S", true));
        Assert.Equal(
            new[]
            {
                "-s",
                "S",
                "shell",
                "cmd",
                "sensor_privacy",
                "disable",
                "0",
                "microphone"
            },
            VirtualMicCommandBuilder.SensorPrivacyArgs("S", false));
        Assert.Empty(VirtualMicCommandBuilder.SensorPrivacyArgs(" ", true));
    }

    [Fact]
    public void AssociatesDevicesFiltersUidAndPrioritizesPhysicalActive()
    {
        var records = VirtualMicRoutingParser.ParseRecords(RoutingDump, 10126);
        Assert.Equal(2, records.Count);
        Assert.Contains("BUILTIN_MIC", records[0].Device);
        Assert.Equal(170, records[1].Session);
        Assert.DoesNotContain(records, entry => entry.Session == 171);
        Assert.Equal(
            new VirtualMicRoutingState(
                VirtualMicRoutingKind.Physical,
                "AUDIO_DEVICE_IN_BUILTIN_MIC, @:bottom"),
            VirtualMicRoutingParser.StateFromRecords(records));
    }

    [Fact]
    public void UsesActiveSubmixAndInactiveSubmixPriorities()
    {
        var activeSubmix = """
            Inputs (1):
              1. Port ID: 63; 0x0000 (AUDIO_INPUT_FLAG_NONE); I/O handle: 120
                 Devices: AUDIO_DEVICE_IN_REMOTE_SUBMIX, @:2036:ap:6mixr:0
                 AudioRecord Clients (1):
                  1. Port ID: 64; Session ID: 170; uid 10126; State: Active
            Total Effects CPU: 0.000000
            """;
        Assert.Equal(
            new VirtualMicRoutingState(
                VirtualMicRoutingKind.Submix,
                "AUDIO_DEVICE_IN_REMOTE_SUBMIX, @:2036:ap:6mixr:0",
                Active: true),
            VirtualMicRoutingParser.StateFromRecords(
                VirtualMicRoutingParser.ParseRecords(activeSubmix, 10126)));

        var inactiveSubmix = new[]
        {
            new VirtualMicRecord(
                170,
                "AUDIO_DEVICE_IN_REMOTE_SUBMIX, @:2036",
                "Inactive")
        };
        Assert.Equal(
            new VirtualMicRoutingState(
                VirtualMicRoutingKind.Submix,
                "AUDIO_DEVICE_IN_REMOTE_SUBMIX, @:2036",
                Active: false),
            VirtualMicRoutingParser.StateFromRecords(inactiveSubmix));

        Assert.Equal(
            "等待目标应用录音",
            VirtualMicRoutingParser.RoutingText(
                new VirtualMicRoutingState(VirtualMicRoutingKind.NoRecord)));
        Assert.Contains(
            "MIC",
            VirtualMicRoutingParser.RoutingText(
                new VirtualMicRoutingState(
                    VirtualMicRoutingKind.Physical,
                    "MIC, @:bottom")));
        Assert.Equal(
            "虚拟输入正在录音",
            VirtualMicRoutingParser.RoutingText(
                new VirtualMicRoutingState(
                    VirtualMicRoutingKind.Submix,
                    "AUDIO_DEVICE_IN_REMOTE_SUBMIX, @:x",
                    Active: true)));
        Assert.Equal(
            "虚拟输入已就绪，等待录音（AUDIO_DEVICE_IN_REMOTE_SUBMIX）",
            VirtualMicRoutingParser.RoutingText(
                new VirtualMicRoutingState(
                    VirtualMicRoutingKind.Submix,
                    "AUDIO_DEVICE_IN_REMOTE_SUBMIX, @:x",
                    Active: false)));
    }

    [Fact]
    public void StopsAtTotalEffectsAndFallsBackToFirstRecord()
    {
        var dump = """
            Inputs (2):
              1. Port ID: 63; 0x0000; I/O handle: 120
                 Devices: AUDIO_DEVICE_IN_REMOTE_SUBMIX, @:2036
                 AudioRecord Clients (1):
                  1. Port ID: 64; Session ID: 170; uid 10126; State: Inactive
            Total Effects CPU: 0.000000
              2. Port ID: 65; 0x0000; I/O handle: 121
                 Devices: AUDIO_DEVICE_IN_BUILTIN_MIC, @:bottom
                 AudioRecord Clients (1):
                  1. Port ID: 66; Session ID: 171; uid 10126; State: Active
            """;
        var records = VirtualMicRoutingParser.ParseRecords(dump, 10126);
        Assert.Single(records);
        Assert.Equal(170, records[0].Session);

        Assert.Equal(
            new VirtualMicRoutingState(
                VirtualMicRoutingKind.Physical,
                "SOMETHING"),
            VirtualMicRoutingParser.StateFromRecords(
                new[]
                {
                    new VirtualMicRecord(1, "SOMETHING", "Inactive")
                }));
    }

    private const string RoutingDump = """
        Inputs (2):
          1. Port ID: 61; 0x0000 (AUDIO_INPUT_FLAG_NONE); I/O handle: 118
             AUDIO_FORMAT_PCM_16_BIT; 16000; Channel mask: 0xc
             Devices: AUDIO_DEVICE_IN_BUILTIN_MIC, @:bottom
           - Effects (1):
            1. Effect ID: 35; Attached to I/O handle: 118; Session: 161;
               Music Effect? no; "Acoustic Echo Canceler"; Enabled; Active
             AudioRecord Clients (1):
              1. Port ID: 62; Session ID: 161; uid 10126; State: Active
          2. Port ID: 63; 0x0000 (AUDIO_INPUT_FLAG_NONE); I/O handle: 120
             AUDIO_FORMAT_PCM_16_BIT; 48000; Channel mask: 0x1
             Devices: AUDIO_DEVICE_IN_REMOTE_SUBMIX, @:2036:ap:6mixr:0
             AudioRecord Clients (2):
              1. Port ID: 64; Session ID: 170; uid 10126; State: Inactive
              2. Port ID: 65; Session ID: 171; uid 2000; State: Active
        Total Effects CPU: 0.000000
        """;
}
