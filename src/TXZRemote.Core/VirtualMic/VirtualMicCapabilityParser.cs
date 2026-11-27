using System.Globalization;
using TXZRemote.Core.Domain;

namespace TXZRemote.Core.VirtualMic;

public static class VirtualMicCapabilityParser
{
    private const string ModifyAudioRouting = "modify_audio_routing";
    private const string PermissionPrefix = "android.permission.";

    public static int? ParseSdk(string output)
    {
        for (var index = 0; index < output.Length; index++)
        {
            if (!char.IsAsciiDigit(output[index]))
            {
                continue;
            }

            var end = index;
            while (end < output.Length && char.IsAsciiDigit(output[end]))
            {
                end++;
            }

            return int.TryParse(
                output.AsSpan(index, end - index),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var value)
                ? value
                : null;
        }

        return null;
    }

    public static int? ParseSDK(string output)
    {
        return ParseSdk(output);
    }

    public static int? ParseShellUid(string output)
    {
        const string marker = "uid=";
        var index = output.IndexOf(marker, StringComparison.Ordinal);
        if (index < 0)
        {
            return null;
        }

        var start = index + marker.Length;
        var end = start;
        while (end < output.Length && char.IsAsciiDigit(output[end]))
        {
            end++;
        }

        return end > start &&
               int.TryParse(
                   output.AsSpan(start, end - start),
                   NumberStyles.None,
                   CultureInfo.InvariantCulture,
                   out var value)
            ? value
            : null;
    }

    public static bool ShellHasModifyAudioRouting(string dump)
    {
        var lower = dump.ToLowerInvariant();
        foreach (var line in lower.Split('\n'))
        {
            if (!line.Contains(ModifyAudioRouting, StringComparison.Ordinal))
            {
                continue;
            }

            if (line.Contains("granted=true", StringComparison.Ordinal))
            {
                return true;
            }

            if (line.Contains("granted=false", StringComparison.Ordinal))
            {
                continue;
            }
        }

        var searchStart = 0;
        while (true)
        {
            var index = lower.IndexOf(
                ModifyAudioRouting,
                searchStart,
                StringComparison.Ordinal);
            if (index < 0)
            {
                break;
            }

            var start = index + ModifyAudioRouting.Length;
            var length = Math.Min(240, lower.Length - start);
            var window = lower.Substring(start, length);
            var next = window.IndexOf(PermissionPrefix, StringComparison.Ordinal);
            var beforeNext = next >= 0 ? window[..next] : window;
            if (beforeNext.Contains("granted=true", StringComparison.Ordinal))
            {
                return true;
            }

            searchStart = index + ModifyAudioRouting.Length;
        }

        return false;
    }

    public static bool HasRemoteSubmix(string dump)
    {
        var lower = dump.ToLowerInvariant();
        return lower.Contains("r_submix", StringComparison.Ordinal) ||
               lower.Contains("remote_submix", StringComparison.Ordinal) ||
               lower.Contains("remote submix", StringComparison.Ordinal) ||
               lower.Contains(
                   "audio_device_in_remote_submix",
                   StringComparison.Ordinal);
    }

    public static int? ParseTargetUid(string dump)
    {
        const string marker = "userid=";
        var lower = dump.ToLowerInvariant();
        var index = lower.IndexOf(marker, StringComparison.Ordinal);
        if (index < 0)
        {
            return null;
        }

        var start = index + marker.Length;
        while (start < lower.Length &&
               (lower[start] == ' ' || lower[start] == '\t'))
        {
            start++;
        }

        var end = start;
        while (end < lower.Length && char.IsAsciiDigit(lower[end]))
        {
            end++;
        }

        return end > start &&
               int.TryParse(
                   lower.AsSpan(start, end - start),
                   NumberStyles.None,
                   CultureInfo.InvariantCulture,
                   out var value)
            ? value
            : null;
    }

    public static bool TargetIsInstalled(string dump)
    {
        var lower = dump.ToLowerInvariant();
        if (lower.Contains("unable to find package", StringComparison.Ordinal) ||
            lower.Contains("unknown package", StringComparison.Ordinal) ||
            lower.Contains("package not found", StringComparison.Ordinal))
        {
            return false;
        }

        return lower.Contains("package [", StringComparison.Ordinal) ||
               lower.Contains("versionname=", StringComparison.Ordinal);
    }

    public static bool CanInject(VirtualMicCapabilities capabilities)
    {
        return capabilities.SdkInt >= 33 &&
               capabilities.ShellHasRouting &&
               capabilities.HasRemoteSubmix &&
               capabilities.TargetInstalled &&
               (capabilities.TargetUid ?? 0) > 0;
    }

    public static string? CapabilityFailureReason(
        VirtualMicCapabilities capabilities)
    {
        if (capabilities.SdkInt < 33)
        {
            return $"目标设备是 Android {capabilities.Release}（SDK {capabilities.SdkInt}）；AudioPolicy 注入需要 Android 13+";
        }

        if (!capabilities.ShellHasRouting)
        {
            return "adb shell 没有 MODIFY_AUDIO_ROUTING；该 ROM 可能裁剪了 com.android.shell 的权限";
        }

        if (!capabilities.HasRemoteSubmix)
        {
            return "设备没有 r_submix / remote submix 音频模块，AudioPolicy 无法建立虚拟输入";
        }

        if (!capabilities.TargetInstalled)
        {
            return "目标包未安装，或 dumpsys package 读不到它";
        }

        if ((capabilities.TargetUid ?? 0) <= 0)
        {
            return "读不到目标应用 UID";
        }

        return null;
    }
}
