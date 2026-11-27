using System.Buffers.Binary;
using System.Text;
using System.Threading.Channels;
using TXZRemote.Core.Abstractions;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Protocol;
using TXZRemote.Media.Scrcpy;
using Xunit;

namespace TXZRemote.Media.Tests.Scrcpy;

public sealed class ScrcpySessionTests
{
    [Fact]
    public async Task StartsHandshakeAndCleansForwardPidAndFiles()
    {
        var adb = new FakeAdbRunner();
        var launcher = new FakeProcessLauncher();
        var video = new FakeScrcpySocket();
        video.Feed(new byte[] { 0 });
        video.Feed(BuildHandshake());
        var connector = new FakeConnector(video);
        var session = CreateSession(adb, launcher, connector);

        await session.StartAsync();

        Assert.Equal<VideoSize?>(
            new VideoSize(1080, 1920),
            session.VideoSize);
        Assert.True(session.IsRunning);
        Assert.NotNull(launcher.LastArguments);
        Assert.Contains(
            launcher.LastArguments!,
            argument => argument.Contains(
                "com.genymobile.scrcpy.Server",
                StringComparison.Ordinal));
        video.Feed(BuildPacket(true, false, new byte[] { 0x67, 1 }));
        video.Feed(BuildPacket(false, true, new byte[] { 0x65, 2 }));
        await WaitUntilAsync(
            () => session.GetCache().GopPackets.Count == 1,
            TimeSpan.FromSeconds(2));
        Assert.NotNull(session.GetCache().ConfigPayload);
        launcher.RaiseOutput("TXZ_SCRCPY_PID=4321");
        await session.StopAsync();

        Assert.False(session.IsRunning);
        Assert.True(launcher.Process.KillCalled);
        Assert.False(video.IsOpen);
        Assert.Contains(
            adb.Calls,
            call => call.SequenceEqual(
                new[] { "-s", "S", "shell", "kill", "4321" }));
        Assert.Contains(
            adb.Calls,
            call => call.SequenceEqual(
                new[] { "forward", "--remove", "tcp:45678" }));
        Assert.Contains(
            adb.Calls,
            call => call.SequenceEqual(
                new[]
                {
                    "-s",
                    "S",
                    "shell",
                    "rm",
                    "-f",
                    ScrcpyProtocol.RemoteJarPath(session.Scid),
                    ScrcpyProtocol.RemotePidPath(session.Scid)
                }));
    }

    [Fact]
    public async Task InvalidPacketNotifiesTerminationAndCanBeStopped()
    {
        var adb = new FakeAdbRunner();
        var launcher = new FakeProcessLauncher();
        var video = new FakeScrcpySocket();
        video.Feed(new byte[] { 0 });
        video.Feed(BuildHandshake());
        video.Feed(new byte[12]);
        var connector = new FakeConnector(video);
        var session = CreateSession(adb, launcher, connector);
        var terminated = new TaskCompletionSource<string>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        session.Terminated += message => terminated.TrySetResult(message);

        await session.StartAsync();
        var detail = await terminated.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await session.StopAsync();

        Assert.Contains("视频包", detail);
        Assert.True(launcher.Process.KillCalled);
        Assert.False(session.IsRunning);
    }

    [Fact]
    public async Task ServerProcessExitNotifiesTermination()
    {
        var adb = new FakeAdbRunner();
        var launcher = new FakeProcessLauncher();
        var video = new FakeScrcpySocket();
        video.Feed(new byte[] { 0 });
        video.Feed(BuildHandshake());
        var connector = new FakeConnector(video);
        var session = CreateSession(adb, launcher, connector);
        var terminated = new TaskCompletionSource<string>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        session.Terminated += message => terminated.TrySetResult(message);

        await session.StartAsync();
        launcher.RaiseExit(7);
        var detail = await terminated.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await session.StopAsync();

        Assert.Contains("退出", detail);
        Assert.True(launcher.Process.KillCalled);
    }

    [Fact]
    public async Task ControlFramesAreWrittenInInvocationOrderAndBothSocketsClose()
    {
        var adb = new FakeAdbRunner();
        var launcher = new FakeProcessLauncher();
        var video = new FakeScrcpySocket();
        var control = new FakeScrcpySocket();
        video.Feed(new byte[] { 0 });
        video.Feed(BuildHandshake());
        var connector = new FakeConnector(video, control);
        var session = CreateSession(
            adb,
            launcher,
            connector,
            controlEnabled: true);

        await session.StartAsync();
        Assert.True(session.SendControl(new byte[] { 1 }));
        Assert.True(session.SendControl(new byte[] { 2, 3 }));
        await WaitUntilAsync(
            () => control.Writes.Count == 2,
            TimeSpan.FromSeconds(2));

        Assert.True(control.Writes[0].SequenceEqual(new byte[] { 1 }));
        Assert.True(control.Writes[1].SequenceEqual(new byte[] { 2, 3 }));
        await session.StopAsync();

        Assert.False(control.IsOpen);
    }

    [Fact]
    public async Task StartFailureCleansForwardProcessAndRemoteFiles()
    {
        var adb = new FakeAdbRunner();
        var launcher = new FakeProcessLauncher();
        var session = new ScrcpySession(
            new ScrcpySessionOptions("S", false, adb)
            {
                ServerPath = typeof(ScrcpySessionTests).Assembly.Location,
                ProcessLauncher = launcher,
                Connector = new FakeConnector(),
                VideoConnectTimeout = TimeSpan.FromMilliseconds(80),
                VideoConnectAttemptTimeout = TimeSpan.FromMilliseconds(10)
            });

        await Assert.ThrowsAsync<ScrcpySessionException>(
            () => session.StartAsync());

        Assert.False(session.IsRunning);
        Assert.True(launcher.Process.KillCalled);
        Assert.Contains(
            adb.Calls,
            call => call.SequenceEqual(
                new[] { "forward", "--remove", "tcp:45678" }));
        Assert.Contains(
            adb.Calls,
            call => call.SequenceEqual(
                new[]
                {
                    "-s",
                    "S",
                    "shell",
                    "rm",
                    "-f",
                    ScrcpyProtocol.RemoteJarPath(session.Scid),
                    ScrcpyProtocol.RemotePidPath(session.Scid)
                }));
    }

    [Fact]
    public async Task StopDuringConnectCancelsStartAndCleansForward()
    {
        var adb = new FakeAdbRunner();
        var launcher = new FakeProcessLauncher();
        var session = new ScrcpySession(
            new ScrcpySessionOptions("S", false, adb)
            {
                ServerPath = typeof(ScrcpySessionTests).Assembly.Location,
                ProcessLauncher = launcher,
                Connector = new BlockingConnector(),
                VideoConnectTimeout = TimeSpan.FromSeconds(10),
                VideoConnectAttemptTimeout = TimeSpan.FromSeconds(5)
            });

        var start = session.StartAsync();
        await WaitUntilAsync(
            () => adb.Calls.Any(call =>
                call.SequenceEqual(new[]
                {
                    "-s",
                    "S",
                    "forward",
                    "tcp:0",
                    $"localabstract:{ScrcpyProtocol.SocketName(session.Scid)}"
                })),
            TimeSpan.FromSeconds(2));
        var stop = session.StopAsync();
        await Assert.ThrowsAnyAsync<Exception>(
            () => start).WaitAsync(TimeSpan.FromSeconds(3));
        await stop.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.True(launcher.Process.KillCalled);
        Assert.Contains(
            adb.Calls,
            call => call.SequenceEqual(
                new[] { "forward", "--remove", "tcp:45678" }));
        Assert.Contains(
            adb.Calls,
            call => call.SequenceEqual(
                new[]
                {
                    "-s",
                    "S",
                    "shell",
                    "rm",
                    "-f",
                    ScrcpyProtocol.RemoteJarPath(session.Scid),
                    ScrcpyProtocol.RemotePidPath(session.Scid)
                }));
    }

    private static ScrcpySession CreateSession(
        FakeAdbRunner adb,
        FakeProcessLauncher launcher,
        FakeConnector connector,
        bool controlEnabled = false)
    {
        return new ScrcpySession(
            new ScrcpySessionOptions("S", controlEnabled, adb)
            {
                ServerPath = typeof(ScrcpySessionTests).Assembly.Location,
                ProcessLauncher = launcher,
                Connector = connector,
                VideoConnectTimeout = TimeSpan.FromSeconds(2),
                VideoConnectAttemptTimeout = TimeSpan.FromMilliseconds(250),
                VideoHandshakeTimeout = TimeSpan.FromSeconds(2)
            });
    }

    private static byte[] BuildHandshake()
    {
        var handshake = new byte[80];
        Encoding.ASCII.GetBytes("device").CopyTo(handshake, 0);
        BinaryPrimitives.WriteUInt32BigEndian(
            handshake.AsSpan(64, 4),
            ScrcpyProtocol.H264CodecId);
        handshake[68] = 0x80;
        BinaryPrimitives.WriteUInt32BigEndian(
            handshake.AsSpan(72, 4),
            1080);
        BinaryPrimitives.WriteUInt32BigEndian(
            handshake.AsSpan(76, 4),
            1920);
        return handshake;
    }

    private static byte[] BuildPacket(
        bool isConfig,
        bool isKeyFrame,
        byte[] payload)
    {
        var packet = new byte[12 + payload.Length];
        ulong flags = 0;
        if (isConfig)
        {
            flags |= 1UL << 62;
        }

        if (isKeyFrame)
        {
            flags |= 1UL << 61;
        }

        BinaryPrimitives.WriteUInt64BigEndian(packet.AsSpan(0, 8), flags);
        BinaryPrimitives.WriteUInt32BigEndian(
            packet.AsSpan(8, 4),
            (uint)payload.Length);
        payload.CopyTo(packet, 12);
        return packet;
    }

    private static async Task WaitUntilAsync(
        Func<bool> condition,
        TimeSpan timeout)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(10);
        }

        throw new TimeoutException("condition was not met");
    }
}

internal sealed class FakeAdbRunner : IAdbRunner
{
    private readonly object _callsGate = new();
    private readonly List<IReadOnlyList<string>> _calls = new();

    public string? BinaryPath { get; set; } = "fake-adb.exe";

    public string SourceName => "fake";

    public string? OverrideProblem => null;

    public IReadOnlyList<IReadOnlyList<string>> Calls
    {
        get
        {
            lock (_callsGate)
            {
                return _calls.ToArray();
            }
        }
    }

    public string Display(IReadOnlyList<string> args)
    {
        return "adb " + string.Join(" ", args);
    }

    public Task<AdbResult> RunAsync(
        IReadOnlyList<string> args,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var copy = args.ToArray();
        lock (_callsGate)
        {
            _calls.Add(copy);
        }

        var stdout = copy.Contains("forward") &&
                     !copy.Contains("--remove")
            ? "45678\n"
            : string.Empty;
        return Task.FromResult(Success(stdout));
    }

    public Task<string?> ReadVersionAsync(
        CancellationToken cancellationToken)
    {
        return Task.FromResult<string?>("fake");
    }

    private static AdbResult Success(string stdout)
    {
        var bytes = Encoding.UTF8.GetBytes(stdout);
        return new AdbResult(
            "adb",
            0,
            bytes,
            Array.Empty<byte>(),
            stdout,
            string.Empty,
            stdout,
            true);
    }
}

internal sealed class FakeProcessLauncher : IScrcpyProcessLauncher
{
    private Action<string>? _onOutput;
    private Action<int?>? _onExit;

    public FakeScrcpyProcess Process { get; } = new();

    public IReadOnlyList<string>? LastArguments { get; private set; }

    public IScrcpyProcess Start(
        string executablePath,
        IReadOnlyList<string> arguments,
        Action<string> onOutputLine,
        Action<int?> onExited)
    {
        LastArguments = arguments.ToArray();
        _onOutput = onOutputLine;
        _onExit = onExited;
        return Process;
    }

    public void RaiseOutput(string line)
    {
        _onOutput?.Invoke(line);
    }

    public void RaiseExit(int? code)
    {
        _onExit?.Invoke(code);
    }
}

internal sealed class FakeScrcpyProcess : IScrcpyProcess
{
    public bool HasExited { get; private set; }

    public int? ExitCode { get; private set; }

    public bool KillCalled { get; private set; }

    public void Kill()
    {
        KillCalled = true;
        HasExited = true;
        ExitCode = 0;
    }

    public Task WaitForExitAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        return ValueTask.CompletedTask;
    }
}

internal sealed class FakeConnector : ITcpConnector
{
    private readonly Queue<FakeScrcpySocket> _sockets = new();

    public FakeConnector(params FakeScrcpySocket[] sockets)
    {
        foreach (var socket in sockets)
        {
            _sockets.Enqueue(socket);
        }
    }

    public Task<IScrcpySocket> ConnectAsync(
        string host,
        int port,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        if (_sockets.Count == 0)
        {
            throw new ScrcpySessionException(
                ScrcpySessionErrorKind.Socket,
                "没有 fake socket");
        }

        return Task.FromResult<IScrcpySocket>(_sockets.Dequeue());
    }
}

internal sealed class BlockingConnector : ITcpConnector
{
    public async Task<IScrcpySocket> ConnectAsync(
        string host,
        int port,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        throw new InvalidOperationException("unreachable");
    }
}

internal sealed class FakeScrcpySocket : IScrcpySocket
{
    private readonly Channel<byte[]> _incoming =
        Channel.CreateUnbounded<byte[]>();
    private readonly object _writesGate = new();
    private readonly List<byte[]> _writes = new();
    private byte[] _current = Array.Empty<byte>();
    private int _offset;
    private int _closed;

    public bool IsOpen => Volatile.Read(ref _closed) == 0;

    public IReadOnlyList<byte[]> Writes
    {
        get
        {
            lock (_writesGate)
            {
                return _writes.ToArray();
            }
        }
    }

    public void Feed(params byte[] bytes)
    {
        if (bytes.Length > 0)
        {
            _incoming.Writer.TryWrite(bytes);
        }
    }

    public async ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            if (_offset < _current.Length)
            {
                var count = Math.Min(
                    buffer.Length,
                    _current.Length - _offset);
                _current.AsSpan(_offset, count).CopyTo(buffer.Span);
                _offset += count;
                return count;
            }

            if (!await _incoming.Reader.WaitToReadAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw new EndOfStreamException("fake socket closed");
            }

            if (_incoming.Reader.TryRead(out var next))
            {
                _current = next;
                _offset = 0;
            }
        }
    }

    public ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken)
    {
        lock (_writesGate)
        {
            _writes.Add(buffer.Span.ToArray());
        }

        return ValueTask.CompletedTask;
    }

    public void Close()
    {
        if (Interlocked.Exchange(ref _closed, 1) == 0)
        {
            _incoming.Writer.TryComplete();
        }
    }

    public ValueTask DisposeAsync()
    {
        Close();
        return ValueTask.CompletedTask;
    }
}
