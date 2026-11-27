using TXZRemote.Core.Domain;
using TXZRemote.Media.Scrcpy;

namespace TXZRemote.Media.Mirror;

public sealed class MirrorController : IAsyncDisposable
{
    private const int MaxCachedGopBytes = 12 * 1024 * 1024;

    private readonly IMirrorHost _host;
    private readonly MirrorControllerOptions _options;
    private readonly object _gate = new();

    private MirrorPhase _phase = MirrorPhase.Idle;
    private string? _phaseMessage;
    private bool _controlEnabled;
    private bool _firstFrameReceived;
    private VideoSize? _videoSize;
    private string _statusDetail = string.Empty;
    private IScrcpySession? _session;
    private string? _sessionSerial;
    private byte[]? _configPayload;
    private List<MirrorVideoPacket> _gopPackets = new();
    private int _gopBytes;
    private Task? _startTask;
    private Task? _stopTask;
    private int _generation;
    private bool _stopRequested;
    private bool _restartAfterStop;
    private bool _holdsSetupBusy;
    private bool _everReceivedFrame;
    private bool _disposed;

    public MirrorController(
        IMirrorHost host,
        MirrorControllerOptions? options = null)
    {
        _host = host;
        _options = options ?? new MirrorControllerOptions();
        _controlEnabled =
            _options.ControlEnabled ??
            host.MirrorControlPreference;
    }

    public event Action<MirrorSnapshot>? SnapshotChanged;

    public event Action<MirrorVideoPacket>? VideoPacketReceived;

    public MirrorPhase Phase
    {
        get
        {
            lock (_gate)
            {
                return _phase;
            }
        }
    }

    public bool ControlEnabled
    {
        get
        {
            lock (_gate)
            {
                return _controlEnabled;
            }
        }
    }

    public bool FirstFrameReceived
    {
        get
        {
            lock (_gate)
            {
                return _firstFrameReceived;
            }
        }
    }

    public VideoSize? VideoSize
    {
        get
        {
            lock (_gate)
            {
                return _videoSize;
            }
        }
    }

    public bool IsRunning =>
        Phase is MirrorPhase.Starting or
            MirrorPhase.WaitingForVideo or
            MirrorPhase.Streaming or
            MirrorPhase.Stopping;

    public bool IsControlActive =>
        ControlEnabled &&
        Phase == MirrorPhase.Streaming &&
        _session is not null;

    public bool CanStart =>
        Phase is MirrorPhase.Idle or MirrorPhase.Failed;

    public bool CanStop =>
        Phase is MirrorPhase.Starting or
            MirrorPhase.WaitingForVideo or
            MirrorPhase.Streaming;

    public bool CanChangeControlMode =>
        Phase is not MirrorPhase.Starting and not MirrorPhase.Stopping;

    public string StatusText
    {
        get
        {
            lock (_gate)
            {
                return _phase switch
                {
                    MirrorPhase.Idle => "尚未连接画面",
                    MirrorPhase.Starting => "正在准备投屏",
                    MirrorPhase.WaitingForVideo => "通道已就绪，等待画面",
                    MirrorPhase.Streaming when _controlEnabled =>
                        "画面已连接，可操作设备",
                    MirrorPhase.Streaming => "画面已连接，仅查看",
                    MirrorPhase.Stopping => "正在结束投屏",
                    MirrorPhase.Failed => _phaseMessage ?? "投屏失败",
                    _ => "投屏失败"
                };
            }
        }
    }

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        Task? task;
        lock (_gate)
        {
            if (_disposed)
            {
                return Task.CompletedTask;
            }

            if (_startTask is not null)
            {
                if (!_startTask.IsCompleted)
                {
                    return _startTask;
                }

                _startTask = null;
            }

            if (!CanStart)
            {
                return Task.CompletedTask;
            }

            task = PerformStartAsync(cancellationToken);
            _startTask = task;
        }

        _ = ObserveStartTaskAsync(task!);
        return task;
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        Task? task;
        lock (_gate)
        {
            if (_stopTask is not null)
            {
                if (!_stopTask.IsCompleted)
                {
                    return _stopTask;
                }

                _stopTask = null;
            }

            task = PerformStopAsync(cancellationToken);
            _stopTask = task;
        }

        _ = ObserveStopTaskAsync(task!);
        return task;
    }

    public async Task<bool> StopAndWaitAsync(
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _restartAfterStop = false;
        }

        var stop = StopAsync(cancellationToken);
        var limit = timeout ?? TimeSpan.FromSeconds(15);
        var completed = await Task.WhenAny(
                stop,
                Task.Delay(limit, cancellationToken))
            .ConfigureAwait(false);
        return completed == stop;
    }

    public async Task ShutdownAndWaitAsync(
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _restartAfterStop = false;
            _generation++;
        }

        var startTask = _startTask;
        if (startTask is not null)
        {
            await WaitWithoutThrowingAsync(
                    startTask,
                    TimeSpan.FromSeconds(15))
                .ConfigureAwait(false);
        }

        var stopTask = _stopTask;
        if (stopTask is not null)
        {
            await WaitWithoutThrowingAsync(
                    stopTask,
                    TimeSpan.FromSeconds(15))
                .ConfigureAwait(false);
        }

        IScrcpySession? active;
        lock (_gate)
        {
            active = _session;
            _session = null;
            _sessionSerial = null;
        }

        if (active is not null)
        {
            await WaitWithoutThrowingAsync(
                    active.StopAsync(CancellationToken.None),
                    TimeSpan.FromSeconds(15))
                .ConfigureAwait(false);
            await DisposeWithoutThrowingAsync(
                    active,
                    TimeSpan.FromSeconds(15))
                .ConfigureAwait(false);
        }

        ReleaseSetupBusy();
        _host.SetScreenMirrorActive(false);
        lock (_gate)
        {
            _phase = MirrorPhase.Idle;
            _phaseMessage = null;
            _statusDetail = string.Empty;
            _firstFrameReceived = false;
            _videoSize = null;
            _configPayload = null;
            ResetGopCacheLocked();
            _stopRequested = false;
        }

        Changed();
    }

    public async Task SetControlEnabledAsync(
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        if (!CanChangeControlMode || enabled == ControlEnabled)
        {
            return;
        }

        lock (_gate)
        {
            _controlEnabled = enabled;
        }

        _host.SetMirrorControlPreference(enabled);
        _host.Log(
            LogLevel.Info,
            enabled ? "投屏控制已开启" : "投屏已切换为只读",
            Phase is MirrorPhase.Streaming or MirrorPhase.WaitingForVideo
                ? "正在重启投屏以应用控制模式"
                : null);
        Changed();

        if (Phase is MirrorPhase.Streaming or MirrorPhase.WaitingForVideo)
        {
            lock (_gate)
            {
                _restartAfterStop = true;
            }

            await StopAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public void ReportFirstFrame()
    {
        lock (_gate)
        {
            if (_session is null ||
                _phase is not MirrorPhase.WaitingForVideo and
                    not MirrorPhase.Starting)
            {
                return;
            }

            _firstFrameReceived = true;
            _everReceivedFrame = true;
            _phase = MirrorPhase.Streaming;
            _statusDetail = _controlEnabled
                ? "键鼠输入将发送到设备"
                : "设备画面已同步";
        }

        Changed();
    }

    public bool SendControl(ReadOnlyMemory<byte> data)
    {
        if (!IsControlActive)
        {
            return false;
        }

        return _session?.SendControl(data) ?? false;
    }

    public MirrorCache GetCache()
    {
        lock (_gate)
        {
            return new MirrorCache(
                _videoSize,
                _configPayload is null
                    ? null
                    : (byte[])_configPayload.Clone(),
                CopyPackets(_gopPackets),
                _controlEnabled,
                _session is null ? null : _sessionSerial);
        }
    }

    public MirrorSnapshot Snapshot()
    {
        lock (_gate)
        {
            return new MirrorSnapshot(
                _phase,
                _phase == MirrorPhase.Failed ? _phaseMessage : null,
                _controlEnabled,
                _firstFrameReceived,
                _videoSize,
                StatusText,
                _statusDetail,
                CanStart,
                CanStop,
                CanChangeControlMode,
                _phase == MirrorPhase.Failed ||
                (_phase == MirrorPhase.Idle && _everReceivedFrame));
        }
    }

    public MirrorSnapshot GetSnapshot()
    {
        return Snapshot();
    }

    public ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return ValueTask.CompletedTask;
        }

        _disposed = true;
        return new ValueTask(ShutdownAndWaitAsync());
    }

    private async Task PerformStartAsync(
        CancellationToken cancellationToken)
    {
        var serial = _host.TargetSerial;
        if (serial is null)
        {
            Fail(
                _host.SelectedSerial is null
                    ? "请先连接设备"
                    : "设备已离线，连接后自动选择可用设备");
            return;
        }

        if (!_host.TryAcquireBusy())
        {
            Fail("等待当前操作完成");
            return;
        }

        _holdsSetupBusy = true;
        int generation;
        lock (_gate)
        {
            generation = ++_generation;
            _stopRequested = false;
            _restartAfterStop = false;
            _firstFrameReceived = false;
            _videoSize = null;
            _configPayload = null;
            ResetGopCacheLocked();
            _statusDetail = "正在准备设备端组件";
            _phase = MirrorPhase.Starting;
            _phaseMessage = null;
            _sessionSerial = serial;
        }

        _host.SetScreenMirrorActive(true, serial);
        _host.Log(
            LogLevel.Info,
            "开始屏幕投屏",
            $"{serial}\n{(_controlEnabled ? "允许控制" : "只读")}");
        Changed();

        IScrcpySession? session = null;
        Exception? startError = null;
        try
        {
            session = CreateSession(serial);
            var shouldStart = false;
            lock (_gate)
            {
                if (!_stopRequested && generation == _generation)
                {
                    _session = session;
                    shouldStart = true;
                }
            }

            if (!shouldStart)
            {
                _host.SetScreenMirrorActive(false);
                await session.StopAsync(CancellationToken.None)
                    .ConfigureAwait(false);
                return;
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
            ReleaseSetupBusy();
        }

        if (generation != _generation ||
            _stopRequested ||
            !ReferenceEquals(_session, session))
        {
            if (session is not null &&
                !ReferenceEquals(_session, session))
            {
                await session.StopAsync(CancellationToken.None)
                    .ConfigureAwait(false);
            }

            return;
        }

        if (startError is not null)
        {
            lock (_gate)
            {
                _session = null;
                _sessionSerial = null;
            }

            _host.SetScreenMirrorActive(false);
            if (session is not null)
            {
                await DisposeWithoutThrowingAsync(
                        session,
                        TimeSpan.FromSeconds(15))
                    .ConfigureAwait(false);
            }

            lock (_gate)
            {
                _phase = MirrorPhase.Failed;
                _phaseMessage = startError.Message;
                _statusDetail = _phaseMessage;
            }

            _host.Log(
                LogLevel.Error,
                "屏幕投屏启动失败",
                _phaseMessage);
            Changed();
            return;
        }

        lock (_gate)
        {
            if (_phase == MirrorPhase.Starting &&
                !_firstFrameReceived)
            {
                _phase = MirrorPhase.WaitingForVideo;
                _statusDetail = "正在解码设备画面";
            }
        }

        Changed();
    }

    private async Task PerformStopAsync(
        CancellationToken cancellationToken)
    {
        MirrorPhase previousPhase;
        IScrcpySession? session;
        lock (_gate)
        {
            previousPhase = _phase;
            _stopRequested = true;
            _generation++;
            session = _session;
        }

        if (previousPhase is MirrorPhase.Idle or MirrorPhase.Failed)
        {
            _host.SetScreenMirrorActive(false);
            lock (_gate)
            {
                _sessionSerial = null;
            }

            if (previousPhase == MirrorPhase.Failed)
            {
                FinishStopped();
            }

            return;
        }

        lock (_gate)
        {
            _phase = MirrorPhase.Stopping;
            _statusDetail = previousPhase == MirrorPhase.Starting
                ? "正在取消连接"
                : "正在清理投屏会话";
            _session = null;
            _sessionSerial = null;
        }

        Changed();
        try
        {
            if (session is not null)
            {
                await session.StopAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            ReleaseSetupBusy();
            _host.SetScreenMirrorActive(false);
            FinishStopped();
        }

        bool restart;
        lock (_gate)
        {
            restart = _restartAfterStop;
            _restartAfterStop = false;
        }

        if (restart && !_disposed)
        {
            await StartAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    private IScrcpySession CreateSession(string serial)
    {
        var options = new ScrcpySessionOptions(
            serial,
            _controlEnabled,
            _host.Adb)
        {
            ServerPath = _options.ServerPath,
            MaxSize = _options.MaxSize ?? 1920,
            MaxFps = _options.MaxFps ?? 60,
            BitRate = _options.BitRate ?? 8_000_000
        };

        var session = _options.SessionFactory?.Invoke(options) ??
            new ScrcpySession(options);
        session.VideoPacketReceived += packet =>
            OnSessionVideoPacket(session, packet);
        session.SessionSizeChanged += size =>
            OnSessionSizeChanged(session, size);
        session.StateChanged += message =>
            OnSessionStateChanged(session, message);
        session.LogReceived += message =>
            OnSessionLog(session, message);
        session.Terminated += message =>
            _ = HandleTerminationAsync(session, message);
        return session;
    }

    private void OnSessionVideoPacket(
        IScrcpySession session,
        MirrorVideoPacket packet)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_session, session))
            {
                return;
            }

            if (packet.IsConfig)
            {
                _configPayload = packet.Payload.Span.ToArray();
            }

            if (!packet.IsConfig)
            {
                if (packet.IsKeyFrame)
                {
                    _gopPackets = new List<MirrorVideoPacket>();
                    _gopBytes = 0;
                }

                if (_gopPackets.Count > 0 || packet.IsKeyFrame)
                {
                    _gopPackets.Add(ClonePacket(packet));
                    _gopBytes += packet.Payload.Length;
                    if (_gopBytes > MaxCachedGopBytes)
                    {
                        ResetGopCacheLocked();
                    }
                }
            }
        }

        try
        {
            VideoPacketReceived?.Invoke(packet);
        }
        catch (Exception exception)
        {
            _host.Log(
                LogLevel.Warning,
                "投屏",
                $"视频包事件失败\n{exception.Message}");
        }
    }

    private void OnSessionSizeChanged(
        IScrcpySession session,
        VideoSize size)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_session, session))
            {
                return;
            }

            _videoSize = size;
        }

        Changed();
    }

    private void OnSessionStateChanged(
        IScrcpySession session,
        string message)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_session, session))
            {
                return;
            }

            _statusDetail = message;
        }

        Changed();
    }

    private void OnSessionLog(IScrcpySession session, string message)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_session, session))
            {
                return;
            }
        }

        _host.Log(LogLevel.Warning, "投屏", message);
    }

    private async Task HandleTerminationAsync(
        IScrcpySession terminated,
        string message)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_session, terminated) ||
                _phase == MirrorPhase.Stopping ||
                _stopRequested)
            {
                return;
            }

            _generation++;
            _session = null;
            _sessionSerial = null;
            _firstFrameReceived = false;
            _videoSize = null;
            _configPayload = null;
            ResetGopCacheLocked();
            _phase = MirrorPhase.Failed;
            _phaseMessage = string.IsNullOrEmpty(message)
                ? "设备端投屏服务已结束"
                : message;
            _statusDetail = _phaseMessage;
        }

        ReleaseSetupBusy();
        _host.SetScreenMirrorActive(false);
        _host.Log(
            LogLevel.Error,
            "屏幕投屏已结束",
            message);
        Changed();
        await WaitWithoutThrowingAsync(
                terminated.StopAsync(CancellationToken.None),
                TimeSpan.FromSeconds(15))
            .ConfigureAwait(false);
        await DisposeWithoutThrowingAsync(
                terminated,
                TimeSpan.FromSeconds(15))
            .ConfigureAwait(false);
    }

    private void FinishStopped()
    {
        lock (_gate)
        {
            _firstFrameReceived = false;
            _videoSize = null;
            _configPayload = null;
            ResetGopCacheLocked();
            _phase = MirrorPhase.Idle;
            _phaseMessage = null;
            _statusDetail = string.Empty;
            _stopRequested = false;
            _sessionSerial = null;
        }

        _host.Log(LogLevel.Info, "已停止屏幕投屏");
        Changed();
    }

    private void Fail(string message)
    {
        lock (_gate)
        {
            _phase = MirrorPhase.Failed;
            _phaseMessage = message;
            _statusDetail = message;
        }

        _host.Log(LogLevel.Error, "屏幕投屏失败", message);
        Changed();
    }

    private void ReleaseSetupBusy()
    {
        lock (_gate)
        {
            if (!_holdsSetupBusy)
            {
                return;
            }

            _holdsSetupBusy = false;
        }

        _host.ReleaseBusy();
    }

    private void ResetGopCacheLocked()
    {
        _gopPackets = new List<MirrorVideoPacket>();
        _gopBytes = 0;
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
    }

    private async Task ObserveStartTaskAsync(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch
        {
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_startTask, task))
                {
                    _startTask = null;
                }
            }
        }
    }

    private async Task ObserveStopTaskAsync(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch
        {
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_stopTask, task))
                {
                    _stopTask = null;
                }
            }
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

    private static async Task DisposeWithoutThrowingAsync(
        IAsyncDisposable disposable,
        TimeSpan timeout)
    {
        Task disposal;
        try
        {
            disposal = disposable.DisposeAsync().AsTask();
        }
        catch
        {
            return;
        }

        await WaitWithoutThrowingAsync(disposal, timeout)
            .ConfigureAwait(false);
    }

    private static MirrorVideoPacket ClonePacket(MirrorVideoPacket packet)
    {
        return packet with { Payload = packet.Payload.Span.ToArray() };
    }

    private static IReadOnlyList<MirrorVideoPacket> CopyPackets(
        IReadOnlyList<MirrorVideoPacket> packets)
    {
        return packets.Select(ClonePacket).ToArray();
    }
}
