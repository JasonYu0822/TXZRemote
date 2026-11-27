using System.Globalization;
using TXZRemote.Core.Abstractions;
using TXZRemote.Core.Domain;
using TXZRemote.Core.VirtualMic;
using TXZRemote.Media.Audio;

namespace TXZRemote.Media.VirtualMic;

public sealed class VirtualMicSession : IVirtualMicSession
{
    private const string ReadyLine = "TXZ_VMIC_READY";
    private const string PidPrefix = "TXZ_VMIC_PID=";

    private readonly VirtualMicSessionOptions _options;
    private readonly IAdbRunner _adb;
    private readonly IVirtualMicProcessLauncher _processLauncher;
    private readonly IVirtualMicConnector _connector;
    private readonly string? _jarPath;
    private readonly string _sessionId;
    private readonly object _gate = new();
    private readonly CancellationTokenSource _lifetime = new();

    private IVirtualMicProcess? _serverProcess;
    private IVirtualMicSocket? _socket;
    private PcmStreamer? _streamer;
    private int? _forwardedPort;
    private int? _remotePid;
    private Task? _cleanupTask;
    private Task? _streamFailureTask;
    private TaskCompletionSource<bool>? _startCompletion;
    private int _started;
    private int _startInProgress;
    private int _stopped;
    private int _serverExited;
    private int _ready;
    private int _terminatedNotified;

    public VirtualMicSession(VirtualMicSessionOptions options)
    {
        _options = options;
        _adb = options.Adb;
        _processLauncher =
            options.ProcessLauncher ?? new ProcessVirtualMicProcessLauncher();
        _connector = options.Connector ?? new TcpVirtualMicConnector();
        _jarPath = VirtualMicJarPath.Resolve(options.JarPath);
        _sessionId = Guid.NewGuid()
            .ToString("N")[..12]
            .ToLowerInvariant();
    }

    public string Serial => _options.Serial;

    public int TargetUid => _options.TargetUid;

    public bool IsRunning =>
        Volatile.Read(ref _started) != 0 &&
        Volatile.Read(ref _stopped) == 0;

    public bool IsReady =>
        Volatile.Read(ref _ready) != 0 &&
        Volatile.Read(ref _stopped) == 0;

    public int? ForwardedPort
    {
        get
        {
            lock (_gate)
            {
                return _forwardedPort;
            }
        }
    }

    public int? RemotePid
    {
        get
        {
            lock (_gate)
            {
                return _remotePid;
            }
        }
    }

    public string RemoteJarPath =>
        $"/data/local/tmp/txz-vmic-{_sessionId}.jar";

    public string RemotePidPath =>
        $"/data/local/tmp/txz-vmic-{_sessionId}.pid";

    public string SocketName => $"txz_vmic_{_sessionId}";

    public event Action<string>? LogReceived;

    public event Action<string>? Terminated;

    public event Action<long>? FramesSent;

    public async Task StartAsync(
        CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _stopped) != 0)
        {
            throw new VirtualMicSessionException(
                VirtualMicSessionErrorKind.Stopped,
                "虚拟麦克风会话已经停止");
        }

        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            throw new VirtualMicSessionException(
                VirtualMicSessionErrorKind.Socket,
                "虚拟麦克风会话已经开始");
        }

        if (_jarPath is null)
        {
            throw new VirtualMicSessionException(
                VirtualMicSessionErrorKind.HelperMissing,
                "缺少注入组件 txz-vmic.jar，请重新构建应用");
        }

        if (TargetUid <= 0)
        {
            throw new VirtualMicSessionException(
                VirtualMicSessionErrorKind.CommandFailed,
                "目标应用 UID 无效");
        }

        if (string.IsNullOrWhiteSpace(Serial))
        {
            throw new VirtualMicSessionException(
                VirtualMicSessionErrorKind.CommandFailed,
                "目标设备 serial 为空");
        }

        var startCompletion = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (Volatile.Read(ref _stopped) != 0)
            {
                startCompletion.TrySetResult(true);
                throw new VirtualMicSessionException(
                    VirtualMicSessionErrorKind.Stopped,
                    "虚拟麦克风会话已经停止");
            }

            _startCompletion = startCompletion;
            Volatile.Write(ref _startInProgress, 1);
        }

        int? createdPort = null;
        try
        {
            using var startLifetime =
                CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken,
                    _lifetime.Token);
            var startToken = startLifetime.Token;
            await RunAdbAsync(
                    new[]
                    {
                        "push",
                        _jarPath,
                        RemoteJarPath
                    },
                    _options.PushTimeout,
                    startToken)
                .ConfigureAwait(false);
            EnsureNotStopped();

            var forward = await RunAdbAsync(
                    new[]
                    {
                        "forward",
                        "tcp:0",
                        $"localabstract:{SocketName}"
                    },
                    _options.ForwardTimeout,
                    startToken)
                .ConfigureAwait(false);
            EnsureNotStopped();
            var portText = forward.Trim();
            if (!int.TryParse(
                    portText,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var port) ||
                port < 1 ||
                port > 65_535)
            {
                throw new VirtualMicSessionException(
                    VirtualMicSessionErrorKind.InvalidForwardPort,
                    $"转发端口无效\n{portText}");
            }

            createdPort = port;
            lock (_gate)
            {
                EnsureNotStoppedLocked();
                _forwardedPort = port;
            }

            LaunchServer();
            EnsureNotStopped();
            await WaitForHelperReadyAsync(startToken)
                .ConfigureAwait(false);
            var socket = await ConnectWithRetryAsync(
                    port,
                    startToken)
                .ConfigureAwait(false);

            PcmStreamer streamer;
            lock (_gate)
            {
                if (Volatile.Read(ref _stopped) != 0)
                {
                    _ = socket.DisposeAsync();
                    throw new VirtualMicSessionException(
                        VirtualMicSessionErrorKind.Stopped,
                        "虚拟麦克风会话已停止");
                }

                _socket = socket;
                streamer = new PcmStreamer(
                    socket.Stream,
                    new PcmStreamerOptions
                    {
                        OnFailure = detail =>
                            _ = HandleStreamFailureAsync(detail),
                        OnFrames = OnStreamFrames
                    });
                _streamer = streamer;
            }

            await streamer.StartAsync(startToken)
                .ConfigureAwait(false);
            if (streamer.IsFaulted)
            {
                throw new VirtualMicSessionException(
                    VirtualMicSessionErrorKind.Socket,
                    streamer.FailureDetail ??
                    "向设备写入 PCM 失败");
            }

            startToken.ThrowIfCancellationRequested();
            EnsureNotStopped();
            RaiseLog(
                $"注入通道已连接\n" +
                $"tcp:{port} → {SocketName}");
        }
        catch
        {
            if (createdPort is int failedPort)
            {
                await RunCleanupAdbAsync(
                        new[]
                        {
                            "forward",
                            "--remove",
                            $"tcp:{failedPort}"
                        },
                        _options.CleanupCommandTimeout)
                    .ConfigureAwait(false);
            }

            await CleanupPassAsync().ConfigureAwait(false);
            throw;
        }
        finally
        {
            lock (_gate)
            {
                Volatile.Write(ref _startInProgress, 0);
                if (ReferenceEquals(_startCompletion, startCompletion))
                {
                    _startCompletion = null;
                }
            }

            startCompletion.TrySetResult(true);
        }
    }

    public void Enqueue(ReadOnlySpan<short> samples)
    {
        _streamer?.Enqueue(samples);
    }

    public void ClearPendingAudio()
    {
        _streamer?.Clear();
    }

    public async Task<IReadOnlyList<VirtualMicRecord>> RecordRoutingAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            var output = await RunAdbAsync(
                    new[]
                    {
                        "shell",
                        "dumpsys",
                        "media.audio_policy"
                    },
                    _options.RoutingTimeout,
                    cancellationToken)
                .ConfigureAwait(false);
            return VirtualMicRoutingParser.ParseRecords(
                output,
                TargetUid);
        }
        catch
        {
            return Array.Empty<VirtualMicRecord>();
        }
    }

    public async Task StopAsync(
        CancellationToken cancellationToken = default)
    {
        Task? task;
        lock (_gate)
        {
            task = _cleanupTask;
            if (task is null)
            {
                task = CleanupLoopAsync();
                _cleanupTask = task;
            }
        }

        await task!.ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        _lifetime.Dispose();
    }

    private async Task CleanupLoopAsync()
    {
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(8);
        while (true)
        {
            await CleanupPassAsync().ConfigureAwait(false);

            Task? start;
            lock (_gate)
            {
                if (Volatile.Read(ref _startInProgress) == 0 ||
                    DateTimeOffset.UtcNow >= deadline)
                {
                    break;
                }

                start = _startCompletion?.Task;
            }

            if (start is not null)
            {
                await WaitWithoutThrowingAsync(
                        start,
                        TimeSpan.FromSeconds(2))
                    .ConfigureAwait(false);
            }
        }
    }

    private async Task CleanupPassAsync()
    {
        Volatile.Write(ref _stopped, 1);
        Volatile.Write(ref _ready, 0);
        _lifetime.Cancel();

        PcmStreamer? streamer;
        IVirtualMicSocket? socket;
        IVirtualMicProcess? process;
        int? port;
        int? pid;
        lock (_gate)
        {
            streamer = _streamer;
            socket = _socket;
            process = _serverProcess;
            port = _forwardedPort;
            pid = _remotePid;
            _streamer = null;
            _socket = null;
            _serverProcess = null;
            _forwardedPort = null;
            _remotePid = null;
        }

        if (streamer is not null)
        {
            try
            {
                await streamer.StopAsync(CancellationToken.None)
                    .ConfigureAwait(false);
                await streamer.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
            }
        }

        socket?.Close();
        if (socket is not null)
        {
            try
            {
                await socket.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
            }
        }

        if (process is not null)
        {
            try
            {
                process.Kill();
                await process.WaitForExitAsync(
                        _options.ProcessExitTimeout,
                        CancellationToken.None)
                    .ConfigureAwait(false);
                if (!process.HasExited)
                {
                    process.Kill();
                }

                await process.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
            }
        }

        var operations = new List<Task>();
        if (port is not null)
        {
            operations.Add(RunCleanupAdbAsync(
                new[]
                {
                    "forward",
                    "--remove",
                    $"tcp:{port.Value}"
                },
                _options.CleanupCommandTimeout));
        }

        if (pid is not null)
        {
            operations.Add(RunCleanupAdbAsync(
                new[]
                {
                    "shell",
                    "kill",
                    "-9",
                    pid.Value.ToString(CultureInfo.InvariantCulture)
                },
                _options.CleanupCommandTimeout));
        }

        operations.Add(RunCleanupAdbAsync(
            new[]
            {
                "shell",
                "rm",
                "-f",
                RemoteJarPath,
                RemotePidPath
            },
            _options.CleanupCommandTimeout));
        await Task.WhenAll(operations).ConfigureAwait(false);
    }

    private void EnsureNotStoppedLocked()
    {
        if (Volatile.Read(ref _stopped) != 0)
        {
            throw new VirtualMicSessionException(
                VirtualMicSessionErrorKind.Stopped,
                "虚拟麦克风会话已停止");
        }
    }

    private void LaunchServer()
    {
        var binary = _adb.BinaryPath;
        if (string.IsNullOrWhiteSpace(binary))
        {
            throw new VirtualMicSessionException(
                VirtualMicSessionErrorKind.CommandFailed,
                "未找到 ADB，无法启动虚拟麦克风");
        }

        var shellCommand = string.Join(
            " ",
            $"echo $$ > {RemotePidPath};",
            $"echo {PidPrefix}$$;",
            $"CLASSPATH={RemoteJarPath}",
            "exec app_process /",
            "com.txzremote.vmic.Server",
            "--socket",
            SocketName,
            "--uid",
            TargetUid.ToString(CultureInfo.InvariantCulture));

        try
        {
            var process = _processLauncher.Start(
                binary!,
                new[] { "-s", Serial, "shell", shellCommand },
                HandleServerLine,
                HandleServerExit);
            lock (_gate)
            {
                if (Volatile.Read(ref _stopped) != 0)
                {
                    process.Kill();
                    throw new VirtualMicSessionException(
                        VirtualMicSessionErrorKind.Stopped,
                        "虚拟麦克风会话已停止");
                }

                _serverProcess = process;
            }
        }
        catch (VirtualMicSessionException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new VirtualMicSessionException(
                VirtualMicSessionErrorKind.CommandFailed,
                $"设备端虚拟麦克风启动失败\n{exception.Message}",
                exception);
        }
    }

    private async Task WaitForHelperReadyAsync(
        CancellationToken cancellationToken)
    {
        var deadline =
            DateTimeOffset.UtcNow + _options.ReadyTimeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureNotStopped();
            if (Volatile.Read(ref _ready) != 0)
            {
                return;
            }

            if (Volatile.Read(ref _serverExited) != 0)
            {
                throw new VirtualMicSessionException(
                    VirtualMicSessionErrorKind.HelperExited,
                    "helper 在 TXZ_VMIC_READY 之前退出（AudioTrack 注册失败），请重试");
            }

            await Task.Delay(
                    _options.ReadyPollInterval,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        throw new VirtualMicSessionException(
            VirtualMicSessionErrorKind.Timeout,
            "等待设备端 helper 就绪超时");
    }

    private async Task<IVirtualMicSocket> ConnectWithRetryAsync(
        int port,
        CancellationToken cancellationToken)
    {
        var deadline =
            DateTimeOffset.UtcNow + _options.ConnectTimeout;
        var lastDetail = "没有收到设备端响应";
        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureNotStopped();
            if (Volatile.Read(ref _serverExited) != 0)
            {
                throw new VirtualMicSessionException(
                    VirtualMicSessionErrorKind.HelperExited,
                    "helper 在建立连接前已退出（AudioTrack 空转被移除或注册失败），请重试");
            }

            try
            {
                return await _connector.ConnectAsync(
                        "127.0.0.1",
                        port,
                        _options.ConnectAttemptTimeout,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (
                cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                lastDetail = exception.Message;
                await Task.Delay(
                        _options.ConnectRetryInterval,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        throw new VirtualMicSessionException(
            VirtualMicSessionErrorKind.Timeout,
            $"等待设备端虚拟麦克风；{lastDetail}");
    }

    private void HandleServerLine(string line)
    {
        line = line.Trim();
        if (line.Length == 0)
        {
            return;
        }

        if (line == ReadyLine)
        {
            Volatile.Write(ref _ready, 1);
            return;
        }

        if (line.StartsWith(PidPrefix, StringComparison.Ordinal))
        {
            if (int.TryParse(
                    line[PidPrefix.Length..].Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var pid) &&
                pid > 0)
            {
                lock (_gate)
                {
                    _remotePid = pid;
                }
            }

            return;
        }

        if (Volatile.Read(ref _stopped) == 0)
        {
            RaiseLog(line);
        }
    }

    private void HandleServerExit(int? code)
    {
        Volatile.Write(ref _serverExited, 1);
        if (Volatile.Read(ref _stopped) != 0)
        {
            return;
        }

        NotifyTerminated(
            code == 0
                ? "设备端虚拟麦克风进程已结束"
                : $"设备端虚拟麦克风进程退出（{code?.ToString(CultureInfo.InvariantCulture) ?? "未知"}）");
    }

    private async Task HandleStreamFailureAsync(string detail)
    {
        if (Volatile.Read(ref _stopped) != 0)
        {
            return;
        }

        Task task;
        lock (_gate)
        {
            _streamFailureTask ??= HandleStreamFailureCoreAsync(detail);
            task = _streamFailureTask;
        }

        await task.ConfigureAwait(false);
    }

    private async Task HandleStreamFailureCoreAsync(string detail)
    {
        if (Volatile.Read(ref _stopped) != 0)
        {
            return;
        }

        try
        {
            await StopAsync(CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch
        {
        }

        if (Interlocked.CompareExchange(
                ref _terminatedNotified,
                1,
                0) == 0)
        {
            var message = $"注入音频流中断\n{detail}";
            try
            {
                _options.OnTerminated?.Invoke(message);
                Terminated?.Invoke(message);
            }
            catch
            {
            }
        }
    }

    private void NotifyTerminated(string message)
    {
        if (Interlocked.CompareExchange(
                ref _terminatedNotified,
                1,
                0) != 0)
        {
            return;
        }

        try
        {
            _options.OnTerminated?.Invoke(message);
            Terminated?.Invoke(message);
        }
        catch
        {
        }
    }

    private void OnStreamFrames(long totalFrames)
    {
        try
        {
            _options.OnFrames?.Invoke(totalFrames);
            FramesSent?.Invoke(totalFrames);
        }
        catch
        {
        }
    }

    private void RaiseLog(string message)
    {
        try
        {
            _options.OnLog?.Invoke(message);
            LogReceived?.Invoke(message);
        }
        catch
        {
        }
    }

    private void EnsureNotStopped()
    {
        if (Volatile.Read(ref _stopped) != 0)
        {
            throw new VirtualMicSessionException(
                VirtualMicSessionErrorKind.Stopped,
                "虚拟麦克风会话已停止");
        }
    }

    private async Task RunCleanupAdbAsync(
        IReadOnlyList<string> arguments,
        TimeSpan timeout)
    {
        var fullArguments = new List<string>(arguments.Count + 2)
        {
            "-s",
            Serial
        };
        fullArguments.AddRange(arguments);
        try
        {
            var command = _adb.RunAsync(
                fullArguments,
                timeout,
                CancellationToken.None);
            await WaitWithoutThrowingAsync(
                    command,
                    timeout + TimeSpan.FromSeconds(1))
                .ConfigureAwait(false);
        }
        catch
        {
        }
    }

    private async Task<string> RunAdbAsync(
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var fullArguments = new List<string>(arguments.Count + 2)
        {
            "-s",
            Serial
        };
        fullArguments.AddRange(arguments);
        AdbResult result;
        try
        {
            result = await _adb.RunAsync(
                    fullArguments,
                    timeout,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new VirtualMicSessionException(
                VirtualMicSessionErrorKind.CommandFailed,
                $"注入命令执行失败\n{_adb.Display(fullArguments)}\n{exception.Message}",
                exception);
        }

        if (!result.IsSuccess ||
            OutputIndicatesFailure(result.Combined))
        {
            throw new VirtualMicSessionException(
                VirtualMicSessionErrorKind.CommandFailed,
                $"注入命令执行失败\n{_adb.Display(fullArguments)}\n{result.Combined}");
        }

        return result.StdoutText;
    }

    private static bool OutputIndicatesFailure(string output)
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
