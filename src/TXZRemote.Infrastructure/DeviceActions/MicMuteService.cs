using TXZRemote.Core.Commands;
using TXZRemote.Core.Devices;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Abstractions;
using TXZRemote.Core.Settings;

namespace TXZRemote.Infrastructure.DeviceActions;

public sealed record MicMuteSnapshot(
    MicMuteMode Mode,
    string PackageName,
    IReadOnlyList<string> Packages,
    bool PackagesLoading,
    bool Active,
    MicMuteMode? AppliedMode,
    string? AppliedPackage,
    string? AppliedSerial,
    string? AppliedStableKey,
    bool Checking,
    string? Note,
    string? Error,
    bool SelectionLocked,
    string PackagesDescription,
    string StatusText,
    string BlockingReason,
    string Preview);

public sealed class MicMuteService
{
    private readonly IMicMuteHost host;
    private readonly MicMuteServiceOptions options;
    private readonly Dictionary<string, StoredMicMuteState> states;

    private MicMuteMode mode = MicMuteMode.App;
    private string packageName = MicMuteCommands.DefaultMicMutePackage;
    private IReadOnlyList<string> packages = [MicMuteCommands.DefaultMicMutePackage];
    private bool packagesLoading;
    private bool active;
    private MicMuteMode? appliedMode;
    private string? appliedPackage;
    private string? appliedSerial;
    private string? appliedStableKey;
    private bool checking;
    private string? note;
    private string? error;
    private string? packagesSerial;
    private string? stateCheckedSerial;

    public MicMuteService(
        IMicMuteHost host,
        MicMuteServiceOptions? options = null)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.options = options ?? new MicMuteServiceOptions();
        states = new Dictionary<string, StoredMicMuteState>(StringComparer.Ordinal);
        foreach (var pair in this.options.InitialStates)
        {
            states[pair.Key] = pair.Value;
        }
    }

    public MicMuteMode Mode => mode;
    public string PackageName => packageName;
    public string? Error => error;
    public bool Active => active;
    public string? AppliedPackage => appliedPackage;
    public MicMuteMode? AppliedMode => appliedMode;
    public string? AppliedStableKey => appliedStableKey;
    public bool SelectionLocked => active || host.Busy;

    public bool Covers(string package)
    {
        return MicMuteCommands.Covers(active, appliedMode, appliedPackage, package);
    }

    public async Task SetModeAsync(
        MicMuteMode nextMode,
        CancellationToken cancellationToken = default)
    {
        if (mode == nextMode)
        {
            return;
        }

        mode = nextMode;
        error = null;
        note = null;
        host.Changed();
        if (mode == MicMuteMode.App)
        {
            await RefreshAsync(true, cancellationToken).ConfigureAwait(false);
            await LoadPackagesIfNeededAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public void SetPackageName(string value)
    {
        if (string.Equals(packageName, value, StringComparison.Ordinal))
        {
            return;
        }

        packageName = value;
        error = null;
        note = null;
        host.Changed();
    }

    public void ClearError()
    {
        error = null;
        host.Changed();
    }

    public async Task RestoreForTargetAsync(
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        var device = host.TargetDevice;
        if (device is null)
        {
            ClearAppliedState(null);
            stateCheckedSerial = null;
            note = null;
            host.Changed();
            return;
        }

        var key = AdbDeviceModel.StableKey(device);
        if (states.TryGetValue(key, out var stored))
        {
            active = true;
            appliedMode = stored.Mode;
            appliedPackage = stored.Mode == MicMuteMode.App ? stored.PackageName : null;
            appliedSerial = device.Serial;
            appliedStableKey = key;
            note = stored.Mode == MicMuteMode.Device
                ? "整机状态来自本机记录，可使用强制恢复收音。"
                : null;
            host.Changed();
            if (stored.Mode == MicMuteMode.App)
            {
                await RefreshAsync(forceRefresh, cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        ClearAppliedState(null);
        note = null;
        host.Changed();
        if (mode == MicMuteMode.App)
        {
            await RefreshAsync(forceRefresh, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task RefreshAsync(
        bool force = false,
        CancellationToken cancellationToken = default)
    {
        if (checking || host.Busy)
        {
            return;
        }

        if (host.AdbMissing)
        {
            if (force)
            {
                SetError("ADB 不可用，请检查连接环境");
            }

            return;
        }

        var device = host.TargetDevice;
        if (device is null)
        {
            if (force)
            {
                note = "选中在线设备后才能刷新静音状态";
            }

            host.Changed();
            return;
        }

        if (!force &&
            string.Equals(stateCheckedSerial, device.Serial, StringComparison.Ordinal))
        {
            return;
        }

        var key = AdbDeviceModel.StableKey(device);
        states.TryGetValue(key, out var stored);
        var shouldQueryApp =
            stored?.Mode == MicMuteMode.App ||
            (stored is null && mode == MicMuteMode.App);
        if (!shouldQueryApp)
        {
            stateCheckedSerial = device.Serial;
            if (stored?.Mode == MicMuteMode.Device)
            {
                note = "设备不提供整机状态查询，当前使用本机记录。";
            }
            else if (force)
            {
                note = "如需解除整机静音，请使用强制恢复收音。";
            }

            host.Changed();
            return;
        }

        var queryPackage = stored?.Mode == MicMuteMode.App
            ? stored.PackageName ?? Trim(packageName)
            : Trim(packageName);
        var args = MicMuteCommands.QueryArgs(
            MicMuteMode.App,
            queryPackage,
            device.Serial);
        if (args.Length == 0)
        {
            if (force)
            {
                SetError("单应用静音需要有效的应用包名");
            }

            return;
        }

        error = null;
        checking = true;
        host.Changed();
        try
        {
            var output = await host.Adb.RunAsync(
                args,
                TimeSpan.FromSeconds(15),
                cancellationToken).ConfigureAwait(false);
            if (!string.Equals(
                    host.TargetSerial,
                    device.Serial,
                    StringComparison.Ordinal))
            {
                return;
            }

            var body = output.Combined;
            if (!output.IsSuccess ||
                body.Length == 0 ||
                body.Contains("error:", StringComparison.OrdinalIgnoreCase))
            {
                var detail = body.Length > 0 ? body : $"adb exit {output.ExitCode}";
                stateCheckedSerial = device.Serial;
                note = $"录音状态读取失败\n{detail}";
                if (force)
                {
                    error = note;
                }

                host.Log(
                    LogLevel.Error,
                    "读取麦克风静音状态失败",
                    JoinCommandAndBody(output.Command, body));
                return;
            }

            var parsedMode = MicMuteCommands.ParseAppOpsRecordAudioMode(
                output.StdoutText.Length > 0 ? output.StdoutText : body);
            stateCheckedSerial = device.Serial;
            if (string.Equals(parsedMode, "ignore", StringComparison.Ordinal))
            {
                ApplyState(MicMuteMode.App, queryPackage, device);
                note = "设备已确认应用静音";
            }
            else if (string.Equals(parsedMode, "allow", StringComparison.Ordinal) ||
                string.Equals(parsedMode, "default", StringComparison.Ordinal) ||
                string.Equals(parsedMode, "foreground", StringComparison.Ordinal))
            {
                if (stored?.Mode == MicMuteMode.App ||
                    (active &&
                        appliedMode == MicMuteMode.App &&
                        string.Equals(appliedStableKey, key, StringComparison.Ordinal)))
                {
                    ClearAppliedState(device);
                }

                note = "设备已确认应用未静音";
            }
            else
            {
                note = $"无法识别 RECORD_AUDIO 状态\n{parsedMode ?? "无状态"}";
            }

            host.Log(
                LogLevel.Info,
                "麦克风静音状态已刷新",
                $"{queryPackage}\n{parsedMode ?? "未知"}\n{output.Command}");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            stateCheckedSerial = device.Serial;
            note = $"录音状态读取失败\n{exception.Message}";
            if (force)
            {
                error = note;
            }

            host.Log(LogLevel.Error, "读取麦克风静音状态出错", exception.Message);
        }
        finally
        {
            checking = false;
            host.Changed();
        }
    }

    public async Task LoadPackagesIfNeededAsync(
        CancellationToken cancellationToken = default)
    {
        if (mode != MicMuteMode.App ||
            active ||
            host.Busy ||
            string.IsNullOrEmpty(host.TargetSerial) ||
            string.Equals(
                packagesSerial,
                host.TargetSerial,
                StringComparison.Ordinal))
        {
            return;
        }

        await LoadPackagesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task LoadPackagesAsync(
        CancellationToken cancellationToken = default)
    {
        if (host.AdbMissing)
        {
            SetError("ADB 不可用，请检查连接环境");
            return;
        }

        if (host.Busy)
        {
            SetError("等待当前操作完成");
            return;
        }

        var serial = host.TargetSerial;
        if (string.IsNullOrEmpty(serial))
        {
            SetError(host.SelectedSerial is null
                ? "需要先在左侧选中一台在线设备"
                : "设备已离线，请重新连接或选择其他设备");
            return;
        }

        if (!host.AcquireBusy())
        {
            return;
        }

        error = null;
        packagesLoading = true;
        host.Changed();
        var args = new[] { "-s", serial, "shell", "pm", "list", "packages" };
        try
        {
            var output = await host.Adb.RunAsync(
                args,
                TimeSpan.FromSeconds(15),
                cancellationToken).ConfigureAwait(false);
            var body = output.Combined;
            if (!output.IsSuccess ||
                body.Contains("error:", StringComparison.OrdinalIgnoreCase))
            {
                var detail = body.Length > 0 ? body : $"adb exit {output.ExitCode}";
                SetError($"应用列表加载失败\n{detail}");
                host.Log(
                    LogLevel.Error,
                    "加载应用列表失败",
                    JoinCommandAndBody(output.Command, body));
                return;
            }

            var installed = MicMuteCommands.ParsePackageList(output.StdoutText);
            packages = installed
                .Append(MicMuteCommands.DefaultMicMutePackage)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToArray();
            packagesSerial = serial;
            host.Log(
                LogLevel.Success,
                "应用包列表已加载",
                $"{installed.Count} 个已安装应用\n{output.Command}");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            SetError($"应用列表加载失败\n{exception.Message}");
            host.Log(LogLevel.Error, "加载应用列表出错", exception.Message);
        }
        finally
        {
            packagesLoading = false;
            host.ReleaseBusy();
            host.Changed();
        }
    }

    public async Task SetEnabledAsync(
        bool enabled,
        CancellationToken cancellationToken = default,
        bool ignoreBusy = false)
    {
        var reason = BlockingReason(enabled, ignoreBusy);
        if (reason.Length > 0)
        {
            SetError(reason);
            host.Log(
                LogLevel.Warning,
                enabled ? "无法开启麦克风静音" : "无法解除麦克风静音",
                reason);
            return;
        }

        MicMuteMode selectedMode;
        string selectedPackage;
        if (enabled)
        {
            selectedMode = mode;
            selectedPackage = Trim(packageName);
        }
        else if (active && appliedMode is not null)
        {
            selectedMode = appliedMode.Value;
            selectedPackage = appliedPackage ?? Trim(packageName);
        }
        else
        {
            selectedMode = mode;
            selectedPackage = Trim(packageName);
        }

        var serial = host.TargetSerial;
        var device = host.TargetDevice;
        if (string.IsNullOrEmpty(serial) || device is null)
        {
            SetError(BlockingReason(enabled));
            return;
        }

        if (!enabled && selectedMode == MicMuteMode.App)
        {
            await ReleaseAppMuteAsync(
                selectedPackage,
                serial,
                device,
                cancellationToken,
                ignoreBusy).ConfigureAwait(false);
            return;
        }

        var args = MicMuteCommands.Args(
            selectedMode,
            selectedPackage,
            serial,
            enabled);
        if (args.Length == 0)
        {
            SetError("麦克风静音命令参数无效");
            return;
        }

        var modeText = selectedMode == MicMuteMode.App
            ? $"应用 {selectedPackage}"
            : "整机";
        await PerformMicMuteCommandAsync(
            enabled ? "开启麦克风静音" : "解除麦克风静音",
            args,
            () =>
            {
                if (enabled)
                {
                    ApplyState(
                        selectedMode,
                        selectedMode == MicMuteMode.App ? selectedPackage : null,
                        device);
                    stateCheckedSerial = serial;
                    note = selectedMode == MicMuteMode.Device
                        ? "整机静音已通过命令设置；系统不提供状态查询。"
                        : "单应用静音已通过命令设置。";
                    return Task.FromResult($"{modeText}已进入静音状态");
                }

                ClearAppliedState(device);
                stateCheckedSerial = serial;
                note = $"{modeText}已恢复麦克风";
                return Task.FromResult($"{modeText}已恢复麦克风");
            },
            cancellationToken,
            ignoreBusy).ConfigureAwait(false);
    }

    public Task ForceDisableAsync(CancellationToken cancellationToken = default)
    {
        return SetEnabledAsync(
            false,
            cancellationToken,
            ignoreBusy: true);
    }

    public MicMuteSnapshot Snapshot()
    {
        return new MicMuteSnapshot(
            mode,
            packageName,
            packages.ToArray(),
            packagesLoading,
            active,
            appliedMode,
            appliedPackage,
            appliedSerial,
            appliedStableKey,
            checking,
            note,
            error,
            SelectionLocked,
            PackagesDescription(),
            StatusText(),
            BlockingReason(!active),
            Preview());
    }

    private async Task PerformMicMuteCommandAsync(
        string label,
        string[] args,
        Func<Task<string>> onSuccess,
        CancellationToken cancellationToken,
        bool ignoreBusy)
    {
        var acquired = host.AcquireBusy();
        if (!acquired && !ignoreBusy)
        {
            return;
        }

        error = null;
        host.Changed();
        var commandTimeout = ignoreBusy
            ? TimeSpan.FromMilliseconds(1200)
            : TimeSpan.FromSeconds(15);
        try
        {
            var output = await host.Adb.RunAsync(
                args,
                commandTimeout,
                cancellationToken).ConfigureAwait(false);
            var body = output.Combined;
            if (IsCommandFailure(output))
            {
                var detail = body.Length > 0 ? body : $"adb exit {output.ExitCode}";
                SetError($"{label}失败\n{detail}");
                host.Log(
                    LogLevel.Error,
                    $"{label}失败",
                    JoinCommandAndBody(output.Command, body));
                return;
            }

            var message = await onSuccess().ConfigureAwait(false);
            host.Log(
                LogLevel.Success,
                $"{label}成功",
                JoinNonEmpty(message, body, output.Command));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            SetError($"{label}出错\n{exception.Message}");
            host.Log(LogLevel.Error, $"{label}出错", exception.Message);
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

    private async Task ReleaseAppMuteAsync(
        string selectedPackage,
        string serial,
        AdbDevice device,
        CancellationToken cancellationToken,
        bool ignoreBusy)
    {
        var defaultArgs = MicMuteCommands.AppModeArgs(selectedPackage, serial, "default");
        var allowArgs = MicMuteCommands.AppModeArgs(selectedPackage, serial, "allow");
        if (defaultArgs.Length == 0 || allowArgs.Length == 0)
        {
            SetError("麦克风静音命令参数无效");
            return;
        }

        var acquired = host.AcquireBusy();
        if (!acquired && !ignoreBusy)
        {
            return;
        }

        error = null;
        host.Changed();
        var commandTimeout = ignoreBusy
            ? TimeSpan.FromMilliseconds(1200)
            : TimeSpan.FromSeconds(15);
        var commands = new List<string> { host.Adb.Display(defaultArgs) };
        try
        {
            var first = await host.Adb.RunAsync(
                defaultArgs,
                commandTimeout,
                cancellationToken).ConfigureAwait(false);
            if (IsCommandFailure(first))
            {
                var detail = first.Combined.Length > 0
                    ? first.Combined
                    : $"adb exit {first.ExitCode}";
                SetError($"收音恢复失败\n{detail}");
                host.Log(
                    LogLevel.Error,
                    "解除麦克风静音失败",
                    JoinNonEmpty(first.Command, detail));
                return;
            }

            var currentMode = await ReadAppOpsModeAsync(
                selectedPackage,
                serial,
                cancellationToken,
                commandTimeout).ConfigureAwait(false);
            var usedAllow = false;
            if (MicMuteCommands.ModeBlocksMicrophone(currentMode))
            {
                usedAllow = true;
                commands.Add(host.Adb.Display(allowArgs));
                var second = await host.Adb.RunAsync(
                    allowArgs,
                    commandTimeout,
                    cancellationToken).ConfigureAwait(false);
                if (IsCommandFailure(second))
                {
                    var detail = second.Combined.Length > 0
                        ? second.Combined
                        : $"adb exit {second.ExitCode}";
                    SetError($"收音恢复失败\n{detail}");
                    host.Log(
                        LogLevel.Error,
                        "解除麦克风静音失败",
                        string.Join("\n", commands.Append(detail)));
                    return;
                }

                currentMode = await ReadAppOpsModeAsync(
                    selectedPackage,
                    serial,
                    cancellationToken,
                    commandTimeout).ConfigureAwait(false);
            }

            stateCheckedSerial = serial;
            if (MicMuteCommands.ModeBlocksMicrophone(currentMode))
            {
                ApplyState(MicMuteMode.App, selectedPackage, device);
                note =
                    $"已执行解除命令，但设备仍回报 {currentMode ?? "静音"}，" +
                    "可能被系统权限策略锁定（请检查系统隐私/权限设置）。";
                SetError(note);
                host.Log(
                    LogLevel.Warning,
                    "解除麦克风静音未生效",
                    $"{string.Join("\n", commands)}\n设备状态  {currentMode ?? "未知"}");
                return;
            }

            ClearAppliedState(device);
            note = usedAllow
                ? $"应用 {selectedPackage} 已恢复麦克风（该机型 default 仍是静音，已改用 allow）"
                : $"应用 {selectedPackage} 已恢复麦克风";
            host.Log(
                LogLevel.Success,
                "解除麦克风静音成功",
                $"{string.Join("\n", commands)}\n设备状态  {currentMode ?? "未知"}");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            SetError($"收音恢复失败\n{exception.Message}");
            host.Log(
                LogLevel.Error,
                "解除麦克风静音出错",
                $"{string.Join("\n", commands)}\n{exception.Message}");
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

    private async Task<string?> ReadAppOpsModeAsync(
        string selectedPackage,
        string serial,
        CancellationToken cancellationToken,
        TimeSpan timeout)
    {
        var args = MicMuteCommands.QueryArgs(MicMuteMode.App, selectedPackage, serial);
        if (args.Length == 0)
        {
            return null;
        }

        try
        {
            var output = await host.Adb.RunAsync(
                args,
                timeout,
                cancellationToken).ConfigureAwait(false);
            return output.IsSuccess
                ? MicMuteCommands.ParseAppOpsRecordAudioMode(
                    output.StdoutText.Length > 0 ? output.StdoutText : output.Combined)
                : null;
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

    private string BlockingReason(bool enabling, bool ignoreBusy = false)
    {
        return CommandBlockingRules.MicMuteReason(new MicMuteBlockingState(
            host.AdbMissing,
            ignoreBusy ? false : host.Busy,
            host.SelectedSerial,
            host.TargetSerial,
            enabling,
            host.VirtualMicActive,
            active,
            mode,
            packageName,
            appliedStableKey,
            host.TargetDevice is { } device
                ? AdbDeviceModel.StableKey(device)
                : null));
    }

    private string Preview()
    {
        var enabling = !active;
        var previewMode = enabling ? mode : appliedMode ?? mode;
        var previewPackage = enabling
            ? Trim(packageName)
            : appliedPackage ?? Trim(packageName);
        var args = MicMuteCommands.Args(
            previewMode,
            previewPackage,
            host.TargetSerial,
            enabling);
        return args.Length > 0 ? host.Adb.Display(args) : string.Empty;
    }

    private string PackagesDescription()
    {
        if (packagesLoading)
        {
            return "正在加载设备应用";
        }

        if (host.TargetSerial is null)
        {
            return "连接设备后可选取应用";
        }

        return string.Equals(
            packagesSerial,
            host.TargetSerial,
            StringComparison.Ordinal)
            ? $"{packages.Count} 个候选应用（含默认包）\n{host.TargetSerial}"
            : "输入包名，或刷新后选取应用";
    }

    private string StatusText()
    {
        var serial = host.TargetSerial ?? appliedSerial ?? "未知设备";
        if (appliedMode == MicMuteMode.App)
        {
            return $"应用录音已静音\n{appliedPackage ?? Trim(packageName)}\n{serial}";
        }

        return appliedMode == MicMuteMode.Device
            ? $"整个设备已静音\n{serial}"
            : $"录音已静音\n{serial}";
    }

    private void ApplyState(
        MicMuteMode stateMode,
        string? statePackage,
        AdbDevice device)
    {
        active = true;
        appliedMode = stateMode;
        appliedPackage = stateMode == MicMuteMode.App ? statePackage : null;
        appliedSerial = device.Serial;
        appliedStableKey = AdbDeviceModel.StableKey(device);
        states[appliedStableKey] = new StoredMicMuteState(
            stateMode,
            appliedPackage,
            device.Serial,
            DateTimeOffset.UtcNow);
        Persist();
    }

    private void ClearAppliedState(AdbDevice? device)
    {
        active = false;
        appliedMode = null;
        appliedPackage = null;
        appliedSerial = null;
        appliedStableKey = null;
        if (device is not null)
        {
            states.Remove(AdbDeviceModel.StableKey(device));
            Persist();
        }
    }

    private void Persist()
    {
        options.SaveStates?.Invoke(
            new Dictionary<string, StoredMicMuteState>(states, StringComparer.Ordinal));
    }

    private void SetError(string message)
    {
        error = message;
        host.Changed();
    }

    private static bool IsCommandFailure(AdbResult output)
    {
        return !output.IsSuccess ||
            output.Combined.Contains("error:", StringComparison.OrdinalIgnoreCase);
    }

    private static string JoinCommandAndBody(string command, string body)
    {
        return body.Length > 0 ? $"{command}\n{body}" : command;
    }

    private static string JoinNonEmpty(params string[] values)
    {
        return string.Join("\n", values.Where(value => value.Length > 0));
    }

    private static string Trim(string value)
    {
        var start = 0;
        var end = value.Length;
        while (start < end && IsWhitespace(value[start]))
        {
            start += 1;
        }

        while (end > start && IsWhitespace(value[end - 1]))
        {
            end -= 1;
        }

        return start == 0 && end == value.Length ? value : value[start..end];
    }

    private static bool IsWhitespace(char value)
    {
        return char.IsWhiteSpace(value) || value == '\uFEFF';
    }
}
