using System.Text;
using TXZRemote.Core.Abstractions;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Tts;
using TXZRemote.Media.VirtualMic;

namespace TXZRemote.Media.Tests.VirtualMic;

internal sealed class FakeVirtualMicAdbRunner : IAdbRunner
{
    private readonly object _callsGate = new();
    private readonly List<IReadOnlyList<string>> _calls = new();

    public string? BinaryPath { get; set; } = "fake-adb.exe";

    public string SourceName => "fake";

    public string? OverrideProblem => null;

    public string ForwardPort { get; set; } = "45678";

    public string RoutingOutput { get; set; } = string.Empty;

    public Func<IReadOnlyList<string>, AdbResult>? Handler { get; set; }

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

        if (Handler is not null)
        {
            return Task.FromResult(Handler(copy));
        }

        if (copy.Contains("forward") &&
            !copy.Contains("--remove"))
        {
            return Task.FromResult(Success(ForwardPort));
        }

        if (copy.Contains("dumpsys") &&
            copy.Contains("media.audio_policy"))
        {
            return Task.FromResult(Success(RoutingOutput));
        }

        return Task.FromResult(Success(string.Empty));
    }

    public Task<string?> ReadVersionAsync(
        CancellationToken cancellationToken)
    {
        return Task.FromResult<string?>("fake");
    }

    public static AdbResult Success(string stdout)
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

    public static AdbResult Failure(string stderr)
    {
        var bytes = Encoding.UTF8.GetBytes(stderr);
        return new AdbResult(
            "adb",
            1,
            Array.Empty<byte>(),
            bytes,
            string.Empty,
            stderr,
            stderr,
            false);
    }
}

internal sealed class FakeVirtualMicProcessLauncher
    : IVirtualMicProcessLauncher
{
    private Action<string>? _onOutput;
    private Action<int?>? _onExited;

    public FakeVirtualMicProcess Process { get; } = new();

    public TaskCompletionSource<bool> Started { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public IReadOnlyList<string>? LastArguments { get; private set; }

    public IVirtualMicProcess Start(
        string executablePath,
        IReadOnlyList<string> arguments,
        Action<string> onOutputLine,
        Action<int?> onExited)
    {
        LastArguments = arguments.ToArray();
        _onOutput = onOutputLine;
        _onExited = onExited;
        Started.TrySetResult(true);
        return Process;
    }

    public void RaiseOutput(string line)
    {
        _onOutput?.Invoke(line);
    }

    public void RaiseExit(int? code)
    {
        Process.MarkExited(code);
        _onExited?.Invoke(code);
    }
}

internal sealed class FakeVirtualMicProcess : IVirtualMicProcess
{
    public bool HasExited { get; private set; }

    public int? ExitCode { get; private set; }

    public bool KillCalled { get; private set; }

    public void MarkExited(int? code)
    {
        HasExited = true;
        ExitCode = code;
    }

    public void Kill()
    {
        KillCalled = true;
        MarkExited(0);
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

internal sealed class FakeVirtualMicSocket : IVirtualMicSocket
{
    private int _closed;

    public FakeVirtualMicSocket(Stream? stream = null)
    {
        Buffer = stream ?? new MemoryStream();
    }

    public Stream Buffer { get; }

    public Stream Stream => Buffer;

    public bool IsOpen => Volatile.Read(ref _closed) == 0;

    public void Close()
    {
        Interlocked.Exchange(ref _closed, 1);
    }

    public ValueTask DisposeAsync()
    {
        Close();
        return ValueTask.CompletedTask;
    }
}

internal sealed class FakeVirtualMicConnector : IVirtualMicConnector
{
    private readonly Queue<IVirtualMicSocket> _sockets = new();
    private int _connectCalls;

    public FakeVirtualMicConnector(params IVirtualMicSocket[] sockets)
    {
        foreach (var socket in sockets)
        {
            _sockets.Enqueue(socket);
        }
    }

    public int ConnectCalls => Volatile.Read(ref _connectCalls);

    public Task<IVirtualMicSocket> ConnectAsync(
        string host,
        int port,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _connectCalls);
        if (_sockets.Count == 0)
        {
            throw new VirtualMicSessionException(
                VirtualMicSessionErrorKind.Socket,
                "没有 fake socket");
        }

        return Task.FromResult(_sockets.Dequeue());
    }
}

internal sealed class BlockingVirtualMicConnector : IVirtualMicConnector
{
    public TaskCompletionSource<bool> ConnectStarted { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task<IVirtualMicSocket> ConnectAsync(
        string host,
        int port,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        ConnectStarted.TrySetResult(true);
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        throw new InvalidOperationException("unreachable");
    }
}

internal sealed class FailingVirtualMicStream : Stream
{
    private int _writes;
    private readonly int _failOnWrite;

    public FailingVirtualMicStream(int failOnWrite)
    {
        _failOnWrite = failOnWrite;
    }

    public int Writes => Volatile.Read(ref _writes);

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => 0;

    public override long Position
    {
        get => 0;
        set => throw new NotSupportedException();
    }

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        throw new NotSupportedException();
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        throw new NotSupportedException();
    }

    public override void SetLength(long value)
    {
        throw new NotSupportedException();
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        WriteAsync(
                new ReadOnlyMemory<byte>(buffer, offset, count))
            .AsTask()
            .GetAwaiter()
            .GetResult();
    }

    public override ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        var write = Interlocked.Increment(ref _writes);
        if (write >= _failOnWrite)
        {
            throw new IOException("fake PCM write failure");
        }

        return ValueTask.CompletedTask;
    }
}

internal sealed class FakeVirtualMicSession : IVirtualMicSession
{
    private readonly object _gate = new();
    private readonly List<short[]> _enqueued = new();

    public FakeVirtualMicSession(string serial, int targetUid)
    {
        Serial = serial;
        TargetUid = targetUid;
    }

    public string Serial { get; }

    public int TargetUid { get; }

    public bool IsRunning { get; private set; }

    public bool IsReady { get; private set; }

    public int? ForwardedPort { get; private set; } = 45678;

    public int? RemotePid { get; private set; } = 1234;

    public int StartCalls { get; private set; }

    public int StopCalls { get; private set; }

    public int DisposeCalls { get; private set; }

    public int ClearCalls { get; private set; }

    public Exception? StartException { get; init; }

    public IReadOnlyList<VirtualMicRecord> RoutingRecords { get; set; } =
        Array.Empty<VirtualMicRecord>();

    public IReadOnlyList<short[]> Enqueued
    {
        get
        {
            lock (_gate)
            {
                return _enqueued.ToArray();
            }
        }
    }

    public event Action<string>? LogReceived;

    public event Action<string>? Terminated;

#pragma warning disable CS0067
    public event Action<long>? FramesSent;
#pragma warning restore CS0067

    public Task StartAsync(
        CancellationToken cancellationToken = default)
    {
        StartCalls++;
        if (StartException is not null)
        {
            return Task.FromException(StartException);
        }

        IsRunning = true;
        IsReady = true;
        return Task.CompletedTask;
    }

    public Task StopAsync(
        CancellationToken cancellationToken = default)
    {
        StopCalls++;
        IsRunning = false;
        IsReady = false;
        return Task.CompletedTask;
    }

    public void Enqueue(ReadOnlySpan<short> samples)
    {
        lock (_gate)
        {
            _enqueued.Add(samples.ToArray());
        }
    }

    public void ClearPendingAudio()
    {
        ClearCalls++;
    }

    public Task<IReadOnlyList<VirtualMicRecord>> RecordRoutingAsync(
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult(RoutingRecords);
    }

    public ValueTask DisposeAsync()
    {
        DisposeCalls++;
        IsRunning = false;
        return ValueTask.CompletedTask;
    }

    public void RaiseLog(string line)
    {
        LogReceived?.Invoke(line);
    }

    public void RaiseTerminated(string message)
    {
        Terminated?.Invoke(message);
    }
}

internal sealed class FakeVirtualMicSettings : IVirtualMicSettingsStore
{
    public string VirtualMicTargetPackage { get; private set; } =
        "com.txzing.voiceassistant";

    public string VirtualMicVoiceIdentifier { get; private set; } =
        EdgeTtsVoiceCatalog.DefaultVoiceId;

    public bool VirtualMicIsolateDeviceMicrophone { get; private set; }

    public string? VirtualMicMicIsolationPendingSerial { get; private set; }

    public void SetVirtualMicTargetPackage(string value)
    {
        VirtualMicTargetPackage = value;
    }

    public void SetVirtualMicVoiceIdentifier(string value)
    {
        VirtualMicVoiceIdentifier = value;
    }

    public void SetVirtualMicIsolateDeviceMicrophone(bool value)
    {
        VirtualMicIsolateDeviceMicrophone = value;
    }

    public void SetVirtualMicMicIsolationPendingSerial(string? value)
    {
        VirtualMicMicIsolationPendingSerial = value;
    }
}

internal sealed class FakeVirtualMicHost : IVirtualMicHost
{
    public FakeVirtualMicHost(
        FakeVirtualMicAdbRunner adb,
        FakeVirtualMicSettings settings)
    {
        Adb = adb;
        Settings = settings;
    }

    public IAdbRunner Adb { get; }

    public IVirtualMicSettingsStore Settings { get; }

    public string? TargetSerial { get; set; } = "S";

    public string? SelectedSerial { get; set; } = "S";

    public IReadOnlyList<AdbDevice> Devices { get; set; } =
        new[]
        {
            new AdbDevice("S", "device", null, null, null, null)
        };

    public bool Busy { get; private set; }

    public bool AdbMissing { get; set; }

    public int ChangedCount { get; private set; }

    public int BusyAcquired { get; private set; }

    public int BusyReleased { get; private set; }

    public bool Active { get; private set; }

    public string? ActiveSerial { get; private set; }

    public List<(LogLevel Level, string Text, string? Detail)> Logs
    {
        get;
    } = new();

    public bool MicMuted { get; set; }

    public bool AcquireBusy { get; set; } = true;

    public bool MicMuteCovers(string packageName)
    {
        return MicMuted;
    }

    public bool TryAcquireBusy()
    {
        if (!AcquireBusy || Busy)
        {
            return false;
        }

        Busy = true;
        BusyAcquired++;
        return true;
    }

    public void ReleaseBusy()
    {
        Busy = false;
        BusyReleased++;
    }

    public void SetVirtualMicActive(bool active, string? serial = null)
    {
        Active = active;
        ActiveSerial = active ? serial : null;
    }

    public void Log(LogLevel level, string text, string? detail = null)
    {
        Logs.Add((level, text, detail));
    }

    public void Changed()
    {
        ChangedCount++;
    }
}

internal sealed class FakePcmSpeechSynthesizer : IPcmSpeechSynthesizer
{
    public short[] Samples { get; set; } = Array.Empty<short>();

    public Exception? Exception { get; set; }

    public Task<short[]> SynthesizePcm16Async(
        string text,
        string voiceId,
        CancellationToken cancellationToken = default)
    {
        if (Exception is not null)
        {
            return Task.FromException<short[]>(Exception);
        }

        return Task.FromResult(Samples);
    }
}
