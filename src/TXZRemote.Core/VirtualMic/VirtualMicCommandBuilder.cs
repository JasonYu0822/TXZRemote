namespace TXZRemote.Core.VirtualMic;

public static class VirtualMicCommandBuilder
{
    public static string[] SensorPrivacyArgs(string serial, bool enabled)
    {
        var value = serial.Trim();
        if (value.Length == 0)
        {
            return [];
        }

        return
        [
            "-s",
            value,
            "shell",
            "cmd",
            "sensor_privacy",
            enabled ? "enable" : "disable",
            "0",
            "microphone"
        ];
    }

    public static VirtualMicCapabilityCommands CapabilityCommands(
        string serial,
        string targetPackage)
    {
        var prefix = new[] { "-s", serial, "shell" };
        return new VirtualMicCapabilityCommands(
            Sdk: Prefix(prefix, "getprop", "ro.build.version.sdk"),
            Release: Prefix(prefix, "getprop", "ro.build.version.release"),
            ShellPackage: Prefix(
                prefix,
                "dumpsys",
                "package",
                "com.android.shell"),
            AudioPolicy: Prefix(
                prefix,
                "dumpsys",
                "media.audio_policy"),
            TargetPackage: Prefix(prefix, "dumpsys", "package", targetPackage),
            Id: Prefix(prefix, "id"),
            SubmixLib32: Prefix(
                prefix,
                "ls",
                "/vendor/lib/hw/audio.r_submix.default.so"),
            SubmixLib64: Prefix(
                prefix,
                "ls",
                "/vendor/lib64/hw/audio.r_submix.default.so"),
            PermissionCheck: Prefix(
                prefix,
                "pm",
                "check-permission",
                "android.permission.MODIFY_AUDIO_ROUTING",
                "com.android.shell"));
    }

    private static string[] Prefix(string[] prefix, params string[] values)
    {
        var result = new string[prefix.Length + values.Length];
        prefix.CopyTo(result, 0);
        values.CopyTo(result, prefix.Length);
        return result;
    }
}
