using System.Buffers.Binary;

namespace TXZRemote.Media.Audio;

public sealed record PcmStreamerOptions
{
    public Action<string>? OnFailure { get; init; }

    public Action<long>? OnFrames { get; init; }

    public TimeSpan FrameInterval { get; init; } =
        TimeSpan.FromMilliseconds(20);

    public TimeSpan WriteTimeout { get; init; } =
        TimeSpan.FromMilliseconds(600);
}

public sealed class PcmStreamer : IAsyncDisposable
{
    public const int SampleRate = 48_000;
    public const int Channels = 1;
    public const int FrameSamples = 960;
    public const int FrameBytes = FrameSamples * 2;
    public const int MaxQueuedSamples = SampleRate * 20;

    private readonly Stream _output;
    private readonly PcmStreamerOptions _options;
    private readonly object _gate = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    private short[] _pending = Array.Empty<short>();
    private int _readIndex;
    private bool _started;
    private bool _stopped;
    private bool _failed;
    private int _failureReported;
    private int _disposed;
    private long _totalFrames;
    private Task? _loopTask;

    public PcmStreamer(
        Stream output,
        PcmStreamerOptions? options = null)
    {
        _output = output;
        _options = options ?? new PcmStreamerOptions();
    }

    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _started && !_stopped && !_failed;
            }
        }
    }

    public bool IsFaulted
    {
        get
        {
            lock (_gate)
            {
                return _failed;
            }
        }
    }

    public long TotalFrames => Interlocked.Read(ref _totalFrames);

    public int QueuedSamples
    {
        get
        {
            lock (_gate)
            {
                return Math.Max(0, _pending.Length - _readIndex);
            }
        }
    }

    public string? FailureDetail { get; private set; }

    public event Action<string>? Failed;

    public void Start()
    {
        _ = StartAsync(CancellationToken.None);
    }

    public async Task StartAsync(
        CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        lock (_gate)
        {
            if (_started || _stopped || _failed)
            {
                return;
            }

            _started = true;
        }

        try
        {
            if (!await WriteNextFrameAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                await StopAsync(CancellationToken.None).ConfigureAwait(false);
                return;
            }
        }
        catch (OperationCanceledException)
        {
            await StopAsync(CancellationToken.None).ConfigureAwait(false);
            return;
        }
        catch (Exception exception)
        {
            FailOnce(
                $"向设备写入 PCM 失败（adb forward 可能已断开）\n{exception.Message}");
            await StopAsync(CancellationToken.None).ConfigureAwait(false);
            return;
        }

        if (Volatile.Read(ref _stopped))
        {
            return;
        }

        _loopTask = RunLoopAsync(_lifetime.Token);
    }

    public async Task<bool> WriteNextFrameAsync(
        CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _disposed) != 0 ||
            Volatile.Read(ref _stopped) ||
            Volatile.Read(ref _failureReported) != 0)
        {
            return false;
        }

        bool canWrite;
        try
        {
            canWrite = _output.CanWrite;
        }
        catch (Exception exception)
        {
            FailOnce(
                $"向设备写入 PCM 失败（socket 已关闭）\n{exception.Message}");
            return false;
        }

        if (!canWrite)
        {
            FailOnce("向设备写入 PCM 失败（socket 已关闭）");
            return false;
        }

        var frame = new byte[FrameBytes];
        lock (_gate)
        {
            var available = Math.Max(0, _pending.Length - _readIndex);
            var take = Math.Min(FrameSamples, available);
            for (var index = 0; index < take; index++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(
                    frame.AsSpan(index * 2, 2),
                    _pending[_readIndex + index]);
            }

            _readIndex += take;
            if (_readIndex > 96_000 &&
                _readIndex > _pending.Length / 2)
            {
                _pending = _pending[_readIndex..];
                _readIndex = 0;
            }
        }

        var acquired = false;
        try
        {
            await _writeGate.WaitAsync(cancellationToken)
                .ConfigureAwait(false);
            acquired = true;
            if (Volatile.Read(ref _stopped) ||
                Volatile.Read(ref _failureReported) != 0)
            {
                return false;
            }

            using var writeTimeout =
                CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken);
            if (_options.WriteTimeout > TimeSpan.Zero)
            {
                writeTimeout.CancelAfter(_options.WriteTimeout);
            }

            await _output.WriteAsync(frame, writeTimeout.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            FailOnce(
                $"向设备写入 PCM 失败（adb forward 可能已断开）\n{exception.Message}");
            return false;
        }
        finally
        {
            if (acquired)
            {
                _writeGate.Release();
            }
        }

        var total = Interlocked.Increment(ref _totalFrames);
        if (total % 50 == 0)
        {
            try
            {
                _options.OnFrames?.Invoke(total);
            }
            catch
            {
            }
        }

        return true;
    }

    public void Enqueue(ReadOnlySpan<short> samples)
    {
        if (samples.Length == 0 || Volatile.Read(ref _stopped))
        {
            return;
        }

        lock (_gate)
        {
            var existing = _pending.AsSpan(_readIndex);
            var total = existing.Length + samples.Length;
            if (total > MaxQueuedSamples)
            {
                var drop = total - MaxQueuedSamples;
                if (drop < existing.Length)
                {
                    existing = existing[drop..];
                }
                else
                {
                    samples = samples[(drop - existing.Length)..];
                    existing = default;
                }

                total = existing.Length + samples.Length;
            }

            var merged = new short[total];
            existing.CopyTo(merged.AsSpan());
            samples.CopyTo(merged.AsSpan(existing.Length));
            _pending = merged;
            _readIndex = 0;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _pending = Array.Empty<short>();
            _readIndex = 0;
        }
    }

    public async Task StopAsync(
        CancellationToken cancellationToken = default)
    {
        Task? loop;
        lock (_gate)
        {
            _stopped = true;
            _lifetime.Cancel();
            loop = _loopTask;
            _loopTask = null;
        }

        if (loop is not null)
        {
            await WaitWithoutThrowingAsync(
                    loop,
                    TimeSpan.FromSeconds(1))
                .ConfigureAwait(false);
        }
    }

    public void Stop()
    {
        _ = StopAsync(CancellationToken.None);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        _writeGate.Dispose();
    }

    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var timer = new PeriodicTimer(_options.FrameInterval);
            while (await timer.WaitForNextTickAsync(cancellationToken)
                       .ConfigureAwait(false))
            {
                if (!await WriteNextFrameAsync(cancellationToken)
                        .ConfigureAwait(false))
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            FailOnce(
                $"向设备写入 PCM 失败（adb forward 可能已断开）\n{exception.Message}");
        }
    }

    private void FailOnce(string detail)
    {
        if (Interlocked.Exchange(ref _failureReported, 1) != 0)
        {
            return;
        }

        var shouldReport = false;
        lock (_gate)
        {
            if (!_stopped)
            {
                _stopped = true;
                _failed = true;
                FailureDetail = detail;
                shouldReport = true;
            }
        }

        _lifetime.Cancel();
        if (!shouldReport)
        {
            return;
        }

        try
        {
            _options.OnFailure?.Invoke(detail);
        }
        catch
        {
        }

        try
        {
            Failed?.Invoke(detail);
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
