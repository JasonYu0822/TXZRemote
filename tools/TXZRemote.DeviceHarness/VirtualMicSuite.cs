using TXZRemote.Core.Domain;
using TXZRemote.Core.VirtualMic;

namespace TXZRemote.DeviceHarness;

internal static class VirtualMicSuite
{
    public static async Task RunAsync(HarnessContext context)
    {
        if (!await context.EnsureAdbAsync())
        {
            return;
        }

        var device = await context.SelectTargetAsync();
        if (device is null)
        {
            return;
        }

        var report = context.Report;
        var settings = context.EnsureSettingsLoaded();
        var targetPackage =
            (settings.Value.VirtualMicTargetPackage ?? "").Trim();
        if (targetPackage.Length == 0)
        {
            targetPackage = "com.txzing.voiceassistant";
            report.Warn(
                "vmic.target.package",
                "设置中的目标包名为空，使用默认 com.txzing.voiceassistant");
        }
        else
        {
            report.Pass("vmic.target.package", targetPackage);
        }

        ResourceChecks.Add(
            report,
            "vmic.resource",
            context.CheckResource("txz-vmic.jar"));

        var commands = VirtualMicCommandBuilder.CapabilityCommands(
            device.Serial,
            targetPackage);
        var sdkProbe = await context.ProbeAsync(
            commands.Sdk,
            context.Options.Timeout);
        var releaseProbe = await context.ProbeAsync(
            commands.Release,
            context.Options.Timeout);
        var shellProbe = await context.ProbeAsync(
            commands.ShellPackage,
            context.Options.Timeout);
        var policyProbe = await context.ProbeAsync(
            commands.AudioPolicy,
            context.Options.Timeout);
        var packageProbe = await context.ProbeAsync(
            commands.TargetPackage,
            context.Options.Timeout);
        var idProbe = await context.ProbeAsync(
            commands.Id,
            context.Options.Timeout);
        var permissionProbe = await context.ProbeAsync(
            commands.PermissionCheck,
            context.Options.Timeout);

        var sdk = ReadSdk(report, sdkProbe);
        var release = ReadRelease(report, releaseProbe);
        var shellText = ReadRequired(
            report,
            "vmic.shell.package",
            shellProbe);
        var policyText = ReadRequired(
            report,
            "vmic.audio.policy",
            policyProbe);
        var packageText = ReadRequired(
            report,
            "vmic.target.package.dump",
            packageProbe);
        var idText = ReadRequired(
            report,
            "vmic.shell.identity",
            idProbe);

        var permissionFallback =
            permissionProbe.Ok &&
            permissionProbe.Result is not null &&
            permissionProbe.Result.Combined.Contains(
                "granted",
                StringComparison.OrdinalIgnoreCase);
        if (permissionProbe.Threw)
        {
            report.Fail(
                "vmic.permission.query",
                permissionProbe.Error ?? "权限查询超时或异常");
        }

        var hasRouting =
            VirtualMicCapabilityParser.ShellHasModifyAudioRouting(
                shellText) ||
            permissionFallback;
        if (hasRouting)
        {
            report.Pass(
                "vmic.permission.routing",
                "MODIFY_AUDIO_ROUTING granted");
        }
        else
        {
            report.Fail(
                "vmic.permission.routing",
                "adb shell 没有 MODIFY_AUDIO_ROUTING；检查 com.android.shell 权限");
        }

        var hasSubmix =
            VirtualMicCapabilityParser.HasRemoteSubmix(policyText);
        if (hasSubmix)
        {
            report.Pass(
                "vmic.submix",
                "audio policy 包含 r_submix / REMOTE_SUBMIX");
        }
        else
        {
            report.Fail(
                "vmic.submix",
                "audio policy 未发现 r_submix / remote_submix");
        }

        var targetInstalled =
            VirtualMicCapabilityParser.TargetIsInstalled(packageText);
        var targetUid =
            VirtualMicCapabilityParser.ParseTargetUid(packageText);
        if (!targetInstalled)
        {
            report.Fail(
                "vmic.target.installed",
                $"{targetPackage} 未安装或 dumpsys package 无结果");
        }
        else if (targetUid is null or <= 0)
        {
            report.Fail(
                "vmic.target.uid",
                $"无法读取 {targetPackage} 的 userId");
        }
        else
        {
            report.Pass(
                "vmic.target.uid",
                $"package={targetPackage} uid={targetUid}");
        }

        var shellUid = VirtualMicCapabilityParser.ParseShellUid(idText);
        if (shellUid is null)
        {
            report.Fail(
                "vmic.shell.uid",
                "无法解析 id 输出中的 uid");
        }
        else if (shellUid == 2000)
        {
            report.Pass("vmic.shell.uid", "uid=2000 com.android.shell");
        }
        else if (shellUid == 0)
        {
            report.Warn(
                "vmic.shell.uid",
                "uid=0 root；当前实现不要求 root，真机路径优先使用 uid 2000");
        }
        else
        {
            report.Warn(
                "vmic.shell.uid",
                $"uid={shellUid}；预期 com.android.shell uid=2000");
        }

        var capabilities = new VirtualMicCapabilities(
            sdk ?? 0,
            release,
            hasRouting,
            hasSubmix,
            targetInstalled,
            targetUid,
            shellUid);
        if (VirtualMicCapabilityParser.CanInject(capabilities))
        {
            report.Pass(
                "vmic.capability",
                $"SDK={capabilities.SdkInt} routing=true submix=true " +
                $"targetUid={capabilities.TargetUid}");
        }
        else
        {
            report.Fail(
                "vmic.capability",
                VirtualMicCapabilityParser.CapabilityFailureReason(
                    capabilities) ?? "能力检测未通过");
        }

        if (targetUid is not null &&
            policyText.Length > 0)
        {
            var records = VirtualMicRoutingParser.ParseRecords(
                policyText,
                targetUid.Value);
            var state = VirtualMicRoutingParser.StateFromRecords(records);
            report.Pass(
                "vmic.routing",
                $"{VirtualMicRoutingParser.RoutingText(state)} " +
                $"records={records.Count}");
        }
        else
        {
            report.Warn(
                "vmic.routing",
                "缺少目标 UID 或 audio policy，无法检查当前录音来源");
        }

        if (!string.IsNullOrWhiteSpace(
                settings.Value.VirtualMicMicIsolationPendingSerial))
        {
            report.Warn(
                "vmic.mic-isolation",
                "存在待恢复的物理麦克风隔离 " +
                settings.Value.VirtualMicMicIsolationPendingSerial);
        }
        else
        {
            report.Pass(
                "vmic.mic-isolation",
                "无待恢复的 sensor_privacy 记录");
        }
    }

    private static int? ReadSdk(
        HarnessReport report,
        AdbProbe probe)
    {
        if (!probe.Ok || probe.Result is null)
        {
            report.Fail("vmic.sdk", probe.Error ?? "读取 SDK 失败");
            return null;
        }

        var value = VirtualMicCapabilityParser.ParseSDK(
            probe.Result.StdoutText);
        if (value is null)
        {
            report.Fail(
                "vmic.sdk",
                $"无法解析 SDK: {HarnessText.OneLine(probe.Result.Combined)}");
            return null;
        }

        report.Pass("vmic.sdk", $"SDK={value}");
        return value;
    }

    private static string ReadRelease(
        HarnessReport report,
        AdbProbe probe)
    {
        if (!probe.Ok || probe.Result is null)
        {
            report.Fail(
                "vmic.release",
                probe.Error ?? "读取 Android release 失败");
            return "未知";
        }

        var value = probe.Result.StdoutText.Trim();
        if (value.Length == 0)
        {
            report.Fail("vmic.release", "Android release 为空");
            return "未知";
        }

        report.Pass("vmic.release", $"Android={value}");
        return value;
    }

    private static string ReadRequired(
        HarnessReport report,
        string checkName,
        AdbProbe probe)
    {
        if (!probe.Ok || probe.Result is null)
        {
            report.Fail(checkName, probe.Error ?? "命令失败");
            return "";
        }

        report.Pass(
            checkName,
            $"bytes={probe.Result.Stdout.Length}");
        return probe.Result.StdoutText;
    }
}
