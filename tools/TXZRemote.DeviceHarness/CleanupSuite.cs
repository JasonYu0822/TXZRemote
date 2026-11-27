using TXZRemote.Core.Devices;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Settings;
using TXZRemote.Core.VirtualMic;

namespace TXZRemote.DeviceHarness;

internal static class CleanupSuite
{
    public static async Task RunAsync(HarnessContext context)
    {
        if (!await context.EnsureAdbAsync())
        {
            return;
        }

        var report = context.Report;
        var inventory = await context.LoadDevicesAsync();
        if (inventory.Error is not null)
        {
            report.Fail("cleanup.devices", inventory.Error);
            return;
        }

        var scope = SelectScope(context, inventory.Devices);
        var settings = context.EnsureSettingsLoaded();
        var pending = BuildPendingRestore(settings.Value);
        var scopeKeys = scope
            .Select(AdbDeviceModel.StableKey)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var item in pending)
        {
            if (context.Options.Serial is not null &&
                !ScopeMatches(
                    item.Serial,
                    item.StableKey,
                    context.Options.Serial,
                    scopeKeys))
            {
                report.Warn(
                    $"cleanup.restore.out-of-scope.{item.Kind}.{item.Number}",
                    item.Detail);
                continue;
            }

            report.Fail(
                $"cleanup.restore.{item.Kind}.{item.Number}",
                item.Detail);
        }

        var forwardFindings = await InspectForwardsAsync(
            context,
            scope);
        var deviceFindings = new List<DeviceCleanupState>();
        foreach (var (device, index) in scope.Select(
                     (value, index) => (value, index)))
        {
            deviceFindings.Add(
                await InspectDeviceAsync(
                    context,
                    device,
                    index + 1,
                    settings.Value));
        }

        ReportForwardFindings(context, forwardFindings);
        ReportDeviceFindings(context, deviceFindings);

        var actionable =
            forwardFindings.Any(finding => finding.Port is not null) ||
            deviceFindings.Any(
                finding =>
                    finding.Files.Count > 0 ||
                    finding.Processes.Count > 0 ||
                    finding.PidFilePids.Count > 0 ||
                    finding.MixFinding is not null);
        if (context.Options.Execute)
        {
            if (scope.Count == 0)
            {
                report.Warn(
                    "cleanup.execute",
                    "没有在线目标设备；未执行设备端清理动作");
                return;
            }

            if (!actionable)
            {
                report.Pass(
                    "cleanup.execute",
                    "没有需要清理的设备端残留");
                return;
            }

            report.Warn(
                "cleanup.plan",
                $"forwards={forwardFindings.Count(finding => finding.Port is not null)} " +
                $"devices={deviceFindings.Count} " +
                $"files={deviceFindings.Sum(item => item.Files.Count)} " +
                $"processes={deviceFindings.Sum(item => item.KillPids.Count)} " +
                $"mix={deviceFindings.Count(item => item.MixFinding is not null)}");
            await ExecuteCleanupAsync(
                context,
                forwardFindings,
                deviceFindings);
            if (forwardFindings.Any(finding => finding.Port is not null) ||
                deviceFindings.Any(
                    finding =>
                        finding.Files.Count > 0 ||
                        finding.Processes.Count > 0 ||
                        finding.PidFilePids.Count > 0))
            {
                await Task.Delay(400, context.CancellationToken);
            }

            await VerifyForwardsAsync(context);
            foreach (var finding in deviceFindings)
            {
                await VerifyDeviceAsync(
                    context,
                    finding,
                    settings.Value);
            }
        }
    }

    private static IReadOnlyList<AdbDevice> SelectScope(
        HarnessContext context,
        IReadOnlyList<AdbDevice> all)
    {
        var report = context.Report;
        if (context.Options.Serial is not null)
        {
            var requested = all.FirstOrDefault(
                device => string.Equals(
                    device.Serial,
                    context.Options.Serial,
                    StringComparison.Ordinal));
            if (requested is null ||
                !AdbDeviceModel.IsOnline(requested))
            {
                report.Fail(
                    "cleanup.devices",
                    $"指定设备不存在或不在线: {context.Options.Serial}");
                report.ForceExitCode(2);
                return [];
            }

            report.Pass(
                "cleanup.devices",
                $"serial={requested.Serial} " +
                $"stableKey={AdbDeviceModel.StableKey(requested)}");
            return [requested];
        }

        var online = all
            .Where(AdbDeviceModel.IsOnline)
            .ToArray();
        if (online.Length == 0)
        {
            report.Fail(
                "cleanup.devices",
                "没有在线设备；无法检查或清理设备端残留");
            report.ForceExitCode(2);
            return [];
        }

        report.Pass(
            "cleanup.devices",
            $"online={online.Length} " +
            $"serials={string.Join(",", online.Select(device => device.Serial))}");
        return online;
    }

    private static IReadOnlyList<PendingRestore> BuildPendingRestore(
        PersistedSettings settings)
    {
        var pending = new List<PendingRestore>();
        var micMuteStates = settings.MicMuteStates ??
            new Dictionary<string, StoredMicMuteState>();
        var mockLocationStates = settings.MockLocationStates ??
            new Dictionary<string, StoredMockLocationState>();
        foreach (var (entry, index) in micMuteStates.Select(
                     (value, index) => (value, index)))
        {
            pending.Add(new PendingRestore(
                "mic-mute",
                index + 1,
                $"stableKey={entry.Key} mode={entry.Value.Mode} " +
                $"package={entry.Value.PackageName ?? ""} " +
                $"serial={entry.Value.Serial ?? ""} " +
                $"updated={entry.Value.UpdatedAt:O}",
                entry.Value.Serial,
                entry.Key));
        }

        foreach (var (entry, index) in mockLocationStates.Select(
                     (value, index) => (value, index)))
        {
            pending.Add(new PendingRestore(
                "mock-location",
                index + 1,
                $"stableKey={entry.Key} provider={entry.Value.Provider} " +
                $"providerRemoved={entry.Value.ProviderRemoved} " +
                $"serial={entry.Value.Serial ?? ""} " +
                $"place={entry.Value.Place.Name} " +
                $"updated={entry.Value.UpdatedAt:O}",
                entry.Value.Serial,
                entry.Key));
        }

        if (!string.IsNullOrWhiteSpace(
                settings.VirtualMicMicIsolationPendingSerial))
        {
            pending.Add(new PendingRestore(
                "mic-isolation",
                1,
                $"serial={settings.VirtualMicMicIsolationPendingSerial} " +
                "sensor_privacy microphone 尚未恢复",
                settings.VirtualMicMicIsolationPendingSerial,
                StableKey: null));
        }

        return pending;
    }

    private static bool ScopeMatches(
        string? serial,
        string? stableKey,
        string requestedSerial,
        IReadOnlySet<string> scopeKeys)
    {
        return string.Equals(
                serial,
                requestedSerial,
                StringComparison.Ordinal) ||
            (stableKey is not null && scopeKeys.Contains(stableKey));
    }

    private static async Task<List<ForwardFinding>> InspectForwardsAsync(
        HarnessContext context,
        IReadOnlyList<AdbDevice> scope)
    {
        var report = context.Report;
        var probe = await context.ProbeAsync(
            ["forward", "--list"],
            context.Options.Timeout);
        if (!probe.Ok || probe.Result is null)
        {
            report.Fail(
                "cleanup.forward",
                probe.Error ?? "adb forward --list 失败");
            return [];
        }

        var scopeSerials = scope
            .Select(device => device.Serial)
            .ToHashSet(StringComparer.Ordinal);
        var findings = new List<ForwardFinding>();
        foreach (var forward in DeviceProbe.ParseForwards(
                     probe.Result.StdoutText))
        {
            var kind = DeviceProbe.IsVirtualMicForward(forward)
                ? RemoteProcessKind.VirtualMic
                : DeviceProbe.IsScrcpyForward(forward)
                    ? RemoteProcessKind.Scrcpy
                    : RemoteProcessKind.Unknown;
            if (kind == RemoteProcessKind.Unknown)
            {
                continue;
            }

            if (context.Options.Serial is not null &&
                !string.Equals(
                    forward.Serial,
                    context.Options.Serial,
                    StringComparison.Ordinal))
            {
                report.Warn(
                    "cleanup.forward.out-of-scope",
                    $"{forward.Serial} {forward.Local} -> {forward.Remote}");
                continue;
            }

            if (!DeviceProbe.TryParseTcpPort(forward.Local, out var port))
            {
                report.Fail(
                    "cleanup.forward.invalid",
                    $"{forward.Raw} | local 不是有效 tcp 端口");
                continue;
            }

            findings.Add(new ForwardFinding(
                forward,
                port,
                InScope: scopeSerials.Contains(forward.Serial)));
        }

        if (findings.Count == 0)
        {
            report.Pass(
                "cleanup.forward",
                "no txz_vmic / scrcpy forward");
        }

        return findings;
    }

    private static async Task<DeviceCleanupState> InspectDeviceAsync(
        HarnessContext context,
        AdbDevice device,
        int index,
        PersistedSettings settings)
    {
        var report = context.Report;
        var files = new List<string>();
        var processes = new List<RemoteProcess>();
        var pidFilePids = new List<int>();
        string? mixFinding = null;

        var listing = await context.ProbeAsync(
            [
                "-s",
                device.Serial,
                "shell",
                "ls",
                "-1",
                "/data/local/tmp"
            ],
            context.Options.Timeout);
        if (!listing.Ok || listing.Result is null)
        {
            report.Fail(
                $"cleanup.temp.{index}",
                listing.Error ?? "无法读取 /data/local/tmp");
        }
        else
        {
            files.AddRange(
                DeviceProbe.ParseArtifactNames(listing.Result.StdoutText));
            if (files.Count == 0)
            {
                report.Pass(
                    $"cleanup.temp.{index}",
                    "no txz-vmic-* / txz-scrcpy-*");
            }

            foreach (var file in files.Where(
                         name => name.EndsWith(
                             ".pid",
                             StringComparison.Ordinal)))
            {
                var pidProbe = await context.ProbeAsync(
                    [
                        "-s",
                        device.Serial,
                        "shell",
                        "cat",
                        $"/data/local/tmp/{file}"
                    ],
                    context.Options.Timeout);
                if (!pidProbe.Ok || pidProbe.Result is null)
                {
                    if (pidProbe.Threw)
                    {
                        report.Fail(
                            $"cleanup.pidfile.{index}",
                            $"{file} | " +
                            (pidProbe.Error ?? "读取 pid 超时或异常"));
                    }
                    else
                    {
                        report.Warn(
                            $"cleanup.pidfile.{index}",
                            $"{file} | " +
                            (pidProbe.Error ?? "无法读取 pid"));
                    }

                    continue;
                }

                var pidText = DeviceProbe.TryParsePidText(
                    pidProbe.Result.StdoutText);
                if (pidText is null)
                {
                    report.Warn(
                        $"cleanup.pidfile.{index}",
                        $"{file} | 非有效 pid: " +
                        HarnessText.OneLine(pidProbe.Result.StdoutText));
                }
                else
                {
                    pidFilePids.Add(int.Parse(
                        pidText,
                        System.Globalization.CultureInfo.InvariantCulture));
                }
            }
        }

        var processProbe = await context.ProbeProcessesAsync(device.Serial);
        if (processProbe.Error is not null)
        {
            report.Fail(
                $"cleanup.process.{index}",
                processProbe.Error);
        }
        else
        {
            processes.AddRange(processProbe.Processes);
            if (processes.Count == 0)
            {
                report.Pass(
                    $"cleanup.process.{index}",
                    "no txz_vmic / scrcpy process");
            }
        }

        var mix = await InspectMixAsync(
            context,
            device,
            settings);
        if (mix.Error is not null)
        {
            report.Fail(
                $"cleanup.mix.{index}",
                mix.Error);
        }
        else
        {
            mixFinding = mix.Finding;
            if (mixFinding is null)
            {
                report.Pass(
                    $"cleanup.mix.{index}",
                    mix.Note ?? "no injection mix residue");
            }
        }

        return new DeviceCleanupState(
            device,
            index,
            files,
            processes,
            pidFilePids,
            mixFinding);
    }

    private static async Task<MixInspection> InspectMixAsync(
        HarnessContext context,
        AdbDevice device,
        PersistedSettings settings)
    {
        var policy = await context.ProbeAsync(
            [
                "-s",
                device.Serial,
                "shell",
                "dumpsys",
                "media.audio_policy"
            ],
            context.Options.Timeout);
        if (!policy.Ok || policy.Result is null)
        {
            return new MixInspection(
                Error: policy.Error ?? "dumpsys media.audio_policy 失败",
                Finding: null,
                Note: null);
        }

        var dump = policy.Result.StdoutText;
        var marker = DeviceProbe.FindInjectionMixMarker(dump);
        var packageName =
            (settings.VirtualMicTargetPackage ?? "").Trim();
        int? targetUid = null;
        string? uidNote = null;
        if (packageName.Length > 0)
        {
            var package = await context.ProbeAsync(
                [
                    "-s",
                    device.Serial,
                    "shell",
                    "dumpsys",
                    "package",
                    packageName
                ],
                context.Options.Timeout);
            if (package.Ok && package.Result is not null)
            {
                targetUid =
                    VirtualMicCapabilityParser.ParseTargetUid(
                        package.Result.StdoutText);
            }
            else if (package.Threw)
            {
                return new MixInspection(
                    Error: package.Error ??
                        "target uid 查询超时或异常",
                    Finding: null,
                    Note: null);
            }
            else
            {
                uidNote = "target uid 查询未通过";
            }
        }

        string? submixFinding = null;
        if (targetUid is > 0)
        {
            var records = VirtualMicRoutingParser.ParseRecords(
                dump,
                targetUid.Value);
            var submix = records
                .Where(VirtualMicRoutingParser.IsRemoteSubmix)
                .ToArray();
            if (submix.Length > 0)
            {
                submixFinding =
                    $"targetUid={targetUid} remoteSubmixRecords=" +
                    string.Join(
                        ",",
                        submix.Select(
                            record =>
                                $"{record.Session}:{record.Device}:{record.State}"));
            }
        }
        else
        {
            uidNote ??= "target uid unavailable";
        }

        var finding = marker is not null
            ? $"injection mix marker: {marker}" +
              (submixFinding is null ? "" : $" | {submixFinding}")
            : submixFinding;
        return new MixInspection(
            Error: null,
            Finding: finding,
            Note: finding is null
                ? $"no MIX_ROLE_INJECTOR marker" +
                  (uidNote is null ? "" : $" / {uidNote}")
                : null);
    }

    private static void ReportForwardFindings(
        HarnessContext context,
        IReadOnlyList<ForwardFinding> findings)
    {
        foreach (var (finding, index) in findings.Select(
                     (value, index) => (value, index)))
        {
            var detail =
                $"serial={finding.Forward.Serial} " +
                $"local={finding.Forward.Local} " +
                $"remote={finding.Forward.Remote}";
            if (context.Options.Execute)
            {
                context.Report.Warn(
                    $"cleanup.forward.{index + 1}",
                    detail);
            }
            else
            {
                context.Report.Fail(
                    $"cleanup.forward.{index + 1}",
                    detail);
            }
        }
    }

    private static void ReportDeviceFindings(
        HarnessContext context,
        IReadOnlyList<DeviceCleanupState> findings)
    {
        foreach (var device in findings)
        {
            foreach (var (file, index) in device.Files.Select(
                         (value, index) => (value, index)))
            {
                ReportFinding(
                    context,
                    $"cleanup.temp.{device.Index}.{index + 1}",
                    $"serial={device.Device.Serial} " +
                    $"path=/data/local/tmp/{file}");
            }

            foreach (var (process, index) in device.Processes.Select(
                         (value, index) => (value, index)))
            {
                var kind = process.Kind == RemoteProcessKind.VirtualMic
                    ? "vmic"
                    : "scrcpy";
                ReportFinding(
                    context,
                    $"cleanup.process.{device.Index}.{index + 1}",
                    $"serial={device.Device.Serial} pid={process.Pid} " +
                    $"kind={kind} command={process.Command}");
            }

            if (device.MixFinding is not null)
            {
                ReportFinding(
                    context,
                    $"cleanup.mix.{device.Index}.1",
                    $"serial={device.Device.Serial} " +
                    device.MixFinding);
            }
        }
    }

    private static void ReportFinding(
        HarnessContext context,
        string name,
        string detail)
    {
        if (context.Options.Execute)
        {
            context.Report.Warn(name, detail);
        }
        else
        {
            context.Report.Fail(name, detail);
        }
    }

    private static async Task ExecuteCleanupAsync(
        HarnessContext context,
        IReadOnlyList<ForwardFinding> forwards,
        IReadOnlyList<DeviceCleanupState> devices)
    {
        var report = context.Report;
        foreach (var device in devices)
        {
            var pids = device.Processes
                .Select(process => process.Pid)
                .Concat(device.PidFilePids)
                .Where(pid => pid > 1)
                .Distinct()
                .ToArray();
            foreach (var (pid, index) in pids.Select(
                         (value, index) => (value, index)))
            {
                await RunActionAsync(
                    context,
                    $"cleanup.exec.kill.{device.Index}.{index + 1}",
                    [
                        "-s",
                        device.Device.Serial,
                        "shell",
                        "kill",
                        "-9",
                        pid.ToString(
                            System.Globalization.CultureInfo.InvariantCulture)
                    ]);
            }
        }

        foreach (var (finding, index) in forwards.Select(
                     (value, index) => (value, index)))
        {
            if (finding.Port is null)
            {
                continue;
            }

            var args = finding.InScope
                ? new[]
                {
                    "-s",
                    finding.Forward.Serial,
                    "forward",
                    "--remove",
                    $"tcp:{finding.Port}"
                }
                : new[]
                {
                    "forward",
                    "--remove",
                    $"tcp:{finding.Port}"
                };
            await RunActionAsync(
                context,
                $"cleanup.exec.forward.{index + 1}",
                args);
        }

        foreach (var device in devices)
        {
            foreach (var (file, index) in device.Files.Select(
                         (value, index) => (value, index)))
            {
                await RunActionAsync(
                    context,
                    $"cleanup.exec.rm.{device.Index}.{index + 1}",
                    [
                        "-s",
                        device.Device.Serial,
                        "shell",
                        "rm",
                        "-f",
                        $"/data/local/tmp/{file}"
                    ]);
            }
        }
    }

    private static async Task RunActionAsync(
        HarnessContext context,
        string checkName,
        IReadOnlyList<string> args)
    {
        var probe = await context.ProbeAsync(
            args,
            context.CleanupTimeout);
        if (probe.Ok)
        {
            context.Report.Pass(
                checkName,
                context.Adb.Display(args));
            return;
        }

        if (probe.Threw)
        {
            context.Report.Fail(
                checkName,
                probe.Error ?? "清理命令异常");
            return;
        }

        context.Report.Warn(
            checkName,
            $"{probe.Error ?? "清理命令非零退出"}；以后续只读校验为准");
    }

    private static async Task VerifyForwardsAsync(
        HarnessContext context)
    {
        var report = context.Report;
        var probe = await context.ProbeAsync(
            ["forward", "--list"],
            context.Options.Timeout);
        if (!probe.Ok || probe.Result is null)
        {
            report.Fail(
                "cleanup.verify.forward",
                probe.Error ?? "adb forward --list 失败");
            return;
        }

        var remaining = DeviceProbe.ParseForwards(
                probe.Result.StdoutText)
            .Where(forward =>
                DeviceProbe.IsVirtualMicForward(forward) ||
                DeviceProbe.IsScrcpyForward(forward))
            .Where(forward =>
                context.Options.Serial is null ||
                string.Equals(
                    forward.Serial,
                    context.Options.Serial,
                    StringComparison.Ordinal))
            .ToArray();
        if (remaining.Length == 0)
        {
            report.Pass(
                "cleanup.verify.forward",
                "txz_vmic / scrcpy forwards=0");
        }
        else
        {
            foreach (var (forward, index) in remaining.Select(
                         (value, index) => (value, index)))
            {
                report.Fail(
                    $"cleanup.verify.forward.{index + 1}",
                    $"{forward.Serial} {forward.Local} -> {forward.Remote}");
            }
        }
    }

    private static async Task VerifyDeviceAsync(
        HarnessContext context,
        DeviceCleanupState finding,
        PersistedSettings settings)
    {
        var report = context.Report;
        var listing = await context.ProbeAsync(
            [
                "-s",
                finding.Device.Serial,
                "shell",
                "ls",
                "-1",
                "/data/local/tmp"
            ],
            context.Options.Timeout);
        if (!listing.Ok || listing.Result is null)
        {
            report.Fail(
                $"cleanup.verify.temp.{finding.Index}",
                listing.Error ?? "无法读取 /data/local/tmp");
        }
        else
        {
            var remaining = DeviceProbe.ParseArtifactNames(
                listing.Result.StdoutText);
            if (remaining.Count == 0)
            {
                report.Pass(
                    $"cleanup.verify.temp.{finding.Index}",
                    "no txz-vmic-* / txz-scrcpy-*");
            }
            else
            {
                report.Fail(
                    $"cleanup.verify.temp.{finding.Index}",
                    string.Join(", ", remaining));
            }
        }

        var processProbe = await context.ProbeProcessesAsync(
            finding.Device.Serial);
        if (processProbe.Error is not null)
        {
            report.Fail(
                $"cleanup.verify.process.{finding.Index}",
                processProbe.Error);
        }
        else if (processProbe.Processes.Count == 0)
        {
            report.Pass(
                $"cleanup.verify.process.{finding.Index}",
                "no txz_vmic / scrcpy process");
        }
        else
        {
            report.Fail(
                $"cleanup.verify.process.{finding.Index}",
                string.Join(
                    "; ",
                    processProbe.Processes.Select(
                        process => $"pid={process.Pid} {process.Command}")));
        }

        var mix = await InspectMixAsync(
            context,
            finding.Device,
            settings);
        if (mix.Error is not null)
        {
            report.Fail(
                $"cleanup.verify.mix.{finding.Index}",
                mix.Error);
        }
        else if (mix.Finding is not null)
        {
            report.Fail(
                $"cleanup.verify.mix.{finding.Index}",
                mix.Finding);
        }
        else
        {
            report.Pass(
                $"cleanup.verify.mix.{finding.Index}",
                mix.Note ?? "no injection mix residue");
        }
    }

    private sealed record PendingRestore(
        string Kind,
        int Number,
        string Detail,
        string? Serial,
        string? StableKey);

    private sealed record ForwardFinding(
        PortForward Forward,
        int? Port,
        bool InScope);

    private sealed record MixInspection(
        string? Error,
        string? Finding,
        string? Note);

    private sealed record DeviceCleanupState(
        AdbDevice Device,
        int Index,
        IReadOnlyList<string> Files,
        IReadOnlyList<RemoteProcess> Processes,
        IReadOnlyList<int> PidFilePids,
        string? MixFinding)
    {
        public IReadOnlyList<int> KillPids =>
            Processes
                .Select(process => process.Pid)
                .Concat(PidFilePids)
                .Where(pid => pid > 1)
                .Distinct()
                .ToArray();
    }
}
