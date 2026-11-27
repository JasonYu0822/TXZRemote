using TXZRemote.Core.Abstractions;
using TXZRemote.Core.Commands;
using TXZRemote.Core.Devices;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Location;
using PersistedMockLocationState = TXZRemote.Core.Settings.StoredMockLocationState;

namespace TXZRemote.Infrastructure.DeviceActions;

public sealed record MockLocationSnapshot(
    bool Active,
    bool CleanupPending,
    string? StatusNote,
    string? Error,
    MockLocationPlace? AppliedPlace,
    MockLocationProvider? AppliedProvider,
    double? AppliedAccuracy,
    string? AppliedSerial,
    string? AppliedStableKey,
    MockLocationPlace? LastPlace,
    string StatusText);

public sealed class MockLocationService
{
    private readonly IMockLocationHost host;
    private readonly MockLocationServiceOptions options;
    private readonly Dictionary<string, PersistedMockLocationState> states;

    private bool active;
    private bool cleanupPending;
    private string? statusNote;
    private string? error;
    private MockLocationPlace? appliedPlace;
    private MockLocationProvider? appliedProvider;
    private double? appliedAccuracy;
    private string? appliedSerial;
    private string? appliedStableKey;
    private string? restoredStableKey;
    private MockLocationPlace? lastPlace;

    public MockLocationService(
        IMockLocationHost host,
        MockLocationServiceOptions? options = null)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.options = options ?? new MockLocationServiceOptions();
        states = new Dictionary<string, PersistedMockLocationState>(StringComparer.Ordinal);
        foreach (var pair in this.options.InitialStates)
        {
            states[pair.Key] = pair.Value;
        }

        lastPlace = this.options.InitialLastPlace;
    }

    public bool Active => active;
    public bool CleanupPending => cleanupPending;
    public string? Error => error;

    public string? ProtectedStableKey =>
        MockLocationModel.ProtectedStableKey(new MockLocationProtectedStableKeyInput(
            active,
            cleanupPending,
            host.SelectedStableKey,
            appliedStableKey,
            states.Keys));

    public bool BlocksTargetSwitch(AdbDevice device)
    {
        return MockLocationModel.BlocksTargetSwitch(new MockLocationTargetSwitchInput(
            active,
            cleanupPending,
            ProtectedStableKey,
            host.TargetSerial,
            device.Serial,
            AdbDeviceModel.StableKey(device)));
    }

    public string? TargetSwitchBlockingReason(AdbDevice device)
    {
        if (!BlocksTargetSwitch(device))
        {
            return null;
        }

        if (cleanupPending)
        {
            return "定位设置尚未恢复，请在位置模拟中重试恢复。";
        }

        return ProtectedStableKey is not null
            ? "有虚拟定位记录尚未清理，请重新连接原设备并先停止虚拟定位。"
            : "请先在位置模拟中停止定位，再切换设备。";
    }

    public void ClearError()
    {
        error = null;
        host.Changed();
    }

    public void Adopt(
        MockLocationPlace place,
        MockLocationProvider provider,
        double accuracy)
    {
        if (!MockLocationModel.IsValidCoordinate(place.Coordinate))
        {
            return;
        }

        lastPlace = place;
        Persist();
        host.Changed();
    }

    public void RestoreForTarget()
    {
        var device = host.TargetDevice;
        if (device is null)
        {
            if (active ||
                cleanupPending ||
                appliedPlace is not null ||
                appliedProvider is not null ||
                restoredStableKey is not null)
            {
                ClearApplied(null);
            }

            statusNote = null;
            host.Changed();
            return;
        }

        var key = AdbDeviceModel.StableKey(device);
        states.TryGetValue(key, out var stored);
        if (stored is null)
        {
            if (string.Equals(restoredStableKey, key, StringComparison.Ordinal) &&
                !active &&
                !cleanupPending)
            {
                return;
            }

            ClearApplied(null);
            restoredStableKey = key;
            statusNote = null;
            host.Changed();
            return;
        }

        var providerRemoved = stored.ProviderRemoved is true;
        if (string.Equals(restoredStableKey, key, StringComparison.Ordinal) &&
            string.Equals(appliedSerial, device.Serial, StringComparison.Ordinal) &&
            active != providerRemoved &&
            cleanupPending == providerRemoved)
        {
            return;
        }

        restoredStableKey = key;
        active = !providerRemoved;
        cleanupPending = providerRemoved;
        appliedPlace = stored.Place;
        appliedProvider = stored.Provider;
        appliedAccuracy = stored.Accuracy;
        appliedSerial = device.Serial;
        appliedStableKey = key;
        statusNote = providerRemoved
            ? "模拟定位已移除，系统设置尚未恢复。请重试恢复。"
            : "已恢复本机定位记录，可更新位置或停止。";
        if (!string.Equals(stored.Serial, device.Serial, StringComparison.Ordinal))
        {
            states[key] = stored with { Serial = device.Serial };
            Persist();
        }

        host.Changed();
    }

    public async Task ApplyAsync(
        MockLocationPlace place,
        MockLocationProvider provider,
        double accuracy,
        CancellationToken cancellationToken = default)
    {
        if (cleanupPending)
        {
            SetError("请先重试恢复上次会话的系统设置");
            return;
        }

        var reason = DeviceReason();
        if (reason.Length > 0)
        {
            SetError(reason);
            host.Log(LogLevel.Warning, "无法开启虚拟定位", reason);
            return;
        }

        if (!MockLocationModel.IsValidCoordinate(place.Coordinate))
        {
            SetError("目的地坐标无效");
            return;
        }

        if (!MockLocationModel.IsValidAccuracy(accuracy))
        {
            SetError("精度应在 1–1000 米之间");
            return;
        }

        var serial = host.TargetSerial;
        var device = host.TargetDevice;
        if (string.IsNullOrEmpty(serial) || device is null || !host.AcquireBusy())
        {
            return;
        }

        error = null;
        statusNote = "正在写入 Android test provider…";
        host.Changed();
        var commands = new List<string>();
        var originalLocationEnabled = (bool?)null;
        var originalMockAppOps = (string?)null;
        var changedLocationEnabled = false;
        var changedMockAppOps = false;
        var providerMutationStarted = false;

        try
        {
            var versionArgs = new[] { "-s", serial, "shell", "getprop", "ro.build.version.sdk" };
            commands.Add(host.Adb.Display(versionArgs));
            var versionOutput = await SafeRunAsync(
                versionArgs,
                TimeSpan.FromSeconds(5),
                cancellationToken).ConfigureAwait(false);
            if (versionOutput is { IsSuccess: true } &&
                !AdbCommandBuilder.AdbOutputIndicatesFailure(versionOutput.Combined))
            {
                var sdk = versionOutput.StdoutText.Trim();
                if (!MockLocationModel.AndroidVersionSupportsTestProvider(sdk))
                {
                    throw new InvalidOperationException(
                        $"当前设备 Android {sdk} 不支持 test provider；需要 Android 12 及以上");
                }
            }

            var enabledQuery = MockLocationModel.IsLocationEnabledArgs(serial);
            commands.Add(host.Adb.Display(enabledQuery));
            var enabledOutput = await SafeRunAsync(
                enabledQuery,
                TimeSpan.FromSeconds(15),
                cancellationToken).ConfigureAwait(false);
            if (enabledOutput is { IsSuccess: true } &&
                !AdbCommandBuilder.AdbOutputIndicatesFailure(enabledOutput.Combined))
            {
                originalLocationEnabled = MockLocationModel.ParseLocationEnabled(
                    enabledOutput.StdoutText.Length > 0
                        ? enabledOutput.StdoutText
                        : enabledOutput.Combined);
            }

            if (originalLocationEnabled != true)
            {
                var args = MockLocationModel.SetLocationEnabledArgs(serial, true);
                commands.Add(host.Adb.Display(args));
                await RunCommandAsync(args, "开启定位总开关", cancellationToken)
                    .ConfigureAwait(false);
                changedLocationEnabled = true;
            }

            var appOpsQuery = MockLocationModel.AppOpsGetArgs(serial);
            commands.Add(host.Adb.Display(appOpsQuery));
            var appOpsOutput = await SafeRunAsync(
                appOpsQuery,
                TimeSpan.FromSeconds(15),
                cancellationToken).ConfigureAwait(false);
            if (appOpsOutput is { IsSuccess: true } &&
                !AdbCommandBuilder.AdbOutputIndicatesFailure(appOpsOutput.Combined))
            {
                originalMockAppOps = MockLocationModel.ParseMockLocationAppOpsMode(
                    appOpsOutput.StdoutText.Length > 0
                        ? appOpsOutput.StdoutText
                        : appOpsOutput.Combined);
            }

            var appOpsSet = MockLocationModel.AppOpsSetArgs(serial, "allow");
            commands.Add(host.Adb.Display(appOpsSet));
            await RunCommandAsync(appOpsSet, "允许 shell 模拟位置", cancellationToken)
                .ConfigureAwait(false);
            changedMockAppOps = true;

            var removeArgs = MockLocationModel.RemoveTestProviderArgs(serial, provider);
            commands.Add(host.Adb.Display(removeArgs));
            providerMutationStarted = true;
            await SafeRunAsync(removeArgs, TimeSpan.FromSeconds(15), cancellationToken)
                .ConfigureAwait(false);

            var addArgs = MockLocationModel.AddTestProviderArgs(serial, provider);
            commands.Add(host.Adb.Display(addArgs));
            var addOutput = await host.Adb.RunAsync(
                addArgs,
                TimeSpan.FromSeconds(15),
                cancellationToken).ConfigureAwait(false);
            if (!addOutput.IsSuccess ||
                AdbCommandBuilder.AdbOutputIndicatesFailure(addOutput.Combined))
            {
                await SafeRunAsync(removeArgs, TimeSpan.FromSeconds(15), cancellationToken)
                    .ConfigureAwait(false);
                addOutput = await host.Adb.RunAsync(
                    addArgs,
                    TimeSpan.FromSeconds(15),
                    cancellationToken).ConfigureAwait(false);
            }

            Validate(addOutput, $"添加 {MockLocationModel.ProviderTitle(provider)} test provider");

            var enableArgs = MockLocationModel.SetProviderEnabledArgs(serial, provider, true);
            commands.Add(host.Adb.Display(enableArgs));
            await RunCommandAsync(
                enableArgs,
                $"启用 {MockLocationModel.ProviderTitle(provider)} test provider",
                cancellationToken).ConfigureAwait(false);

            var locationArgs = MockLocationModel.SetProviderLocationArgs(
                serial,
                provider,
                place.Coordinate,
                accuracy);
            commands.Add(host.Adb.Display(locationArgs));
            await RunCommandAsync(locationArgs, "写入虚拟位置", cancellationToken)
                .ConfigureAwait(false);

            if (!string.Equals(host.TargetSerial, serial, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("写入过程中目标设备发生变化，已停止");
            }

            var state = new PersistedMockLocationState(
                provider,
                place,
                accuracy,
                serial,
                originalLocationEnabled,
                originalMockAppOps,
                false,
                DateTimeOffset.UtcNow);
            states[AdbDeviceModel.StableKey(device)] = state;
            lastPlace = place;
            Persist();
            ApplyState(state, device);
            statusNote =
                $"已写入 {place.Name}；目标应用若检查 Location.isMock() 仍可能拒绝。 " +
                "退出应用时会尝试自动清理。";
            host.Log(LogLevel.Success, "虚拟定位已开启", string.Join("\n", commands));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            var message = exception.Message;
            var needsCleanup =
                changedLocationEnabled || changedMockAppOps || providerMutationStarted;
            var cleanup = needsCleanup
                ? await CleanupAsync(
                    serial,
                    provider,
                    originalLocationEnabled,
                    originalMockAppOps,
                    new CleanupOptions(
                        options.CleanupTimeout,
                        RemoveProvider: providerMutationStarted,
                        RestoreAppOps: changedMockAppOps,
                        RestoreLocation: changedLocationEnabled),
                    cancellationToken).ConfigureAwait(false)
                : null;
            error = $"位置模拟启动失败\n{message}";
            if (cleanup is not null &&
                (!cleanup.ProviderCleaned || cleanup.Failures.Count > 0))
            {
                var state = new PersistedMockLocationState(
                    provider,
                    place,
                    accuracy,
                    serial,
                    originalLocationEnabled,
                    originalMockAppOps,
                    cleanup.ProviderCleaned,
                    DateTimeOffset.UtcNow);
                states[AdbDeviceModel.StableKey(device)] = state;
                Persist();
                ApplyState(state, device);
                statusNote = cleanup.ProviderCleaned
                    ? "模拟定位已移除，请重试恢复系统设置。"
                    : "清理未完成，已保留记录。请重试恢复。";
            }
            else
            {
                statusNote = null;
            }

            var logParts = new List<string>
            {
                string.Join("\n", commands),
                message
            };
            if (cleanup is not null && cleanup.Failures.Count > 0)
            {
                logParts.Add(
                    $"清理失败\n{string.Join("\n", cleanup.Failures)}");
            }

            host.Log(LogLevel.Error, "虚拟定位开启失败", string.Join("\n", logParts));
        }
        finally
        {
            host.ReleaseBusy();
            host.Changed();
        }
    }

    public async Task UpdateAsync(
        MockLocationPlace place,
        double accuracy,
        CancellationToken cancellationToken = default)
    {
        if (cleanupPending)
        {
            SetError("请先重试恢复上次会话的系统设置");
            return;
        }

        var reason = DeviceReason();
        if (reason.Length > 0)
        {
            SetError(reason);
            return;
        }

        var provider = appliedProvider;
        var device = host.TargetDevice;
        var record = device is null
            ? null
            : states.GetValueOrDefault(AdbDeviceModel.StableKey(device));
        if (provider is null ||
            record is null ||
            record.ProviderRemoved is true ||
            device is null ||
            !string.Equals(
                appliedStableKey,
                AdbDeviceModel.StableKey(device),
                StringComparison.Ordinal))
        {
            SetError("当前设备没有可更新的虚拟定位");
            return;
        }

        if (!MockLocationModel.IsValidCoordinate(place.Coordinate))
        {
            SetError("目的地坐标无效");
            return;
        }

        if (!MockLocationModel.IsValidAccuracy(accuracy))
        {
            SetError("精度应在 1–1000 米之间");
            return;
        }

        var serial = host.TargetSerial;
        if (string.IsNullOrEmpty(serial))
        {
            return;
        }

        var args = MockLocationModel.SetProviderLocationArgs(
            serial,
            provider.Value,
            place.Coordinate,
            accuracy);
        if (args.Length == 0 || !host.AcquireBusy())
        {
            return;
        }

        error = null;
        host.Changed();
        try
        {
            await RunCommandAsync(args, "更新虚拟位置", cancellationToken)
                .ConfigureAwait(false);
            var state = new PersistedMockLocationState(
                provider.Value,
                place,
                accuracy,
                serial,
                record.LocationEnabledOriginally,
                record.MockLocationAppOpsOriginally,
                false,
                DateTimeOffset.UtcNow);
            states[AdbDeviceModel.StableKey(device)] = state;
            lastPlace = place;
            Persist();
            ApplyState(state, device);
            statusNote = $"位置已更新为 {place.Name}。";
            host.Log(
                LogLevel.Success,
                "虚拟位置已更新",
                $"{MockLocationModel.FormatCoordinate(place.Coordinate)}\n{host.Adb.Display(args)}");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            SetError($"设备位置更新失败\n{exception.Message}");
            host.Log(LogLevel.Error, "虚拟位置更新失败", exception.Message);
        }
        finally
        {
            host.ReleaseBusy();
            host.Changed();
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        var reason = DeviceReason();
        if (reason.Length > 0)
        {
            SetError(reason);
            return;
        }

        var device = host.TargetDevice;
        var serial = host.TargetSerial;
        if (device is null || string.IsNullOrEmpty(serial))
        {
            SetError("当前设备没有可清理的虚拟定位记录");
            return;
        }

        var stored = states.GetValueOrDefault(AdbDeviceModel.StableKey(device));
        if (stored is null)
        {
            SetError("当前设备没有可清理的虚拟定位记录");
            return;
        }

        if (!host.AcquireBusy())
        {
            return;
        }

        error = null;
        statusNote = stored.ProviderRemoved is true
            ? "正在重试恢复 AppOps 和定位总开关…"
            : "正在停止并清理 test provider…";
        host.Changed();
        try
        {
            var result = await CleanupAsync(
                serial,
                stored.Provider,
                stored.LocationEnabledOriginally,
                stored.MockLocationAppOpsOriginally,
                new CleanupOptions(
                    options.CleanupTimeout,
                    RemoveProvider: stored.ProviderRemoved is not true),
                cancellationToken).ConfigureAwait(false);
            if (result.ProviderCleaned)
            {
                if (result.Failures.Count == 0)
                {
                    ClearApplied(device);
                    statusNote = "已停止虚拟定位并恢复相关系统状态。";
                    host.Log(LogLevel.Success, "虚拟定位已停止", string.Join("\n", result.Commands));
                }
                else
                {
                    var pending = stored with
                    {
                        Serial = serial,
                        ProviderRemoved = true,
                        UpdatedAt = DateTimeOffset.UtcNow
                    };
                    states[AdbDeviceModel.StableKey(device)] = pending;
                    Persist();
                    ApplyState(pending, device);
                    statusNote = "test provider 已移除，但部分系统状态恢复失败；已保留恢复记录。";
                    SetError(string.Join("\n", result.Failures));
                }
            }
            else
            {
                var detail = result.Failures.Count > 0
                    ? string.Join("\n", result.Failures)
                    : "无法移除 test provider";
                ApplyState(stored, device);
                SetError($"位置模拟停止失败\n{detail}");
                statusNote = "清理失败，记录已保留，可稍后重试。";
                host.Log(
                    LogLevel.Error,
                    "停止虚拟定位失败",
                    $"{string.Join("\n", result.Commands)}\n{detail}");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            SetError($"位置模拟停止失败\n{exception.Message}");
            statusNote = "清理失败，记录已保留，可稍后重试。";
            host.Log(LogLevel.Error, "停止虚拟定位失败", exception.Message);
        }
        finally
        {
            host.ReleaseBusy();
            host.Changed();
        }
    }

    public async Task StopForTerminationAsync(
        CancellationToken cancellationToken = default)
    {
        var targetKey = host.TargetDevice is { } target
            ? AdbDeviceModel.StableKey(target)
            : null;
        var stable = appliedStableKey is not null
            ? appliedStableKey
            : targetKey is not null && states.ContainsKey(targetKey)
                ? targetKey
                : null;
        if (stable is null || !states.TryGetValue(stable, out var stored))
        {
            return;
        }

        var serial = stored.Serial ?? appliedSerial ?? host.TargetSerial;
        if (string.IsNullOrEmpty(serial))
        {
            return;
        }

        var acquired = host.AcquireBusy();
        try
        {
            var result = await CleanupAsync(
                serial,
                stored.Provider,
                stored.LocationEnabledOriginally,
                stored.MockLocationAppOpsOriginally,
                new CleanupOptions(
                    options.TerminationCommandTimeout,
                    RemoveProvider: stored.ProviderRemoved is not true,
                    DisableProvider: false,
                    Deadline: DateTimeOffset.UtcNow + options.TerminationDeadline),
                cancellationToken).ConfigureAwait(false);
            if (result.ProviderCleaned)
            {
                if (result.Failures.Count == 0)
                {
                    states.Remove(stable);
                }
                else
                {
                    states[stable] = stored with
                    {
                        Serial = serial,
                        ProviderRemoved = true,
                        UpdatedAt = DateTimeOffset.UtcNow
                    };
                }

                Persist();
            }

            host.Log(
                result.ProviderCleaned && result.Failures.Count == 0
                    ? LogLevel.Info
                    : result.ProviderCleaned
                        ? LogLevel.Warning
                        : LogLevel.Error,
                result.ProviderCleaned && result.Failures.Count == 0
                    ? "退出前已清理虚拟定位"
                    : result.ProviderCleaned
                        ? "退出前已移除虚拟定位 provider，但系统状态未完全恢复"
                        : "退出前虚拟定位清理失败",
                string.Join("\n", result.Commands.Concat(result.Failures)));
        }
        finally
        {
            if (acquired)
            {
                host.ReleaseBusy();
            }

            host.Changed();
        }
    }

    public MockLocationSnapshot Snapshot()
    {
        return new MockLocationSnapshot(
            active,
            cleanupPending,
            statusNote,
            error,
            appliedPlace,
            appliedProvider,
            appliedAccuracy,
            appliedSerial,
            appliedStableKey,
            lastPlace,
            StatusText());
    }

    private string StatusText()
    {
        if (appliedPlace is null || appliedProvider is null)
        {
            return cleanupPending
                ? "test provider 已移除，等待恢复系统状态"
                : "虚拟定位已开启";
        }

        return $"{MockLocationModel.ProviderTitle(appliedProvider.Value)}  {appliedPlace.Name}\n" +
            $"{MockLocationModel.FormatCoordinate(appliedPlace.Coordinate)}\n" +
            $"{host.TargetSerial ?? appliedSerial ?? "未知设备"}";
    }

    private string DeviceReason()
    {
        return CommandBlockingRules.DeviceToolReason(new DeviceToolState(
            host.AdbMissing,
            host.Busy,
            host.SelectedSerial,
            host.TargetSerial));
    }

    private async Task<CleanupResult> CleanupAsync(
        string serial,
        MockLocationProvider provider,
        bool? originalLocationEnabled,
        string? originalMockAppOps,
        CleanupOptions cleanupOptions,
        CancellationToken cancellationToken)
    {
        var failures = new List<string>();
        var commands = new List<string>();
        var providerCleaned = !cleanupOptions.RemoveProvider;

        if (cleanupOptions.RemoveProvider)
        {
            if (cleanupOptions.DisableProvider)
            {
                var disableArgs = MockLocationModel.SetProviderEnabledArgs(serial, provider, false);
                commands.Add(host.Adb.Display(disableArgs));
                await RunCleanupCommandAsync(
                    disableArgs,
                    cleanupOptions.Timeout,
                    cleanupOptions.Deadline,
                    cancellationToken).ConfigureAwait(false);
            }

            var removeArgs = MockLocationModel.RemoveTestProviderArgs(serial, provider);
            commands.Add(host.Adb.Display(removeArgs));
            var outcome = await RunCleanupCommandAsync(
                removeArgs,
                cleanupOptions.Timeout,
                cleanupOptions.Deadline,
                cancellationToken).ConfigureAwait(false);
            providerCleaned = outcome.Succeeded || outcome.ProviderMissing;
            if (!providerCleaned)
            {
                failures.Add(
                    $"移除 {MockLocationModel.ProviderTitle(provider)} test provider 失败");
            }
        }

        if (!providerCleaned)
        {
            return new CleanupResult(providerCleaned, failures, commands);
        }

        var restoreTasks = new List<Task<string?>>();
        if (cleanupOptions.RestoreAppOps &&
            !string.Equals(originalMockAppOps, "allow", StringComparison.Ordinal))
        {
            var args = MockLocationModel.AppOpsSetArgs(
                serial,
                originalMockAppOps ?? "default");
            if (args.Length == 0)
            {
                failures.Add("mock_location AppOps 恢复失败，命令参数无效");
            }
            else
            {
                commands.Add(host.Adb.Display(args));
                restoreTasks.Add(RestoreCommandAsync(
                    args,
                    "恢复 mock_location AppOps 失败",
                    cleanupOptions.Timeout,
                    cleanupOptions.Deadline,
                    cancellationToken));
            }
        }

        if (cleanupOptions.RestoreLocation &&
            originalLocationEnabled == false)
        {
            var args = MockLocationModel.SetLocationEnabledArgs(serial, false);
            if (args.Length == 0)
            {
                failures.Add("定位总开关恢复失败，命令参数无效");
            }
            else
            {
                commands.Add(host.Adb.Display(args));
                restoreTasks.Add(RestoreCommandAsync(
                    args,
                    "恢复定位总开关失败",
                    cleanupOptions.Timeout,
                    cleanupOptions.Deadline,
                    cancellationToken));
            }
        }

        var restoreFailures = await Task.WhenAll(restoreTasks).ConfigureAwait(false);
        failures.AddRange(
            restoreFailures.Where(failure => failure is not null).Select(failure => failure!));

        return new CleanupResult(true, failures, commands);
    }

    private async Task<string?> RestoreCommandAsync(
        string[] args,
        string failure,
        TimeSpan timeout,
        DateTimeOffset? deadline,
        CancellationToken cancellationToken)
    {
        var outcome = await RunCleanupCommandAsync(
            args,
            timeout,
            deadline,
            cancellationToken).ConfigureAwait(false);
        return outcome.Succeeded ? null : failure;
    }

    private async Task<CommandOutcome> RunCleanupCommandAsync(
        string[] args,
        TimeSpan timeout,
        DateTimeOffset? deadline,
        CancellationToken cancellationToken)
    {
        if (args.Length == 0)
        {
            return new CommandOutcome(false, false);
        }

        var effectiveTimeout = timeout;
        if (deadline is { } deadlineValue)
        {
            var remaining = deadlineValue - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.FromMilliseconds(350))
            {
                return new CommandOutcome(false, false);
            }

            effectiveTimeout = TimeSpan.FromMilliseconds(
                Math.Min(
                    timeout.TotalMilliseconds,
                    Math.Max(250, remaining.TotalMilliseconds - 1_050)));
        }

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken);
        timeoutSource.CancelAfter(effectiveTimeout);
        try
        {
            var output = await host.Adb.RunAsync(
                args,
                effectiveTimeout,
                timeoutSource.Token).ConfigureAwait(false);
            return new CommandOutcome(
                output.IsSuccess &&
                    !AdbCommandBuilder.AdbOutputIndicatesFailure(output.Combined),
                MockLocationModel.OutputIndicatesMissingProvider(output.Combined));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return new CommandOutcome(false, false);
        }
    }

    private async Task<AdbResult?> SafeRunAsync(
        string[] args,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        try
        {
            return await host.Adb.RunAsync(args, timeout, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private async Task RunCommandAsync(
        string[] args,
        string label,
        CancellationToken cancellationToken)
    {
        if (args.Length == 0)
        {
            throw new InvalidOperationException($"{label}未执行，缺少命令参数");
        }

        var output = await host.Adb.RunAsync(
            args,
            TimeSpan.FromSeconds(15),
            cancellationToken).ConfigureAwait(false);
        Validate(output, label);
    }

    private static void Validate(AdbResult output, string label)
    {
        if (!output.IsSuccess ||
            AdbCommandBuilder.AdbOutputIndicatesFailure(output.Combined))
        {
            var detail = output.Combined.Length > 0
                ? output.Combined
                : $"adb exit {output.ExitCode}";
            throw new InvalidOperationException($"{label}执行失败\n{detail}");
        }
    }

    private void ApplyState(PersistedMockLocationState state, AdbDevice device)
    {
        var providerRemoved = state.ProviderRemoved is true;
        active = !providerRemoved;
        cleanupPending = providerRemoved;
        appliedPlace = state.Place;
        appliedProvider = state.Provider;
        appliedAccuracy = state.Accuracy;
        appliedSerial = device.Serial;
        appliedStableKey = AdbDeviceModel.StableKey(device);
        restoredStableKey = appliedStableKey;
        lastPlace = state.Place;
        host.Changed();
    }

    private void ClearApplied(AdbDevice? device)
    {
        active = false;
        cleanupPending = false;
        appliedPlace = null;
        appliedProvider = null;
        appliedAccuracy = null;
        appliedSerial = null;
        appliedStableKey = null;
        restoredStableKey = null;
        if (device is not null)
        {
            states.Remove(AdbDeviceModel.StableKey(device));
            Persist();
        }
    }

    private void Persist()
    {
        options.SaveState?.Invoke(
            new Dictionary<string, PersistedMockLocationState>(
                states,
                StringComparer.Ordinal),
            lastPlace);
    }

    private void SetError(string message)
    {
        error = message;
        host.Changed();
    }

    private sealed record CleanupResult(
        bool ProviderCleaned,
        List<string> Failures,
        List<string> Commands);

    private sealed record CommandOutcome(
        bool Succeeded,
        bool ProviderMissing);

    private sealed record CleanupOptions(
        TimeSpan Timeout,
        bool RemoveProvider = true,
        bool DisableProvider = true,
        bool RestoreAppOps = true,
        bool RestoreLocation = true,
        DateTimeOffset? Deadline = null);
}
