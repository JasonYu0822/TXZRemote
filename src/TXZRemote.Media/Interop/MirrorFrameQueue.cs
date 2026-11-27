using TXZRemote.Core.Domain;
using TXZRemote.Media.Interop.MediaFoundation;
using System.Threading.Channels;

namespace TXZRemote.Media.Interop;

public sealed record MirrorFramePipelineStatus(
    bool ProbeReady,
    string ProbeDetail,
    int PacketsAccepted,
    int PacketsDropped,
    int FramesQueued,
    int FramesDropped);

/// <summary>
/// Decouples the scrcpy packet callback from the UI. Decoding/rendering
/// remains replaceable; the queue only enforces a bounded latest-frame policy.
/// </summary>
public sealed class MirrorFrameQueue : IAsyncDisposable
{
    private readonly INv12Presenter _presenter;
    private readonly IH264DecoderProbe _probe;
    private readonly int _capacity;
    private readonly object _gate = new();
    private readonly H264StreamGate _streamGate = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Channel<DecodeWork> _decodeQueue =
        Channel.CreateBounded<DecodeWork>(
            new BoundedChannelOptions(60)
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true,
                SingleWriter = false
            });
    private readonly Task _decodeTask;
    private readonly Queue<Nv12Frame> _frames = new();

    private VideoSize? _videoSize;
    private byte[]? _configPayload;
    private MfProbeResult? _probeResult;
    private bool _firstFrameReported;
    private int _packetsAccepted;
    private int _packetsDropped;
    private int _framesDropped;
    private int _probeStart;
    private int _generation;
    private string? _decodeError;
    private int _disposed;

    public MirrorFrameQueue(
        INv12Presenter presenter,
        IH264DecoderProbe probe,
        int capacity = 3)
    {
        _presenter = presenter;
        _probe = probe;
        _capacity = Math.Max(1, capacity);
        _decodeTask = Task.Run(DecodeLoopAsync);
    }

    public event Action<MfProbeResult>? ProbeCompleted;
    public event Action<Nv12Frame>? FirstFrame;
    public event Action<string>? PipelineFailed;

    public bool HasFirstFrame
    {
        get
        {
            lock (_gate)
            {
                return _firstFrameReported;
            }
        }
    }

    public MirrorFramePipelineStatus Status
    {
        get
        {
            lock (_gate)
            {
                return new MirrorFramePipelineStatus(
                    _probeResult?.Status == MfProbeStatus.Ready,
                    _probeResult?.Detail ?? "尚未探测",
                    _packetsAccepted,
                    _packetsDropped,
                    _frames.Count,
                    _framesDropped);
            }
        }
    }

    public void Accept(MirrorVideoPacket packet, VideoSize size)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        lock (_gate)
        {
            var sizeChanged = _videoSize != size;
            _videoSize = size;
            if (packet.IsConfig)
            {
                _configPayload = packet.Payload.Span.ToArray();
            }

            if (sizeChanged)
            {
                _streamGate.Reset();
                _probeResult = null;
                Volatile.Write(ref _probeStart, 0);
                Interlocked.Increment(ref _generation);
            }
        }

        bool hasConfig;
        lock (_gate)
        {
            hasConfig = _configPayload is not null;
        }

        if (hasConfig &&
            Volatile.Read(ref _probeStart) == 0 &&
            Interlocked.CompareExchange(ref _probeStart, 1, 0) == 0)
        {
            _ = ProbeAsync(size);
        }

        if (!_streamGate.TryPrepare(packet, out var mftPacket) ||
            mftPacket is null)
        {
            lock (_gate)
            {
                _packetsDropped++;
            }

            return;
        }

        lock (_gate)
        {
            _packetsAccepted++;
        }

        var work = new DecodeWork(
            Volatile.Read(ref _generation),
            size,
            mftPacket,
            IsReset: false);
        if (!_decodeQueue.Writer.TryWrite(work))
        {
            lock (_gate)
            {
                _packetsDropped++;
                _streamGate.RestartAtNextKeyFrame();
                Interlocked.Increment(ref _generation);
            }
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _frames.Clear();
            _streamGate.Reset();
            _videoSize = null;
            _configPayload = null;
            _probeResult = null;
            _firstFrameReported = false;
            _decodeError = null;
            Volatile.Write(ref _probeStart, 0);
            Interlocked.Increment(ref _generation);
        }

        _presenter.Clear();
        _decodeQueue.Writer.TryWrite(new DecodeWork(
            Volatile.Read(ref _generation),
            null,
            null,
            IsReset: true));
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _decodeQueue.Writer.TryComplete();
        _lifetime.Cancel();
        try
        {
            await _decodeTask.WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch
        {
        }
        _presenter.Dispose();
    }

    private async Task ProbeAsync(VideoSize size)
    {
        byte[]? config;
        lock (_gate)
        {
            config = _configPayload is null
                ? null
                : (byte[])_configPayload.Clone();
        }

        if (config is null)
        {
            return;
        }

        MfProbeResult result;
        try
        {
            result = await _probe.ProbeAsync(
                    new H264ProbeRequest(size, config),
                    _lifetime.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception exception)
        {
            result = new MfProbeResult(
                MfProbeStatus.Failed,
                exception.Message,
                null,
                null,
                size.Width,
                size.Height,
                0,
                0,
                string.Empty);
        }

        lock (_gate)
        {
            if (_videoSize != size)
            {
                return;
            }

            _probeResult = result;
        }

        try
        {
            ProbeCompleted?.Invoke(result);
        }
        catch
        {
        }
    }

    public bool TryEnqueueFrame(Nv12Frame frame)
    {
        lock (_gate)
        {
            if (_frames.Count >= _capacity)
            {
                _frames.Dequeue();
                _framesDropped++;
            }

            _frames.Enqueue(frame);
            return true;
        }
    }

    public bool TryDequeueFrame(out Nv12Frame? frame)
    {
        lock (_gate)
        {
            if (_frames.Count == 0)
            {
                frame = null;
                return false;
            }

            frame = _frames.Dequeue();
            return true;
        }
    }

    private async Task DecodeLoopAsync()
    {
        MediaFoundationH264Decoder? decoder = null;
        VideoSize? decoderSize = null;
        try
        {
            while (await _decodeQueue.Reader.WaitToReadAsync(_lifetime.Token))
            {
                while (_decodeQueue.Reader.TryRead(out var work))
                {
                    if (work.IsReset)
                    {
                        decoder?.Dispose();
                        decoder = null;
                        decoderSize = null;
                        continue;
                    }

                    if (work.Generation != Volatile.Read(ref _generation) ||
                        work.Packet is null ||
                        work.Size is null)
                    {
                        continue;
                    }

                    try
                    {
                        if (decoder is null || decoderSize != work.Size)
                        {
                            decoder?.Dispose();
                            decoder = new MediaFoundationH264Decoder(
                                work.Size,
                                _lifetime.Token);
                            decoderSize = work.Size;
                        }

                        var frames = decoder.Decode(
                            work.Packet,
                            _lifetime.Token);
                        if (work.Generation !=
                            Volatile.Read(ref _generation))
                        {
                            continue;
                        }

                        foreach (var frame in frames)
                        {
                            TryEnqueueFrame(frame);
                            _presenter.Present(frame);
                            var report = false;
                            lock (_gate)
                            {
                                if (!_firstFrameReported)
                                {
                                    _firstFrameReported = true;
                                    report = true;
                                }
                            }

                            if (report)
                            {
                                FirstFrame?.Invoke(frame);
                            }
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                    catch (Exception error)
                    {
                        decoder?.Dispose();
                        decoder = null;
                        decoderSize = null;
                        _streamGate.RestartAtNextKeyFrame();
                        if (!string.Equals(
                                _decodeError,
                                error.Message,
                                StringComparison.Ordinal))
                        {
                            _decodeError = error.Message;
                            PipelineFailed?.Invoke(
                                $"H.264 解码失败：{error.Message}");
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            PipelineFailed?.Invoke(
                $"H.264 解码线程失败：{error.Message}");
        }
        finally
        {
            decoder?.Dispose();
        }
    }

    private sealed record DecodeWork(
        int Generation,
        VideoSize? Size,
        H264MftPacket? Packet,
        bool IsReset);
}
