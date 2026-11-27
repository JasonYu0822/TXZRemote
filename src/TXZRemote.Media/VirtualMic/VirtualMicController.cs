using TXZRemote.Core.Abstractions;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Tts;
using TXZRemote.Core.VirtualMic;

namespace TXZRemote.Media.VirtualMic;

public sealed class VirtualMicController : IAsyncDisposable
{
    private const string DefaultTargetPackage =
        "com.txzing.voiceassistant";
    private const int PcmLeadSamples = 48_000 * 120 / 1_000;
    private const int PcmTailSamples = 48_000 * 300 / 1_000;

    private readonly IVirtualMicHost _host;
    private readonly VirtualMicControllerOptions _options;
    private readonly IVirtualMicSettingsStore _settings;
    private readonly object _gate = new();

    private VirtualMicPhase _phase = VirtualMicPhase.Idle;
    private VirtualMicCapabilities? _capabilities;
    private string? _capabilitiesSerial;
    private string _statusDetail = "填写目标应用并检测兼容性";
    private string? _lastError;
    private bool _isSynthesizing;
    private double _sentAudioSeconds;
    private VirtualMicRoutingState _routingState =
        new(VirtualMicRoutingKind.Unknown);
    private bool _isReapplyingMix;
    private bool _isolateDeviceMicrophone;
    private bool _micIsolationActive;
    private string? _micIsolationPendingSerial;
    private string? _micIsolationError;
    private bool _isTogglingMicIsolation;
    private string _targetPackage;
    private string _selectedVoiceIdentifier;
    private IVirtualMicSession? _session;
    private int _startToken;
    private int _mixGeneration;
    private int _routeGeneration;
    private CancellationTokenSource? _routeCancellation;
    private Task? _stopTask;
    private TaskCompletionSource<bool>? _startCompletion;
    private CancellationTokenSource? _startCancellation;
    private int _startInProgress;
    private bool _disposed;

    public VirtualMicController(
        IVirtualMicHost host,
        VirtualMicControllerOptions? options = null)
    {
        _host = host;
        _options = options ?? new VirtualMicControllerOptions();
        _settings = host.Settings;

        var savedPackage =
            (_settings.VirtualMicTargetPackage ?? string.Empty).Trim();
        _targetPackage = savedPackage.Length > 0
            ? savedPackage
            : DefaultTargetPackage;
        if (!string.Equals(
                savedPackage,
                _targetPackage,
                StringComparison.Ordinal))
        {
            _settings.SetVirtualMicTargetPackage(_targetPackage);
        }

        var savedVoice = EdgeTtsVoiceCatalog.EdgeVoice(
            _settings.VirtualMicVoiceIdentifier);
        _selectedVoiceIdentifier = savedVoice.Id;
        if (!string.Equals(
                savedVoice.Id,
                _settings.VirtualMicVoiceIdentifier,
                StringComparison.Ordinal))
        {
            _settings.SetVirtualMicVoiceIdentifier(savedVoice.Id);
        }

        _isolateDeviceMicrophone =
            _settings.VirtualMicIsolateDeviceMicrophone;
        _micIsolationPendingSerial =
            _settings.VirtualMicMicIsolationPendingSerial;
        _micIsolationActive = _micIsolationPendingSerial is not null;
    }

    public event Action<VirtualMicSnapshot>? SnapshotChanged;

    public VirtualMicPhase Phase
    {
        get
        {
            lock (_gate)
            {
                return _phase;
            }
        }
    }

    public string TargetPackage
    {
        get
        {
            lock (_gate)
            {
                return _targetPackage;
            }
        }
    }

    public string SelectedVoiceIdentifier
    {
        get
        {
            lock (_gate)
            {
                return _selectedVoiceIdentifier;
            }
        }
    }

    public bool IsStreaming => Phase == VirtualMicPhase.Streaming;

    public bool IsBusy =>
        Phase is VirtualMicPhase.Checking or
            VirtualMicPhase.Starting or
            VirtualMicPhase.Stopping;

    public bool CanDetect => !IsBusy && !IsStreaming;

    public bool CanStart
    {
        get
        {
            lock (_gate)
            {
                return !IsBusyLocked() &&
                       _phase != VirtualMicPhase.Streaming &&
                       _capabilities is not null &&
                       VirtualMicCapabilityParser.CanInject(
                           _capabilities) &&
                       !_host.MicMuteCovers(_targetPackage);
            }
        }
    }

    public bool CanStop =>
        Phase is VirtualMicPhase.Starting or
            VirtualMicPhase.Streaming;

    public bool CanSpeak
    {
        get
        {
            lock (_gate)
            {
                return _phase == VirtualMicPhase.Streaming &&
                       _session is not null &&
                       !_isSynthesizing &&
                       !_host.MicMuteCovers(_targetPackage);
            }
        }
    }

    public bool CanReapplyMix
    {
        get
        {
            lock (_gate)
            {
                return _phase == VirtualMicPhase.Streaming &&
                       !_isReapplyingMix &&
                       _session is not null;
            }
        }
    }

    public bool CanToggleMicIsolation
    {
        get
        {
            lock (_gate)
            {
                return !IsBusyLocked() &&
                       !_isTogglingMicIsolation;
            }
        }
    }

    public string StatusText
    {
        get
        {
            lock (_gate)
            {
                return _phase switch
                {
                    VirtualMicPhase.Idle => "尚未启动",
                    VirtualMicPhase.Checking => "正在检查兼容性",
                    VirtualMicPhase.Ready => "设备支持语音注入",
                    VirtualMicPhase.Starting => "正在准备注入",
                    VirtualMicPhase.Streaming => "语音注入已启动",
                    VirtualMicPhase.Stopping => "正在结束注入",
                    VirtualMicPhase.Failed =>
                        _lastError ?? "语音注入失败",
                    _ => "语音注入失败"
                };
            }
        }
    }

    public string RoutingText
    {
        get
        {
            lock (_gate)
            {
                return VirtualMicRoutingParser.RoutingText(
                    _routingState);
            }
        }
    }

    public string TargetUidText
    {
        get
        {
            lock (_gate)
            {
                return _capabilities?.TargetUid?.ToString() ?? "—";
            }
        }
    }

    public string CapabilitySummary
    {
        get
        {
            lock (_gate)
            {
                return BuildCapabilitySummaryLocked();
            }
        }
    }

    public IReadOnlyList<EdgeTtsVoice> Voices =>
        EdgeTtsVoiceCatalog.ChineseVoices;

    public void SetTargetPackage(string packageName)
    {
        var trimmed = packageName.Trim();
        lock (_gate)
        {
            if (string.Equals(
                    trimmed,
                    _targetPackage,
                    StringComparison.Ordinal))
            {
                return;
            }

            _targetPackage = trimmed;
            _capabilities = null;
            _capabilitiesSerial = null;
            _lastError = null;
            if (_phase is VirtualMicPhase.Ready or
                VirtualMicPhase.Failed)
            {
                _phase = VirtualMicPhase.Idle;
                _statusDetail = "填写目标应用并检测兼容性";
            }
        }

        _settings.SetVirtualMicTargetPackage(trimmed);
        Changed();
    }

    public void SetVoiceIdentifier(string voiceId)
    {
        var resolved = EdgeTtsVoiceCatalog.EdgeVoice(voiceId).Id;
        lock (_gate)
        {
            if (string.Equals(
                    resolved,
                    _selectedVoiceIdentifier,
                    StringComparison.Ordinal))
            {
                return;
            }

            _selectedVoiceIdentifier = resolved;
        }

        _settings.SetVirtualMicVoiceIdentifier(resolved);
        Changed();
    }

    public async Task DetectAsync(
        CancellationToken cancellationToken = default)
    {
        if (!CanDetect)
        {
            return;
        }

        var serial = _host.TargetSerial;
        if (serial is null)
        {
            SetFailed(
                _host.SelectedSerial is null
                    ? "请先连接设备"
                    : "设备已离线，连接后自动选择可用设备");
            return;
        }

        string packageName;
        lock (_gate)
        {
            packageName = _targetPackage.Trim();
        }

        if (packageName.Length == 0)
        {
            SetFailed("目标包名不能为空");
            return;
        }

        lock (_gate)
        {
            _phase = VirtualMicPhase.Checking;
            _lastError = null;
            _statusDetail = "正在检查系统、路由权限和目标应用";
        }

        _host.Log(
            LogLevel.Info,
            "开始检测虚拟麦克风能力",
            serial);
        Changed();

        try
        {
            var commands = VirtualMicCommandBuilder.CapabilityCommands(
                serial,
                packageName);
            var sdkText = await RunAdbAsync(
                    commands.Sdk,
                    cancellationToken)
                .ConfigureAwait(false);
            var releaseText = await RunAdbAsync(
                    commands.Release,
                    cancellationToken)
                .ConfigureAwait(false);

            var outputs = await Task.WhenAll(
                    RunAdbBestEffortAsync(
                        commands.ShellPackage,
                        cancellationToken),
                    RunAdbBestEffortAsync(
                        commands.AudioPolicy,
                        cancellationToken),
                    RunAdbBestEffortAsync(
                        commands.TargetPackage,
                        cancellationToken),
                    RunAdbBestEffortAsync(
                        commands.Id,
                        cancellationToken),
                    RunAdbBestEffortAsync(
                        commands.SubmixLib32,
                        cancellationToken),
                    RunAdbBestEffortAsync(
                        commands.SubmixLib64,
                        cancellationToken),
                    RunAdbBestEffortAsync(
                        commands.PermissionCheck,
                        cancellationToken))
                .ConfigureAwait(false);

            if (!string.Equals(
                    _host.TargetSerial,
                    serial,
                    StringComparison.Ordinal))
            {
                lock (_gate)
                {
                    _phase = VirtualMicPhase.Idle;
                    _statusDetail = "目标设备已更换，请再次检测";
                }

                Changed();
                return;
            }

            var shellDump = outputs[0];
            var policyDump = outputs[1];
            var packageDump = outputs[2];
            var idText = outputs[3];
            var submixLib32 = outputs[4];
            var submixLib64 = outputs[5];
            var permissionCheck = outputs[6];

            var sdkInt = VirtualMicCapabilityParser.ParseSdk(sdkText) ?? 0;
            var release = releaseText.Trim();
            if (release.Length == 0)
            {
                release = "未知";
            }

            var hasRouting =
                VirtualMicCapabilityParser.ShellHasModifyAudioRouting(
                    shellDump) ||
                permissionCheck.Contains(
                    "granted",
                    StringComparison.OrdinalIgnoreCase);
            var hasSubmix =
                VirtualMicCapabilityParser.HasRemoteSubmix(policyDump) ||
                submixLib32.Contains(
                    "r_submix",
                    StringComparison.OrdinalIgnoreCase) ||
                submixLib64.Contains(
                    "r_submix",
                    StringComparison.OrdinalIgnoreCase);
            var capabilities = new VirtualMicCapabilities(
                SdkInt: sdkInt,
                Release: release,
                ShellHasRouting: hasRouting,
                HasRemoteSubmix: hasSubmix,
                TargetInstalled:
                    VirtualMicCapabilityParser.TargetIsInstalled(
                        packageDump),
                TargetUid: VirtualMicCapabilityParser.ParseTargetUid(
                    packageDump),
                ShellUid: VirtualMicCapabilityParser.ParseShellUid(
                    idText));

            lock (_gate)
            {
                _capabilities = capabilities;
                _capabilitiesSerial = serial;
                _statusDetail = BuildCapabilitySummaryLocked();
            }

            if (VirtualMicCapabilityParser.CanInject(capabilities))
            {
                lock (_gate)
                {
                    _phase = VirtualMicPhase.Ready;
                }

                _host.Log(
                    LogLevel.Success,
                    "虚拟麦克风能力检测通过",
                    CapabilitySummary);
            }
            else
            {
                var reason =
                    VirtualMicCapabilityParser.CapabilityFailureReason(
                        capabilities) ??
                    "设备不满足虚拟麦克风条件";
                SetFailed(reason, updateDetail: false);
                _host.Log(
                    LogLevel.Warning,
                    "虚拟麦克风能力检测未通过",
                    CapabilitySummary);
            }
        }
        catch (Exception exception)
        {
            SetFailed(exception.Message);
            _host.Log(
                LogLevel.Error,
                "虚拟麦克风能力检测失败",
                exception.Message);
        }

        Changed();
    }

    public async Task StartAsync(
        CancellationToken cancellationToken = default)
    {
        TaskCompletionSource<bool> completion;
        CancellationTokenSource startCancellation;
        lock (_gate)
        {
            if (Volatile.Read(ref _startInProgress) != 0)
            {
                return;
            }

            completion = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            startCancellation =
                CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken);
            _startCompletion = completion;
            _startCancellation = startCancellation;
            Volatile.Write(ref _startInProgress, 1);
        }

        try
        {
            await StartCoreAsync(startCancellation.Token)
                .ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                Volatile.Write(ref _startInProgress, 0);
                if (ReferenceEquals(_startCompletion, completion))
                {
                    _startCompletion = null;
                }

                if (ReferenceEquals(
                        _startCancellation,
                        startCancellation))
                {
                    _startCancellation = null;
                }
            }

            startCancellation.Dispose();
            completion.TrySetResult(true);
        }
    }

    private async Task StartCoreAsync(
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_session is not null ||
                _phase == VirtualMicPhase.Streaming)
            {
                return;
            }
        }

        if (!CanStart)
        {
            if (_host.MicMuteCovers(TargetPackage))
            {
                SetFailed("麦克风静音中，无法启动虚拟麦克风；请先解除静音");
            }

            return;
        }

        if (_host.AdbMissing ||
            string.IsNullOrWhiteSpace(_host.Adb.BinaryPath))
        {
            SetFailed("ADB 不可用，请检查连接环境");
            return;
        }

        var serial = _host.TargetSerial;
        if (serial is null)
        {
            return;
        }

        VirtualMicCapabilities? capabilities;
        string? capabilitiesSerial;
        string packageName;
        lock (_gate)
        {
            capabilities = _capabilities;
            capabilitiesSerial = _capabilitiesSerial;
            packageName = _targetPackage.Trim();
        }

        var uid = capabilities?.TargetUid;
        if (capabilities is null || uid is null || uid <= 0)
        {
            return;
        }

        if (!string.Equals(
                capabilitiesSerial,
                serial,
                StringComparison.Ordinal))
        {
            SetFailed("设备已变化，请重新检测虚拟麦克风能力");
            return;
        }

        if (packageName.Length == 0)
        {
            SetFailed("目标包名不能为空");
            return;
        }

        if (_host.MicMuteCovers(packageName))
        {
            SetFailed("录音已静音，请在场景测试中解除");
            return;
        }

        var jarPath = VirtualMicJarPath.Resolve(_options.JarPath);
        if (jarPath is null)
        {
            SetFailed("应用内缺少 txz-vmic.jar，请重新构建应用");
            return;
        }

        if (!_host.TryAcquireBusy())
        {
            SetFailed("等待当前操作完成");
            return;
        }

        int token;
        lock (_gate)
        {
            token = ++_startToken;
            _mixGeneration++;
            _phase = VirtualMicPhase.Starting;
            _lastError = null;
            _isSynthesizing = false;
            _statusDetail = "正在连接设备端注入组件";
        }

        _host.SetVirtualMicActive(true, serial);
        _host.Log(
            LogLevel.Info,
            "开始虚拟麦克风",
            $"{serial}\n{packageName}\nUID {uid.Value}");
        Changed();

        IVirtualMicSession? session = null;
        Exception? startError = null;
        try
        {
            session = CreateSession(serial, uid.Value, jarPath);
            lock (_gate)
            {
                _session = session;
            }

            await session.StartAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            startError = exception;
        }
        finally
        {
            _host.ReleaseBusy();
        }

        if (!IsCurrentStart(session, token))
        {
            if (session is not null)
            {
                await StopWithoutThrowingAsync(session)
                    .ConfigureAwait(false);
            }

            return;
        }

        if (startError is not null)
        {
            if (session is null)
            {
                lock (_gate)
                {
                    _phase = VirtualMicPhase.Failed;
                    _lastError = startError.Message;
                    _statusDetail = startError.Message;
                }

                _host.SetVirtualMicActive(false);
                _host.Log(
                    LogLevel.Error,
                    "虚拟麦克风启动失败",
                    startError.Message);
                Changed();
            }
            else
            {
                await FailStartAsync(session, startError.Message, token)
                    .ConfigureAwait(false);
            }

            return;
        }

        _host.SetVirtualMicActive(true, serial);
        lock (_gate)
        {
            _statusDetail = "正在重启目标应用";
        }

        Changed();

        var note = string.Empty;
        string? setupFailure = null;
        if (session is not null &&
            IsCurrentStart(session, token) &&
            _host.TryAcquireBusy())
        {
            try
            {
                if (_isolateDeviceMicrophone)
                {
                    try
                    {
                        await SetDeviceMicPrivacyAsync(
                                true,
                                serial,
                                _options.IsolationRestoreTimeout,
                                cancellationToken)
                            .ConfigureAwait(false);
                        lock (_gate)
                        {
                            _micIsolationActive = true;
                        }

                        MarkMicIsolationPending(serial);
                        _micIsolationError = null;
                        _host.Log(
                            LogLevel.Info,
                            "已屏蔽设备物理麦克风",
                            serial);
                    }
                    catch (Exception exception)
                    {
                        setupFailure =
                            $"物理麦克风屏蔽失败\n{exception.Message}";
                        _micIsolationError = setupFailure;
                        _host.Log(
                            LogLevel.Error,
                            "屏蔽设备麦克风失败",
                            exception.Message);
                    }
                }

                if (setupFailure is null)
                {
                    try
                    {
                        await RestartTargetUntilStableAsync(
                                serial,
                                packageName,
                                () => !IsCurrentStart(session, token),
                                cancellationToken)
                            .ConfigureAwait(false);
                        note = "目标应用已重启";
                    }
                    catch (VirtualMicOperationCancelledException)
                    {
                    }
                    catch (OperationCanceledException) when (
                        cancellationToken.IsCancellationRequested)
                    {
                    }
                    catch (Exception exception)
                    {
                        note = $"目标应用重启失败\n{exception.Message}";
                        _host.Log(
                            LogLevel.Warning,
                            "目标应用重启失败",
                            exception.Message);
                    }
                }
            }
            finally
            {
                _host.ReleaseBusy();
            }
        }
        else if (session is not null &&
                 IsCurrentStart(session, token))
        {
            _host.Log(
                LogLevel.Warning,
                "未取得 busy，已跳过目标应用重启与物理麦克风隔离");
        }

        if (!IsCurrentStart(session, token))
        {
            if (session is not null)
            {
                await StopWithoutThrowingAsync(session)
                    .ConfigureAwait(false);
            }

            return;
        }

        if (setupFailure is not null)
        {
            await FailStartAsync(session!, setupFailure, token)
                .ConfigureAwait(false);
            return;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            await FailStartAsync(session!, "操作已取消", token)
                .ConfigureAwait(false);
            return;
        }

        lock (_gate)
        {
            _phase = VirtualMicPhase.Streaming;
            _statusDetail = note.Length > 0
                ? $"{note}\n正在检查录音来源"
                : "正在检查录音来源";
        }

        _host.Log(LogLevel.Success, "虚拟麦克风已启动", serial);
        StartRouteMonitor(session!);
        Changed();
    }

    public async Task StopAsync(
        CancellationToken cancellationToken = default)
    {
        Task? task;
        lock (_gate)
        {
            task = _stopTask;
            if (task is null)
            {
                task = PerformStopAsync(cancellationToken);
                _stopTask = task;
            }
        }

        await task!.ConfigureAwait(false);
    }

    public async Task ShutdownAndWaitAsync(
        CancellationToken cancellationToken = default)
    {
        CancellationTokenSource? startCancellation;
        Task? startCompletion;
        lock (_gate)
        {
            _startToken++;
            _mixGeneration++;
            _isSynthesizing = false;
            startCancellation = _startCancellation;
            startCompletion = _startCompletion?.Task;
        }

        startCancellation?.Cancel();
        StopRouteMonitor();
        lock (_gate)
        {
            _routingState =
                new VirtualMicRoutingState(VirtualMicRoutingKind.Unknown);
        }

        var pendingStop = _stopTask;
        if (pendingStop is not null)
        {
            await WaitWithoutThrowingAsync(
                    pendingStop,
                    _options.StopTimeout)
                .ConfigureAwait(false);
        }

        IVirtualMicSession? active;
        lock (_gate)
        {
            active = _session;
            _session = null;
        }

        if (active is not null)
        {
            await WaitWithoutThrowingAsync(
                    active.StopAsync(cancellationToken),
                    _options.StopTimeout)
                .ConfigureAwait(false);
            await DisposeWithoutThrowingAsync(active)
                .ConfigureAwait(false);
        }

        var serial = active?.Serial ?? _micIsolationPendingSerial;
        if (serial is not null)
        {
            await RestoreMicIsolationAfterStopAsync(
                    serial,
                    TimeSpan.FromSeconds(4))
                .ConfigureAwait(false);
        }

        if (startCompletion is not null)
        {
            await WaitWithoutThrowingAsync(
                    startCompletion,
                    TimeSpan.FromSeconds(2))
                .ConfigureAwait(false);
        }

        _host.SetVirtualMicActive(false);
        lock (_gate)
        {
            _phase = VirtualMicPhase.Idle;
            _statusDetail = "尚未启动";
        }

        Changed();
    }

    public async Task ReapplyMixAsync(
        CancellationToken cancellationToken = default)
    {
        if (!CanReapplyMix)
        {
            return;
        }

        IVirtualMicSession? oldSession;
        lock (_gate)
        {
            oldSession = _session;
        }

        var serial = _host.TargetSerial;
        if (oldSession is null || serial is null)
        {
            return;
        }

        string? capabilitiesSerial;
        int? uid;
        lock (_gate)
        {
            capabilitiesSerial = _capabilitiesSerial;
            uid = _capabilities?.TargetUid;
        }

        if (!string.Equals(
                serial,
                capabilitiesSerial,
                StringComparison.Ordinal))
        {
            SetLastError(
                "目标设备已变化，请重新检测虚拟麦克风能力");
            return;
        }

        if (uid is null || uid <= 0)
        {
            return;
        }

        var jarPath = VirtualMicJarPath.Resolve(_options.JarPath);
        if (jarPath is null)
        {
            SetLastError("应用内缺少 txz-vmic.jar，请重新构建应用");
            return;
        }

        if (!_host.TryAcquireBusy())
        {
            SetLastError("等待当前操作完成");
            return;
        }

        int generation;
        lock (_gate)
        {
            generation = ++_mixGeneration;
            _isReapplyingMix = true;
            _lastError = null;
            _statusDetail = "正在重新连接录音输入";
        }

        _host.Log(LogLevel.Info, "重新注册注入 mix", serial);
        Changed();

        try
        {
            await oldSession.StopAsync(cancellationToken)
                .ConfigureAwait(false);
            if (generation != _mixGeneration ||
                !ReferenceEquals(_session, oldSession))
            {
                return;
            }

            lock (_gate)
            {
                _session = null;
            }

            StopRouteMonitor();
            var newSession = CreateSession(serial, uid.Value, jarPath);
            lock (_gate)
            {
                _session = newSession;
            }

            await newSession.StartAsync(cancellationToken)
                .ConfigureAwait(false);
            if (generation != _mixGeneration ||
                !ReferenceEquals(_session, newSession))
            {
                await StopWithoutThrowingAsync(newSession)
                    .ConfigureAwait(false);
                return;
            }

            lock (_gate)
            {
                _phase = VirtualMicPhase.Streaming;
            }

            _host.SetVirtualMicActive(true, serial);
            lock (_gate)
            {
                _statusDetail = "重新选路完成，正在检查录音来源";
            }

            _host.Log(
                LogLevel.Success,
                "注入 mix 已重新注册",
                "目标应用已打开的录音会被重新选到虚拟麦克风");
            StartRouteMonitor(newSession);
        }
        catch (Exception exception)
        {
            IVirtualMicSession? active;
            lock (_gate)
            {
                active = _session;
                _session = null;
            }

            if (active is not null)
            {
                await StopWithoutThrowingAsync(active)
                    .ConfigureAwait(false);
            }

            StopRouteMonitor();
            _host.SetVirtualMicActive(false);
            lock (_gate)
            {
                _phase = VirtualMicPhase.Failed;
                _lastError = exception.Message;
                _statusDetail = exception.Message;
            }

            _host.Log(
                LogLevel.Error,
                "重新注册注入失败",
                exception.Message);
        }
        finally
        {
            lock (_gate)
            {
                _isReapplyingMix = false;
            }

            _host.ReleaseBusy();
            Changed();
        }
    }

    public async Task<bool> SpeakAsync(
        string text,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            SetLastError("语音文本不能为空");
            return false;
        }

        if (!CanSpeak)
        {
            if (_host.MicMuteCovers(TargetPackage))
            {
                SetLastError("麦克风静音中，TTS 未发送；请先解除静音");
            }

            return false;
        }

        var synthesizer = _options.SpeechSynthesizer;
        if (synthesizer is null)
        {
            SetLastError("语音合成服务不可用");
            return false;
        }

        lock (_gate)
        {
            _isSynthesizing = true;
            _lastError = null;
            _statusDetail = "正在合成语音";
        }

        Changed();
        try
        {
            var samples = await synthesizer.SynthesizePcm16Async(
                    text,
                    SelectedVoiceIdentifier,
                    cancellationToken)
                .ConfigureAwait(false);
            return EnqueuePcm(samples, samples.Length);
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
            lock (_gate)
            {
                _isSynthesizing = false;
            }

            Changed();
            return false;
        }
        catch (Exception exception)
        {
            lock (_gate)
            {
                _isSynthesizing = false;
                _lastError = $"语音合成失败\n{exception.Message}";
                _statusDetail = _lastError;
            }

            _host.Log(
                LogLevel.Error,
                "语音合成失败",
                exception.Message);
            Changed();
            return false;
        }
    }

    public bool EnqueuePcm(
        ReadOnlySpan<short> samples,
        int? sourceSampleCount = null)
    {
        IVirtualMicSession? session;
        string? error = null;
        lock (_gate)
        {
            session = _session;
            if (session is null ||
                _phase != VirtualMicPhase.Streaming)
            {
                error = "虚拟麦克风尚未启动";
            }
            else if (_host.MicMuteCovers(_targetPackage))
            {
                error = "麦克风静音中，TTS 未发送；请先解除静音";
            }
            else if (samples.Length == 0)
            {
                error = "语音服务未返回音频";
            }

            if (error is not null)
            {
                _isSynthesizing = false;
                _lastError = error;
                _statusDetail = error;
            }
        }

        if (error is not null)
        {
            Changed();
            return false;
        }

        var wrapped = new short[
            PcmLeadSamples + samples.Length + PcmTailSamples];
        samples.CopyTo(wrapped.AsSpan(PcmLeadSamples));
        session!.Enqueue(wrapped);

        var counted = Math.Max(
            0,
            Math.Min(
                sourceSampleCount ?? samples.Length,
                samples.Length));
        var seconds = counted / 48_000.0;
        lock (_gate)
        {
            _sentAudioSeconds += seconds;
            _isSynthesizing = false;
            _lastError = null;
            _statusDetail =
                $"本次注入 {seconds:0.0} 秒语音";
        }

        _host.Log(
            LogLevel.Success,
            "TTS 已送入虚拟麦克风",
            $"{counted} samples @ 48 kHz");
        Changed();
        return true;
    }

    public void SetSynthesizing(bool value)
    {
        lock (_gate)
        {
            if (_isSynthesizing == value)
            {
                return;
            }

            _isSynthesizing = value;
            if (value)
            {
                _lastError = null;
                _statusDetail = "正在合成语音";
            }
        }

        Changed();
    }

    public async Task SetIsolateDeviceMicrophoneAsync(
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        bool actualBefore;
        lock (_gate)
        {
            if (_isolateDeviceMicrophone == enabled)
            {
                return;
            }

            actualBefore = _micIsolationActive;
            _isolateDeviceMicrophone = enabled;
            _micIsolationError = null;
        }

        _settings.SetVirtualMicIsolateDeviceMicrophone(enabled);
        Changed();

        bool needsImmediate;
        lock (_gate)
        {
            needsImmediate =
                _phase == VirtualMicPhase.Streaming ||
                _micIsolationActive;
        }

        if (!needsImmediate)
        {
            return;
        }

        var serial = _host.TargetSerial ?? _micIsolationPendingSerial;
        if (serial is null)
        {
            RollbackIsolationPreference(actualBefore);
            _micIsolationError =
                "没有可用的目标设备，无法切换麦克风屏蔽";
            Changed();
            return;
        }

        if (!_host.TryAcquireBusy())
        {
            _micIsolationError = "等待当前操作完成后再试";
            Changed();
            return;
        }

        lock (_gate)
        {
            _isTogglingMicIsolation = true;
        }

        Changed();
        try
        {
            if (enabled)
            {
                await SetDeviceMicPrivacyAsync(
                        true,
                        serial,
                        _options.IsolationRestoreTimeout,
                        cancellationToken)
                    .ConfigureAwait(false);
                lock (_gate)
                {
                    _micIsolationActive = true;
                }

                MarkMicIsolationPending(serial);
                _host.Log(
                    LogLevel.Info,
                    "已屏蔽设备物理麦克风",
                    serial);
            }
            else
            {
                await SetDeviceMicPrivacyAsync(
                        false,
                        serial,
                        _options.IsolationRestoreTimeout,
                        cancellationToken)
                    .ConfigureAwait(false);
                lock (_gate)
                {
                    _micIsolationActive = false;
                }

                ClearMicIsolationPending();
                _host.Log(
                    LogLevel.Info,
                    "已恢复设备物理麦克风",
                    serial);
            }
        }
        catch (Exception exception)
        {
            RollbackIsolationPreference(actualBefore);
            _micIsolationError = enabled
                ? $"物理麦克风屏蔽失败\n{exception.Message}"
                : $"设备收音恢复失败\n{exception.Message}";
            _host.Log(
                LogLevel.Error,
                enabled
                    ? "屏蔽设备麦克风失败"
                    : "恢复物理麦克风失败",
                exception.Message);
        }
        finally
        {
            lock (_gate)
            {
                _isTogglingMicIsolation = false;
            }

            _host.ReleaseBusy();
            Changed();
        }
    }

    public async Task RestorePendingMicIsolationAsync(
        CancellationToken cancellationToken = default)
    {
        bool blocked;
        lock (_gate)
        {
            blocked = _session is not null || IsBusyLocked();
        }

        if (blocked)
        {
            return;
        }

        var serial = _micIsolationPendingSerial;
        if (serial is null)
        {
            return;
        }

        if (!_host.Devices.Any(
                device => string.Equals(
                    device.Serial,
                    serial,
                    StringComparison.Ordinal)))
        {
            _micIsolationError =
                $"上次屏蔽的物理麦克风尚未恢复；连接设备 {serial} 后再试";
            Changed();
            return;
        }

        if (_host.Busy || !_host.TryAcquireBusy())
        {
            return;
        }

        lock (_gate)
        {
            _isTogglingMicIsolation = true;
        }

        Changed();
        try
        {
            await SetDeviceMicPrivacyAsync(
                    false,
                    serial,
                    _options.IsolationRestoreTimeout,
                    cancellationToken)
                .ConfigureAwait(false);
            lock (_gate)
            {
                _micIsolationActive = false;
                _micIsolationError = null;
            }

            ClearMicIsolationPending();
            _host.Log(
                LogLevel.Info,
                "已补恢复设备物理麦克风",
                serial);
        }
        catch (Exception exception)
        {
            _micIsolationError =
                $"设备收音恢复失败\n{exception.Message}";
        }
        finally
        {
            lock (_gate)
            {
                _isTogglingMicIsolation = false;
            }

            _host.ReleaseBusy();
            Changed();
        }
    }

    public async Task RestoreMicIsolationManuallyAsync(
        CancellationToken cancellationToken = default)
    {
        if (!CanToggleMicIsolation)
        {
            return;
        }

        var serial =
            _micIsolationPendingSerial ?? _host.TargetSerial;
        if (serial is null)
        {
            _micIsolationError = "没有可用的目标设备";
            Changed();
            return;
        }

        if (!_host.Devices.Any(
                device => string.Equals(
                    device.Serial,
                    serial,
                    StringComparison.Ordinal)))
        {
            _micIsolationError = $"设备 {serial} 当前不在线";
            Changed();
            return;
        }

        if (!_host.TryAcquireBusy())
        {
            _micIsolationError = "等待当前操作完成";
            Changed();
            return;
        }

        lock (_gate)
        {
            _isTogglingMicIsolation = true;
        }

        Changed();
        try
        {
            await SetDeviceMicPrivacyAsync(
                    false,
                    serial,
                    _options.IsolationRestoreTimeout,
                    cancellationToken)
                .ConfigureAwait(false);
            lock (_gate)
            {
                _micIsolationActive = false;
                _micIsolationError = null;
            }

            ClearMicIsolationPending();
            _host.Log(
                LogLevel.Info,
                "已手动恢复设备物理麦克风",
                serial);
        }
        catch (Exception exception)
        {
            _micIsolationError =
                $"设备收音恢复失败\n{exception.Message}";
        }
        finally
        {
            lock (_gate)
            {
                _isTogglingMicIsolation = false;
            }

            _host.ReleaseBusy();
            Changed();
        }
    }

    public VirtualMicSnapshot Snapshot()
    {
        lock (_gate)
        {
            return new VirtualMicSnapshot(
                _phase,
                _phase == VirtualMicPhase.Failed ? _lastError : null,
                _targetPackage,
                _selectedVoiceIdentifier,
                _capabilities,
                _capabilitiesSerial,
                _statusDetail,
                _lastError,
                _isSynthesizing,
                false,
                _sentAudioSeconds,
                _routingState,
                VirtualMicRoutingParser.RoutingText(_routingState),
                _isReapplyingMix,
                _isolateDeviceMicrophone,
                _micIsolationActive,
                _micIsolationPendingSerial,
                _micIsolationError,
                _isTogglingMicIsolation,
                CanDetect,
                CanStart,
                CanStop,
                CanSpeak,
                CanReapplyMix,
                CanToggleMicIsolation,
                StatusText,
                TargetUidText,
                BuildCapabilitySummaryLocked());
        }
    }

    public VirtualMicSnapshot GetSnapshot()
    {
        return Snapshot();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await ShutdownAndWaitAsync().ConfigureAwait(false);
    }

    private async Task PerformStopAsync(
        CancellationToken cancellationToken)
    {
        StopRouteMonitor();
        CancellationTokenSource? startCancellation;
        lock (_gate)
        {
            _routingState =
                new VirtualMicRoutingState(VirtualMicRoutingKind.Unknown);
            _startToken++;
            _mixGeneration++;
            _isSynthesizing = false;
            _isReapplyingMix = false;
            startCancellation = _startCancellation;
        }

        startCancellation?.Cancel();
        IVirtualMicSession? session;
        lock (_gate)
        {
            session = _session;
            _session = null;
        }

        if (session is null)
        {
            _host.SetVirtualMicActive(false);
            var serial = _micIsolationPendingSerial;
            if (serial is not null &&
                (_micIsolationActive ||
                 _micIsolationPendingSerial is not null))
            {
                await RestoreMicIsolationAfterStopAsync(
                        serial,
                        _options.IsolationRestoreTimeout)
                    .ConfigureAwait(false);
            }

            lock (_gate)
            {
                _phase = VirtualMicPhase.Idle;
                _statusDetail = "尚未启动";
            }

            Changed();
            return;
        }

        lock (_gate)
        {
            _phase = VirtualMicPhase.Stopping;
            _statusDetail = "正在清理注入会话";
        }

        Changed();
        try
        {
            await session.StopAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            await RestoreMicIsolationAfterStopAsync(
                    session.Serial,
                    _options.IsolationRestoreTimeout)
                .ConfigureAwait(false);
            await DisposeWithoutThrowingAsync(session)
                .ConfigureAwait(false);
            _host.SetVirtualMicActive(false);
            lock (_gate)
            {
                _phase = VirtualMicPhase.Idle;
                _statusDetail = "注入已结束";
            }

            _host.Log(LogLevel.Info, "已停止虚拟麦克风");
            Changed();
        }
    }

    private async Task FailStartAsync(
        IVirtualMicSession session,
        string message,
        int token)
    {
        await StopWithoutThrowingAsync(session)
            .ConfigureAwait(false);
        await DisposeWithoutThrowingAsync(session)
            .ConfigureAwait(false);
        lock (_gate)
        {
            if (!IsCurrentStart(session, token))
            {
                return;
            }

            if (ReferenceEquals(_session, session))
            {
                _session = null;
            }

            _phase = VirtualMicPhase.Failed;
            _lastError = message;
            _statusDetail = message;
        }

        StopRouteMonitor();
        _host.SetVirtualMicActive(false);
        _host.Log(LogLevel.Error, "虚拟麦克风启动失败", message);
        Changed();
    }

    private async Task HandleTerminationAsync(
        IVirtualMicSession terminated,
        string message)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_session, terminated))
            {
                return;
            }

            _startToken++;
            _mixGeneration++;
            _session = null;
            _phase = VirtualMicPhase.Failed;
            _lastError = message;
            _statusDetail = message;
            _isSynthesizing = false;
        }

        StopRouteMonitor();
        _host.SetVirtualMicActive(false);
        _host.Log(LogLevel.Error, "虚拟麦克风中断", message);
        Changed();
        await StopWithoutThrowingAsync(terminated)
            .ConfigureAwait(false);
        await DisposeWithoutThrowingAsync(terminated)
            .ConfigureAwait(false);
    }

    private IVirtualMicSession CreateSession(
        string serial,
        int uid,
        string jarPath)
    {
        var options = new VirtualMicSessionOptions(
            serial,
            uid,
            _host.Adb)
        {
            JarPath = jarPath
        };
        var session = _options.SessionFactory?.Invoke(options) ??
            new VirtualMicSession(options);
        session.LogReceived += line =>
            OnSessionLog(session, line);
        session.Terminated += message =>
            _ = HandleTerminationAsync(session, message);
        return session;
    }

    private void OnSessionLog(
        IVirtualMicSession session,
        string line)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_session, session) ||
                _phase == VirtualMicPhase.Stopping)
            {
                return;
            }

            _statusDetail = line;
        }

        _host.Log(LogLevel.Info, "虚拟麦克风", line);
        Changed();
    }

    private async Task RestartTargetUntilStableAsync(
        string serial,
        string packageName,
        Func<bool> isCancelled,
        CancellationToken cancellationToken)
    {
        var attempts = Math.Max(1, _options.RestartAttempts);
        var stableSeconds = Math.Max(
            0,
            _options.StableStartSeconds);
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            ThrowIfCancelled(isCancelled, cancellationToken);
            if (attempt > 1)
            {
                lock (_gate)
                {
                    _statusDetail =
                        $"目标应用已退出，正在重试 {attempt}/{attempts}";
                }

                _host.Log(
                    LogLevel.Warning,
                    "目标应用启动后又退出",
                    $"第 {attempt} 次尝试");
                Changed();
            }

            await RunAdbAsync(
                    new[]
                    {
                        "-s",
                        serial,
                        "shell",
                        "am",
                        "force-stop",
                        packageName
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            await DelaySafelyAsync(
                    _options.RestartSettleDelay,
                    cancellationToken)
                .ConfigureAwait(false);
            ThrowIfCancelled(isCancelled, cancellationToken);

            var resolved = await RunAdbAsync(
                    new[]
                    {
                        "-s",
                        serial,
                        "shell",
                        "cmd",
                        "package",
                        "resolve-activity",
                        "--brief",
                        packageName
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            var component = resolved
                .Split(
                    new[] { '\r', '\n' },
                    StringSplitOptions.RemoveEmptyEntries |
                    StringSplitOptions.TrimEntries)
                .LastOrDefault(line => line.Contains('/'));
            if (component is null)
            {
                throw new InvalidOperationException(
                    $"cmd package resolve-activity --brief {packageName}\n" +
                    (resolved.Trim().Length > 0
                        ? resolved.Trim()
                        : "没有返回启动 Activity"));
            }

            await RunAdbAsync(
                    new[]
                    {
                        "-s",
                        serial,
                        "shell",
                        "am",
                        "start",
                        "-n",
                        component
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            var aliveSince = (DateTimeOffset?)null;
            var deadline =
                DateTimeOffset.UtcNow + _options.TargetStartupDeadline;
            while (DateTimeOffset.UtcNow < deadline)
            {
                await DelaySafelyAsync(
                        _options.TargetPollInterval,
                        cancellationToken)
                    .ConfigureAwait(false);
                ThrowIfCancelled(isCancelled, cancellationToken);
                if (await TargetIsAliveAsync(
                            serial,
                            packageName,
                            cancellationToken)
                        .ConfigureAwait(false))
                {
                    aliveSince ??= DateTimeOffset.UtcNow;
                    if (DateTimeOffset.UtcNow - aliveSince.Value >=
                        TimeSpan.FromSeconds(stableSeconds))
                    {
                        return;
                    }
                }
                else
                {
                    aliveSince = null;
                }
            }
        }

        throw new InvalidOperationException(
            "目标应用启动后反复崩溃（InitVocabCompiler / MDS 初始化），请稍后重试");
    }

    private async Task<bool> TargetIsAliveAsync(
        string serial,
        string packageName,
        CancellationToken cancellationToken)
    {
        try
        {
            var output = await _host.Adb.RunAsync(
                    new[]
                    {
                        "-s",
                        serial,
                        "shell",
                        "ps",
                        "-A",
                        "-o",
                        "PID,NAME"
                    },
                    TimeSpan.FromSeconds(10),
                    cancellationToken)
                .ConfigureAwait(false);
            if (!output.IsSuccess)
            {
                return false;
            }

            return output.StdoutText
                .Split(
                    new[] { '\r', '\n' },
                    StringSplitOptions.RemoveEmptyEntries)
                .Any(line =>
                {
                    var tokens = line
                        .Trim()
                        .Split(
                            new[] { ' ', '\t' },
                            StringSplitOptions.RemoveEmptyEntries);
                    return tokens.Length > 0 &&
                           string.Equals(
                               tokens[^1],
                               packageName,
                               StringComparison.Ordinal);
                });
        }
        catch
        {
            return false;
        }
    }

    private void StartRouteMonitor(IVirtualMicSession session)
    {
        StopRouteMonitor();
        int generation;
        CancellationTokenSource cancellation;
        lock (_gate)
        {
            _routingState =
                new VirtualMicRoutingState(VirtualMicRoutingKind.Unknown);
            generation = _routeGeneration;
            cancellation = new CancellationTokenSource();
            _routeCancellation = cancellation;
        }

        _ = MonitorRouteAsync(
            session,
            generation,
            cancellation.Token);
    }

    private async Task MonitorRouteAsync(
        IVirtualMicSession session,
        int generation,
        CancellationToken cancellationToken)
    {
        var first = true;
        string? lastKey = null;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await DelaySafelyAsync(
                        first
                            ? _options.RouteFirstDelay
                            : _options.RoutePollInterval,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (generation != _routeGeneration ||
                    !ReferenceEquals(_session, session))
                {
                    return;
                }

                IReadOnlyList<VirtualMicRecord> records;
                try
                {
                    records = await session.RecordRoutingAsync(
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch
                {
                    records = Array.Empty<VirtualMicRecord>();
                }

                if (generation != _routeGeneration ||
                    !ReferenceEquals(_session, session))
                {
                    return;
                }

                var state =
                    VirtualMicRoutingParser.StateFromRecords(records);
                var key = RoutingKey(state);
                if (!string.Equals(key, lastKey, StringComparison.Ordinal))
                {
                    lastKey = key;
                    lock (_gate)
                    {
                        _routingState = state;
                        _statusDetail =
                            VirtualMicRoutingParser.RoutingText(state);
                    }

                    LogRoutingTransition(state, records);
                    Changed();
                }

                first = false;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
        }
    }

    private void StopRouteMonitor()
    {
        lock (_gate)
        {
            _routeGeneration++;
            _routeCancellation?.Cancel();
            _routeCancellation?.Dispose();
            _routeCancellation = null;
        }
    }

    private void LogRoutingTransition(
        VirtualMicRoutingState state,
        IReadOnlyList<VirtualMicRecord> records)
    {
        var sessions = string.Join(
            "\n",
            records.Select(record =>
                $"session {record.Session} " +
                $"{VirtualMicRoutingParser.RecordDeviceName(record)} " +
                $"{record.State}"));
        switch (state.Kind)
        {
            case VirtualMicRoutingKind.Unknown:
                return;
            case VirtualMicRoutingKind.NoRecord:
                _host.Log(
                    LogLevel.Info,
                    "目标应用还没有打开录音",
                    "让语音助手进入录音/唤醒状态后会自动走虚拟麦克风");
                return;
            case VirtualMicRoutingKind.Physical:
                _host.Log(
                    LogLevel.Warning,
                    "目标应用录音仍在物理麦克风上",
                    $"{sessions}\n可在语音注入中重新选路");
                return;
            case VirtualMicRoutingKind.Submix:
                _host.Log(
                    state.Active ? LogLevel.Success : LogLevel.Info,
                    state.Active
                        ? "录音已走虚拟麦克风"
                        : "录音已选到虚拟麦克风，等待开始采集",
                    sessions);
                return;
        }
    }

    private async Task SetDeviceMicPrivacyAsync(
        bool enabled,
        string serial,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var args = VirtualMicCommandBuilder.SensorPrivacyArgs(
            serial,
            enabled);
        if (args.Length == 0)
        {
            throw new InvalidOperationException("目标设备 serial 为空");
        }

        var output = await _host.Adb.RunAsync(
                args,
                timeout,
                cancellationToken)
            .ConfigureAwait(false);
        var lower = output.Combined.ToLowerInvariant();
        var unsupported =
            lower.Contains("unknown command", StringComparison.Ordinal) ||
            lower.Contains("not supported", StringComparison.Ordinal) ||
            lower.Contains("unsupported", StringComparison.Ordinal);
        if (!output.IsSuccess ||
            AdbOutputIndicatesFailure(output.Combined) ||
            unsupported)
        {
            throw new InvalidOperationException(
                $"sensor_privacy {(enabled ? "enable" : "disable")} 失败\n" +
                (output.Combined.Length > 0
                    ? output.Combined
                    : $"adb exit {output.ExitCode}"));
        }
    }

    private async Task RestoreMicIsolationAfterStopAsync(
        string serial,
        TimeSpan timeout)
    {
        lock (_gate)
        {
            if (!_micIsolationActive)
            {
                return;
            }
        }

        try
        {
            await SetDeviceMicPrivacyAsync(
                    enabled: false,
                    serial,
                    timeout,
                    CancellationToken.None)
                .ConfigureAwait(false);
            lock (_gate)
            {
                _micIsolationActive = false;
                _micIsolationError = null;
            }

            ClearMicIsolationPending();
        }
        catch (Exception exception)
        {
            _micIsolationError =
                $"设备收音恢复失败\n{exception.Message}";
        }
    }

    private void MarkMicIsolationPending(string serial)
    {
        _micIsolationPendingSerial = serial;
        _settings.SetVirtualMicMicIsolationPendingSerial(serial);
    }

    private void ClearMicIsolationPending()
    {
        _micIsolationPendingSerial = null;
        _settings.SetVirtualMicMicIsolationPendingSerial(null);
    }

    private void RollbackIsolationPreference(bool value)
    {
        _isolateDeviceMicrophone = value;
        _settings.SetVirtualMicIsolateDeviceMicrophone(value);
    }

    private void SetFailed(
        string message,
        bool updateDetail = true)
    {
        lock (_gate)
        {
            _phase = VirtualMicPhase.Failed;
            _lastError = message;
            if (updateDetail)
            {
                _statusDetail = message;
            }
        }

        Changed();
    }

    private void SetLastError(string message)
    {
        lock (_gate)
        {
            _lastError = message;
            _statusDetail = message;
        }

        Changed();
    }

    private async Task<string> RunAdbAsync(
        IReadOnlyList<string> args,
        CancellationToken cancellationToken)
    {
        var output = await _host.Adb.RunAsync(
                args,
                TimeSpan.FromSeconds(20),
                cancellationToken)
            .ConfigureAwait(false);
        if (!output.IsSuccess)
        {
            throw new InvalidOperationException(
                $"{_host.Adb.Display(args)}\n" +
                (output.Combined.Length > 0
                    ? output.Combined
                    : $"adb exit {output.ExitCode}"));
        }

        return output.StdoutText;
    }

    private async Task<string> RunAdbBestEffortAsync(
        IReadOnlyList<string> args,
        CancellationToken cancellationToken)
    {
        try
        {
            var output = await _host.Adb.RunAsync(
                    args,
                    TimeSpan.FromSeconds(20),
                    cancellationToken)
                .ConfigureAwait(false);
            return output.IsSuccess ? output.StdoutText : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private string BuildCapabilitySummaryLocked()
    {
        var capabilities = _capabilities;
        if (capabilities is null)
        {
            return "尚无检测结果";
        }

        var lines = new List<string>
        {
            $"Android {capabilities.Release}（SDK {capabilities.SdkInt}）",
            capabilities.ShellHasRouting
                ? "路由权限  MODIFY_AUDIO_ROUTING ✓"
                : "路由权限  MODIFY_AUDIO_ROUTING ✗",
            capabilities.HasRemoteSubmix
                ? "音频模块  remote submix ✓"
                : "音频模块  remote submix ✗",
            capabilities.TargetInstalled
                ? "应用安装  已安装 ✓"
                : "应用安装  未找到 ✗"
        };
        if (capabilities.TargetUid is not null)
        {
            lines.Add($"应用 UID  {capabilities.TargetUid}");
        }

        if (capabilities.ShellUid is not null)
        {
            lines.Add(
                capabilities.ShellUid == 0
                    ? "当前 adb shell 是 root（本功能不要求 root）"
                    : $"Shell UID  {capabilities.ShellUid}");
        }

        var reason =
            VirtualMicCapabilityParser.CapabilityFailureReason(
                capabilities);
        if (reason is not null)
        {
            lines.Add($"无法启动\n{reason}");
        }

        return string.Join("\n", lines);
    }

    private bool IsCurrentStart(
        IVirtualMicSession? session,
        int token)
    {
        lock (_gate)
        {
            return token == _startToken &&
                   ReferenceEquals(_session, session);
        }
    }

    private bool IsBusyLocked()
    {
        return _phase is VirtualMicPhase.Checking or
            VirtualMicPhase.Starting or
            VirtualMicPhase.Stopping;
    }

    private void Changed()
    {
        try
        {
            SnapshotChanged?.Invoke(Snapshot());
        }
        catch
        {
        }

        try
        {
            _host.Changed();
        }
        catch
        {
        }
    }

    private static void ThrowIfCancelled(
        Func<bool> isCancelled,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (isCancelled())
        {
            throw new VirtualMicOperationCancelledException();
        }
    }

    private static async Task DelaySafelyAsync(
        TimeSpan delay,
        CancellationToken cancellationToken)
    {
        if (delay <= TimeSpan.Zero)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Yield();
            return;
        }

        await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
    }

    private static string RoutingKey(VirtualMicRoutingState state)
    {
        return state.Kind switch
        {
            VirtualMicRoutingKind.Unknown or
                VirtualMicRoutingKind.NoRecord => state.Kind.ToString(),
            VirtualMicRoutingKind.Physical =>
                $"{state.Kind}:{state.Device}",
            VirtualMicRoutingKind.Submix =>
                $"{state.Kind}:{state.Device}:{state.Active}",
            _ => state.Kind.ToString()
        };
    }

    private static bool AdbOutputIndicatesFailure(string output)
    {
        var lower = output.ToLowerInvariant();
        if (lower.Length == 0)
        {
            return false;
        }

        return lower.Contains("error:", StringComparison.Ordinal) ||
               lower.Contains("exception", StringComparison.Ordinal) ||
               lower.Contains("failed", StringComparison.Ordinal) ||
               lower.Contains("cannot connect", StringComparison.Ordinal) ||
               lower.Contains("unable to connect", StringComparison.Ordinal) ||
               lower.Contains("no devices/emulators found", StringComparison.Ordinal);
    }

    private static async Task StopWithoutThrowingAsync(
        IVirtualMicSession session)
    {
        try
        {
            await session.StopAsync(CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch
        {
        }
    }

    private static async Task DisposeWithoutThrowingAsync(
        IVirtualMicSession session)
    {
        try
        {
            await session.DisposeAsync().AsTask().ConfigureAwait(false);
        }
        catch
        {
        }
    }

    private static async Task WaitWithoutThrowingAsync(
        Task task,
        TimeSpan timeout)
    {
        try
        {
            await task.WaitAsync(timeout).ConfigureAwait(false);
        }
        catch
        {
        }
    }
}
