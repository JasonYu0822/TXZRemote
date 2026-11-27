using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using TXZRemote.Core.Abstractions;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Protocol;

namespace TXZRemote.Media.Scrcpy;

public sealed class ScrcpySession : IScrcpySession
{
    private const int MaxPacketBytes = 16 * 1024 * 1024;
    private const int MaxCachedGopBytes = 12 * 1024 * 1024;
    private static readonly TimeSpan VideoConnectRetryDelay =
        TimeSpan.FromMilliseconds(120);
    private static readonly TimeSpan ControlConnectRetryDelay =
        TimeSpan.FromMilliseconds(80);

    private readonly ScrcpySessionOptions _options;
    private readonly IAdbRunner _adb;
    private readonly IScrcpyProcessLauncher _processLauncher;
    private readonly ITcpConnector _connector;
    private readonly string? _serverPath;
    private readonly int _scid;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _controlGate = new(1, 1);
    private readonly object _gate = new();
    private readonly object _controlTailGate = new();

    private IScrcpyProcess? _serverProcess;
    private IScrcpySocket? _videoSocket;
    private IScrcpySocket? _controlSocket;
    private SocketReader? _videoReader;
    private int? _forwardedPort;
    private int? _remotePid;
    private byte[]? _configPayload;
    private List<MirrorVideoPacket> _gopPackets = new();
    private int _gopBytes;
    private VideoSize? _videoSize;
    private Task? _readLoop;
    private Task? _cleanupTask;
    private TaskCompletionSource<bool>? _startCompletion;
    private Task _controlTail = Task.CompletedTask;
    private int _started;
    private int _startInProgress;
    private int _stopped;
    private int _terminatedNotified;

    public ScrcpySession(ScrcpySessionOptions options)
    {
        _options = options;
        _adb = options.Adb;
        _processLauncher =
            options.ProcessLauncher ?? new ProcessScrcpyProcessLauncher();
        _connector = options.Connector ?? new TcpScrcpyConnector();
        _serverPath = ScrcpyServerPath.Resolve(options.ServerPath);
        _scid = options.Scid ?? ScrcpyProtocol.NewScid();
    }

    public string Serial => _options.Serial;

    public bool ControlEnabled => _options.Control;

    public bool IsRunning =>
        Volatile.Read(ref _started) != 0 &&
        Volatile.Read(ref _stopped) == 0;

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

    public byte[]? ConfigPayload
    {
        get
        {
            lock (_gate)
            {
                return _configPayload is null
                    ? null
                    : (byte[])_configPayload.Clone();
            }
        }
    }

    public int Scid => _scid;

    public event Action<MirrorVideoPacket>? VideoPacketReceived;

    public event Action<VideoSize>? SessionSizeChanged;

    public event Action<string>? StateChanged;

    public event Action<string>? LogReceived;

    public event Action<string>? Terminated;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _stopped) != 0)
        {
            throw new ScrcpySessionException(
                ScrcpySessionErrorKind.Socket,
                "投屏会话已经停止");
        }

        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            throw new ScrcpySessionException(
                ScrcpySessionErrorKind.Socket,
                "投屏会话已经开始");
        }

        if (_serverPath is null)
        {
            throw new ScrcpySessionException(
                ScrcpySessionErrorKind.ServerMissing,
                "应用内缺少 scrcpy-server。请重新构建应用。");
        }

        var startCompletion = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (Volatile.Read(ref _stopped) != 0)
            {
                startCompletion.TrySetResult(true);
                throw new ScrcpySessionException(
                    ScrcpySessionErrorKind.Socket,
                    "投屏会话已经停止");
            }

            _startCompletion = startCompletion;
            Volatile.Write(ref _startInProgress, 1);
        }

        ConnectedSocket? video = null;
        IScrcpySocket? control = null;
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
                        _serverPath!,
                        ScrcpyProtocol.RemoteJarPath(_scid)
                    },
                    TimeSpan.FromSeconds(30),
                    startToken)
                .ConfigureAwait(false);
            EnsureNotStopped();

            var forward = await RunAdbAsync(
                    new[]
                    {
                        "forward",
                        "tcp:0",
                        $"localabstract:{ScrcpyProtocol.SocketName(_scid)}"
                    },
                    TimeSpan.FromSeconds(10),
                    startToken)
                .ConfigureAwait(false);
            EnsureNotStopped();
            if (!int.TryParse(
                    forward.Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var port) ||
                port < 1 ||
                port > 65_535)
            {
                throw new ScrcpySessionException(
                    ScrcpySessionErrorKind.InvalidForwardPort,
                    $"转发端口无效\n{forward.Trim()}");
            }

            createdPort = port;
            lock (_gate)
            {
                EnsureNotStoppedLocked();
                _forwardedPort = port;
            }

            LaunchServer();
            EnsureNotStopped();
            video = await ConnectVideoAsync(port, startToken)
                .ConfigureAwait(false);
            EnsureNotStopped();
            control = ControlEnabled
                ? await ConnectControlAsync(port, startToken)
                    .ConfigureAwait(false)
                : null;
            var size = await ReadHandshakeAsync(
                    video.Reader,
                    startToken)
                .ConfigureAwait(false);
            EnsureNotStopped();

            lock (_gate)
            {
                EnsureNotStoppedLocked();
                _videoSocket = video.Socket;
                _videoReader = video.Reader;
                _controlSocket = control;
                _readLoop = ReadLoopAsync(_lifetime.Token);
            }

            video = null;
            control = null;

            InstallVideoSize(size);
        }
        catch
        {
            if (video is not null)
            {
                await video.Socket.DisposeAsync().ConfigureAwait(false);
            }

            if (control is not null)
            {
                await control.DisposeAsync().ConfigureAwait(false);
            }

            if (createdPort is int failedPort)
            {
                await RunCleanupAdbAsync(
                        new[]
                        {
                            "forward",
                            "--remove",
                            $"tcp:{failedPort}"
                        },
                        includeSerial: false)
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

    public bool SendControl(ReadOnlyMemory<byte> data)
    {
        var socket = _controlSocket;
        if (!ControlEnabled ||
            Volatile.Read(ref _stopped) != 0 ||
            socket is null ||
            !socket.IsOpen)
        {
            return false;
        }

        var copy = data.Span.ToArray();
        lock (_controlTailGate)
        {
            _controlTail = WriteControlAsync(socket, copy, _controlTail);
        }

        return true;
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

    public ScrcpySessionCache GetCache()
    {
        lock (_gate)
        {
            return new ScrcpySessionCache(
                _videoSize,
                _configPayload is null
                    ? null
                    : (byte[])_configPayload.Clone(),
                _gopPackets.Select(ClonePacket).ToArray(),
                ControlEnabled,
                Serial);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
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
        _lifetime.Cancel();

        IScrcpySocket? videoSocket;
        IScrcpySocket? controlSocket;
        IScrcpyProcess? serverProcess;
        int? port;
        int? pid;
        Task? readLoop;
        lock (_gate)
        {
            videoSocket = _videoSocket;
            controlSocket = _controlSocket;
            serverProcess = _serverProcess;
            port = _forwardedPort;
            pid = _remotePid;
            readLoop = _readLoop;
            _videoSocket = null;
            _controlSocket = null;
            _videoReader = null;
            _serverProcess = null;
            _forwardedPort = null;
            _remotePid = null;
            _readLoop = null;
        }

        videoSocket?.Close();
        controlSocket?.Close();
        if (videoSocket is not null)
        {
            await videoSocket.DisposeAsync().ConfigureAwait(false);
        }

        if (controlSocket is not null)
        {
            await controlSocket.DisposeAsync().ConfigureAwait(false);
        }

        if (readLoop is not null)
        {
            await WaitWithoutThrowingAsync(
                    readLoop,
                    TimeSpan.FromMilliseconds(500))
                .ConfigureAwait(false);
        }

        if (serverProcess is not null)
        {
            try
            {
                serverProcess.Kill();
                await serverProcess.WaitForExitAsync(
                        _options.ProcessExitTimeout,
                        CancellationToken.None)
                    .ConfigureAwait(false);
                if (!serverProcess.HasExited)
                {
                    serverProcess.Kill();
                }
            }
            catch
            {
            }
            finally
            {
                try
                {
                    await serverProcess.DisposeAsync().ConfigureAwait(false);
                }
                catch
                {
                }
            }
        }

        var operations = new List<Task>();
        if (pid is not null)
        {
            operations.Add(
                RunCleanupAdbAsync(
                    new[]
                    {
                        "shell",
                        "kill",
                        pid.Value.ToString(CultureInfo.InvariantCulture)
                    },
                    includeSerial: true));
        }

        if (port is not null)
        {
            operations.Add(
                RunCleanupAdbAsync(
                    new[]
                    {
                        "forward",
                        "--remove",
                        $"tcp:{port.Value}"
                    },
                    includeSerial: false));
        }

        operations.Add(
            RunCleanupAdbAsync(
                new[]
                {
                    "shell",
                    "rm",
                    "-f",
                    ScrcpyProtocol.RemoteJarPath(_scid),
                    ScrcpyProtocol.RemotePidPath(_scid)
                },
                includeSerial: true));
        await Task.WhenAll(operations).ConfigureAwait(false);

        lock (_gate)
        {
            _configPayload = null;
            _videoSize = null;
            _gopPackets = new List<MirrorVideoPacket>();
            _gopBytes = 0;
        }
    }

    private void LaunchServer()
    {
        var binary = _adb.BinaryPath;
        if (string.IsNullOrWhiteSpace(binary))
        {
            throw new ScrcpySessionException(
                ScrcpySessionErrorKind.CommandFailed,
                "未找到 ADB，无法启动投屏");
        }

        var shellCommand = string.Join(
            " ",
            $"echo $$ > {ScrcpyProtocol.RemotePidPath(_scid)};",
            "echo TXZ_SCRCPY_PID=$$;",
            $"CLASSPATH={ScrcpyProtocol.RemoteJarPath(_scid)} exec app_process /",
            "com.genymobile.scrcpy.Server",
            ScrcpyProtocol.ServerVersion,
            ScrcpyProtocol.ServerArgumentString(
                _scid,
                ControlEnabled,
                _options.MaxSize,
                _options.MaxFps,
                _options.BitRate));

        try
        {
            lock (_gate)
            {
                EnsureNotStoppedLocked();
                var process = _processLauncher.Start(
                    binary!,
                    new[] { "-s", Serial, "shell", shellCommand },
                    HandleServerLine,
                    HandleServerExit);
                _serverProcess = process;
            }
        }
        catch (ScrcpySessionException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new ScrcpySessionException(
                ScrcpySessionErrorKind.Process,
                $"设备端投屏服务启动失败\n{exception.Message}",
                exception);
        }
    }

    private async Task<ConnectedSocket> ConnectVideoAsync(
        int port,
        CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + _options.VideoConnectTimeout;
        var lastDetail = "没有收到设备端响应";

        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var remaining = deadline - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            IScrcpySocket? socket = null;
            try
            {
                var timeout = Min(
                    _options.VideoConnectAttemptTimeout,
                    remaining);
                socket = await _connector.ConnectAsync(
                        "127.0.0.1",
                        port,
                        timeout,
                        cancellationToken)
                    .ConfigureAwait(false);
                var reader = new SocketReader(socket);
                var dummy = await reader.ReadExactlyAsync(
                        1,
                        _options.VideoHandshakeTimeout,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (dummy[0] != 0)
                {
                    throw new ScrcpySessionException(
                        ScrcpySessionErrorKind.Socket,
                        "设备端握手字节无效");
                }

                return new ConnectedSocket(socket, reader);
            }
            catch (OperationCanceledException) when (
                cancellationToken.IsCancellationRequested)
            {
                if (socket is not null)
                {
                    await socket.DisposeAsync().ConfigureAwait(false);
                }

                throw;
            }
            catch (Exception exception)
            {
                lastDetail = exception.Message;
                if (socket is not null)
                {
                    await socket.DisposeAsync().ConfigureAwait(false);
                }

                await Task.Delay(
                        VideoConnectRetryDelay,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        throw new ScrcpySessionException(
            ScrcpySessionErrorKind.Timeout,
            $"等待设备端视频连接；{lastDetail}");
    }

    private async Task<IScrcpySocket> ConnectControlAsync(
        int port,
        CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + _options.ControlConnectTimeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var remaining = deadline - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            try
            {
                return await _connector.ConnectAsync(
                        "127.0.0.1",
                        port,
                        Min(
                            _options.ControlConnectAttemptTimeout,
                            remaining),
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (
                cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                await Task.Delay(
                        ControlConnectRetryDelay,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        throw new ScrcpySessionException(
            ScrcpySessionErrorKind.Timeout,
            "等待设备端控制通道");
    }

    private async Task<VideoSize> ReadHandshakeAsync(
        SocketReader reader,
        CancellationToken cancellationToken)
    {
        var deviceNameBytes = await reader.ReadExactlyAsync(
                64,
                _options.DeviceNameReadTimeout,
                cancellationToken)
            .ConfigureAwait(false);
        var deviceName = Encoding.UTF8
            .GetString(deviceNameBytes)
            .TrimEnd('\0')
            .Trim();
        if (deviceName.Length > 0)
        {
            RaiseState($"正在连接 {deviceName}…");
        }

        var codecBytes = await reader.ReadExactlyAsync(
                4,
                _options.CodecReadTimeout,
                cancellationToken)
            .ConfigureAwait(false);
        var codec = BinaryPrimitives.ReadUInt32BigEndian(codecBytes);
        if (codec != ScrcpyProtocol.H264CodecId)
        {
            throw new ScrcpySessionException(
                ScrcpySessionErrorKind.UnsupportedCodec,
                $"设备返回了不支持的视频编码 0x{codec:x8}");
        }

        var headerBytes = await reader.ReadExactlyAsync(
                12,
                _options.SessionHeaderReadTimeout,
                cancellationToken)
            .ConfigureAwait(false);
        var header = ScrcpyProtocol.ParsePacketHeader(headerBytes);
        if (header is null ||
            !header.Value.IsSession ||
            header.Value.Width == 0 ||
            header.Value.Height == 0)
        {
            throw new ScrcpySessionException(
                ScrcpySessionErrorKind.InvalidHandshake,
                "没有收到视频尺寸");
        }

        return ToVideoSize(header.Value);
    }

    private async Task ReadLoopAsync(CancellationToken cancellationToken)
    {
        var reader = _videoReader;
        if (reader is null)
        {
            return;
        }

        try
        {
            while (!cancellationToken.IsCancellationRequested &&
                   Volatile.Read(ref _stopped) == 0)
            {
                var headerBytes = await reader.ReadExactlyAsync(
                        12,
                        _options.PacketHeaderReadTimeout,
                        cancellationToken)
                    .ConfigureAwait(false);
                var header = ScrcpyProtocol.ParsePacketHeader(headerBytes);
                if (header is null)
                {
                    throw new ScrcpySessionException(
                        ScrcpySessionErrorKind.InvalidHandshake,
                        "视频包头无效");
                }

                if (header.Value.IsSession)
                {
                    if (header.Value.Width == 0 ||
                        header.Value.Height == 0)
                    {
                        throw new ScrcpySessionException(
                            ScrcpySessionErrorKind.InvalidHandshake,
                            "视频尺寸无效");
                    }

                    InstallVideoSize(ToVideoSize(header.Value));
                    continue;
                }

                if (header.Value.PayloadLength == 0 ||
                    header.Value.PayloadLength > (uint)MaxPacketBytes)
                {
                    throw new ScrcpySessionException(
                        ScrcpySessionErrorKind.InvalidHandshake,
                        header.Value.PayloadLength > (uint)MaxPacketBytes
                            ? "视频包过大"
                            : "视频包长度无效");
                }

                var payload = await reader.ReadExactlyAsync(
                        (int)header.Value.PayloadLength,
                        _options.PacketReadTimeout,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (header.Value.IsConfig)
                {
                    lock (_gate)
                    {
                        _configPayload = payload.ToArray();
                    }
                }

                var packet = new MirrorVideoPacket(
                    payload,
                    header.Value.IsConfig,
                    header.Value.IsKeyFrame,
                    header.Value.PresentationTime);
                CacheVideoPacket(packet);
                RaiseVideoPacket(packet);
            }
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested ||
            Volatile.Read(ref _stopped) != 0)
        {
        }
        catch (Exception exception)
        {
            if (Volatile.Read(ref _stopped) == 0)
            {
                NotifyTerminated(exception.Message);
            }
        }
    }

    private void InstallVideoSize(VideoSize size)
    {
        lock (_gate)
        {
            _videoSize = size;
        }

        try
        {
            _options.OnSessionSize?.Invoke(size);
            SessionSizeChanged?.Invoke(size);
        }
        catch (Exception exception)
        {
            RaiseLog($"视频尺寸回调失败\n{exception.Message}");
        }
    }

    private void RaiseVideoPacket(MirrorVideoPacket packet)
    {
        try
        {
            _options.OnVideoPacket?.Invoke(packet);
        }
        catch (Exception exception)
        {
            RaiseLog($"视频包回调失败\n{exception.Message}");
        }

        try
        {
            VideoPacketReceived?.Invoke(packet);
        }
        catch (Exception exception)
        {
            RaiseLog($"视频包事件失败\n{exception.Message}");
        }
    }

    private void CacheVideoPacket(MirrorVideoPacket packet)
    {
        if (packet.IsConfig)
        {
            return;
        }

        lock (_gate)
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
                    _gopPackets = new List<MirrorVideoPacket>();
                    _gopBytes = 0;
                }
            }
        }
    }

    private async Task WriteControlAsync(
        IScrcpySocket socket,
        byte[] data,
        Task previous)
    {
        try
        {
            await previous.ConfigureAwait(false);
        }
        catch
        {
        }

        var acquired = false;
        try
        {
            await _controlGate.WaitAsync(_lifetime.Token)
                .ConfigureAwait(false);
            acquired = true;
            if (Volatile.Read(ref _stopped) != 0 || !socket.IsOpen)
            {
                return;
            }

            await socket.WriteAsync(data, _lifetime.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            if (Volatile.Read(ref _stopped) == 0)
            {
                RaiseLog($"控制写入失败\n{exception.Message}");
            }
        }
        finally
        {
            if (acquired)
            {
                _controlGate.Release();
            }
        }
    }

    private void HandleServerLine(string line)
    {
        const string pidPrefix = "TXZ_SCRCPY_PID=";
        if (line.StartsWith(pidPrefix, StringComparison.Ordinal))
        {
            if (int.TryParse(
                    line[pidPrefix.Length..].Trim(),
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
        if (Volatile.Read(ref _stopped) != 0)
        {
            return;
        }

        NotifyTerminated(
            code == 0
                ? "设备端投屏服务已结束"
                : $"设备端投屏服务退出（{code?.ToString(CultureInfo.InvariantCulture) ?? "未知"}）");
    }

    private void NotifyTerminated(string message)
    {
        if (Volatile.Read(ref _stopped) != 0 ||
            Interlocked.CompareExchange(
                ref _terminatedNotified,
                1,
                0) != 0)
        {
            return;
        }

        try
        {
            _options.OnTerminated?.Invoke(message);
        }
        catch
        {
        }

        try
        {
            Terminated?.Invoke(message);
        }
        catch
        {
        }
    }

    private void RaiseState(string message)
    {
        try
        {
            _options.OnState?.Invoke(message);
            StateChanged?.Invoke(message);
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

    private async Task RunCleanupAdbAsync(
        IReadOnlyList<string> arguments,
        bool includeSerial)
    {
        IReadOnlyList<string> fullArguments;
        if (includeSerial)
        {
            var withSerial = new List<string>(arguments.Count + 2)
            {
                "-s",
                Serial
            };
            withSerial.AddRange(arguments);
            fullArguments = withSerial;
        }
        else
        {
            fullArguments = arguments;
        }

        try
        {
            var command = _adb.RunAsync(
                fullArguments,
                _options.CleanupCommandTimeout,
                CancellationToken.None);
            await WaitWithoutThrowingAsync(
                    command,
                    _options.CleanupCommandTimeout +
                    TimeSpan.FromSeconds(1))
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
            throw new ScrcpySessionException(
                ScrcpySessionErrorKind.CommandFailed,
                $"投屏命令执行失败\n{_adb.Display(fullArguments)}\n{exception.Message}",
                exception);
        }

        if (!result.IsSuccess ||
            ScrcpyOutputIndicatesFailure(result.Combined))
        {
            throw new ScrcpySessionException(
                ScrcpySessionErrorKind.CommandFailed,
                $"投屏命令执行失败\n{_adb.Display(fullArguments)}\n{result.Combined}");
        }

        return result.StdoutText;
    }

    private void EnsureNotStopped()
    {
        if (Volatile.Read(ref _stopped) != 0)
        {
            throw new ScrcpySessionException(
                ScrcpySessionErrorKind.Socket,
                "投屏会话已停止");
        }
    }

    private void EnsureNotStoppedLocked()
    {
        if (Volatile.Read(ref _stopped) != 0)
        {
            throw new ScrcpySessionException(
                ScrcpySessionErrorKind.Socket,
                "投屏会话已停止");
        }
    }

    private static VideoSize ToVideoSize(ScrcpyPacketHeader header)
    {
        if (header.Width > (uint)int.MaxValue ||
            header.Height > (uint)int.MaxValue)
        {
            throw new ScrcpySessionException(
                ScrcpySessionErrorKind.InvalidHandshake,
                "视频尺寸超出范围");
        }

        return new VideoSize((int)header.Width, (int)header.Height);
    }

    private static MirrorVideoPacket ClonePacket(MirrorVideoPacket packet)
    {
        return packet with { Payload = packet.Payload.Span.ToArray() };
    }

    private static TimeSpan Min(TimeSpan left, TimeSpan right)
    {
        return left <= right ? left : right;
    }

    private static bool ScrcpyOutputIndicatesFailure(string output)
    {
        var lower = output.ToLowerInvariant();
        if (lower.Length == 0)
        {
            return false;
        }

        return lower.Contains("error:", StringComparison.Ordinal) ||
               lower.Contains("exception", StringComparison.Ordinal) ||
               lower.Contains("failed", StringComparison.Ordinal) ||
               lower.Contains("failure", StringComparison.Ordinal) ||
               lower.Contains("cannot connect", StringComparison.Ordinal) ||
               lower.Contains("unable to connect", StringComparison.Ordinal) ||
               lower.Contains("protocol fault", StringComparison.Ordinal) ||
               lower.Contains(
                   "no devices/emulators found",
                   StringComparison.Ordinal);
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

    private sealed record ConnectedSocket(
        IScrcpySocket Socket,
        SocketReader Reader);

    private sealed class SocketReader
    {
        private readonly IScrcpySocket _socket;
        private readonly byte[] _buffer = new byte[64 * 1024];
        private int _start;
        private int _end;

        public SocketReader(IScrcpySocket socket)
        {
            _socket = socket;
        }

        public async Task<byte[]> ReadExactlyAsync(
            int count,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            if (count <= 0)
            {
                return Array.Empty<byte>();
            }

            using var timeoutSource =
                CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken);
            timeoutSource.CancelAfter(timeout);
            var output = new byte[count];
            var outputOffset = 0;

            while (outputOffset < count)
            {
                if (_start == _end)
                {
                    _start = 0;
                    _end = 0;
                    int read;
                    try
                    {
                        read = await _socket.ReadAsync(
                                _buffer.AsMemory(),
                                timeoutSource.Token)
                            .ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (
                        cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (OperationCanceledException exception)
                    {
                        throw new ScrcpySessionException(
                            ScrcpySessionErrorKind.Timeout,
                            "读取投屏流超时",
                            exception);
                    }
                    catch (ScrcpySessionException)
                    {
                        throw;
                    }
                    catch (Exception exception)
                    {
                        throw new ScrcpySessionException(
                            ScrcpySessionErrorKind.Socket,
                            exception.Message,
                            exception);
                    }

                    if (read <= 0)
                    {
                        throw new ScrcpySessionException(
                            ScrcpySessionErrorKind.Socket,
                            "设备已关闭视频连接");
                    }

                    _end = read;
                }

                var copy = Math.Min(count - outputOffset, _end - _start);
                Array.Copy(
                    _buffer,
                    _start,
                    output,
                    outputOffset,
                    copy);
                _start += copy;
                outputOffset += copy;
            }

            return output;
        }
    }
}
