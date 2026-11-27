using System.Runtime.InteropServices;
using TXZRemote.Core.Domain;

namespace TXZRemote.Media.Interop.MediaFoundation;

/// <summary>
/// One persistent Media Foundation H.264 decoder instance. scrcpy packets
/// must be fed sequentially; the decoder keeps reference frames between
/// keyframes and is flushed when the stream gate requests a reset.
/// </summary>
public sealed class MediaFoundationH264Decoder : IDisposable
{
    private const uint OutputProvidesSamples = 0x00000100;
    private const uint OutputWholeSamples = 0x00000001;
    private const uint OutputFormatChange = 0x00000100;
    private const int MfETransformNeedMoreInput = unchecked((int)0xC00D6D72);
    private const int MfETransformStreamChange = unchecked((int)0xC00D6D61);

    private readonly MediaFoundationSession _session;
    private readonly IMFTransform _transform;
    private readonly object _gate = new();
    private MfTransformOutputStreamInfo _outputInfo;
    private int _width;
    private int _height;
    private int _stride;
    private bool _disposed;

    public MediaFoundationH264Decoder(
        VideoSize requestedSize,
        CancellationToken cancellationToken = default)
    {
        MediaFoundationSession? session = null;
        IMFTransform? transform = null;
        try
        {
            session = MfPlatform.Startup();
            if (!session.IsStarted)
            {
                throw new InvalidOperationException(session.Detail);
            }

            transform = MediaFoundationH264MftProbe.CreateDecoder();
            cancellationToken.ThrowIfCancellationRequested();
            var inputType =
                MediaFoundationH264MftProbe.CreateInputTypeForSession(
                    requestedSize);
            try
            {
                transform.SetInputType(0, inputType, 0);
            }
            finally
            {
                Release(inputType);
            }

            var outputType = MediaFoundationH264MftProbe.SetOutputTypeNv12(
                transform,
                requestedSize);
            try
            {
                ConfigureOutput(outputType, requestedSize);
            }
            finally
            {
                Release(outputType);
            }

            transform.ProcessMessage(
                (MfTransformMessageType)0x10000000,
                nint.Zero);
            transform.ProcessMessage(
                (MfTransformMessageType)0x10000003,
                nint.Zero);
            _session = session;
            _transform = transform;
            session = null;
            transform = null;
        }
        finally
        {
            Release(transform);
            session?.Dispose();
        }
    }

    public VideoSize OutputSize => new(_width, _height);

    public IReadOnlyList<Nv12Frame> Decode(
        H264MftPacket packet,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            cancellationToken.ThrowIfCancellationRequested();

            if (packet.ResetDecoder)
            {
                FlushCore();
            }

            var input = CreateInputSample(packet);
            try
            {
                try
                {
                    _transform.ProcessInput(0, input, 0);
                }
                catch (COMException)
                {
                    // A decoder may still have a queued output from the
                    // previous input. Drain it, then retry this input once.
                    DrainCore(cancellationToken);
                    _transform.ProcessInput(0, input, 0);
                }
            }
            finally
            {
                Release(input);
            }

            return DrainCore(cancellationToken);
        }
    }

    public void Flush()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            FlushCore();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            try
            {
                _transform.ProcessMessage(MfTransformMessageType.CommandFlush, nint.Zero);
            }
            catch
            {
            }

            Release(_transform);
            _session.Dispose();
        }
    }

    private void FlushCore()
    {
        _transform.ProcessMessage(MfTransformMessageType.CommandFlush, nint.Zero);
        _transform.ProcessMessage(
            (MfTransformMessageType)0x10000000,
            nint.Zero);
        _transform.ProcessMessage(
            (MfTransformMessageType)0x10000003,
            nint.Zero);
    }

    private IMFSample CreateInputSample(H264MftPacket packet)
    {
        var sample = MfPlatform.CreateSample();
        IMFMediaBuffer? buffer = null;
        try
        {
            buffer = MfPlatform.CreateMemoryBuffer((uint)packet.AnnexB.Length);
            buffer.Lock(out var pointer, out _, out _);
            try
            {
                Marshal.Copy(packet.AnnexB, 0, pointer, packet.AnnexB.Length);
            }
            finally
            {
                buffer.Unlock();
            }

            buffer.SetCurrentLength((uint)packet.AnnexB.Length);
            sample.AddBuffer(buffer);
            sample.SetSampleTime(packet.PresentationTime * 10L);
            sample.SetSampleDuration(0);
            return sample;
        }
        catch
        {
            Release(sample);
            throw;
        }
        finally
        {
            Release(buffer);
        }
    }

    private IReadOnlyList<Nv12Frame> DrainCore(
        CancellationToken cancellationToken)
    {
        var frames = new List<Nv12Frame>();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var providesSamples =
                (_outputInfo.Flags & OutputProvidesSamples) != 0;
            IMFSample? outputSample = null;
            nint samplePointer = nint.Zero;
            var bufferSize = Math.Max(
                _outputInfo.Size,
                (uint)(_stride * _height * 3 / 2 + 4096));
            if (!providesSamples)
            {
                outputSample = CreateOutputSample(bufferSize);
                samplePointer = Marshal.GetIUnknownForObject(outputSample);
            }

            var output = new MfOutputDataBuffer
            {
                Buffer = samplePointer
            };
            var outputPointer = Marshal.AllocHGlobal(
                Marshal.SizeOf<MfOutputDataBuffer>());
            try
            {
                Marshal.StructureToPtr(output, outputPointer, false);
                uint status;
                try
                {
                    _transform.ProcessOutput(
                        0,
                        1,
                        outputPointer,
                        out status);
                }
                catch (COMException error)
                    when (error.HResult == MfETransformNeedMoreInput)
                {
                    return frames;
                }
                catch (COMException error)
                    when (error.HResult == MfETransformStreamChange)
                {
                    RenegotiateOutput();
                    continue;
                }

                output = Marshal.PtrToStructure<MfOutputDataBuffer>(
                    outputPointer);
                if ((status & OutputFormatChange) != 0)
                {
                    RenegotiateOutput();
                    continue;
                }

                if (output.Buffer == nint.Zero)
                {
                    continue;
                }

                try
                {
                    if (outputSample is null)
                    {
                        outputSample = (IMFSample)Marshal.GetObjectForIUnknown(
                            output.Buffer);
                    }

                    var frame = CopyOutput(outputSample);
                    if (frame is not null)
                    {
                        frames.Add(frame);
                    }

                    if (output.Events != nint.Zero)
                    {
                        Marshal.Release(output.Events);
                    }
                }
                finally
                {
                    if (providesSamples)
                    {
                        Marshal.Release(output.Buffer);
                    }
                }
            }
            finally
            {
                if (samplePointer != nint.Zero)
                {
                    Marshal.Release(samplePointer);
                }

                Marshal.FreeHGlobal(outputPointer);
                Release(outputSample);
            }
        }
    }

    private IMFSample CreateOutputSample(uint bufferSize)
    {
        var sample = MfPlatform.CreateSample();
        IMFMediaBuffer? buffer = null;
        try
        {
            buffer = MfPlatform.CreateMemoryBuffer(bufferSize);
            sample.AddBuffer(buffer);
            return sample;
        }
        catch
        {
            Release(sample);
            throw;
        }
        finally
        {
            Release(buffer);
        }
    }

    private Nv12Frame? CopyOutput(IMFSample sample)
    {
        IMFMediaBuffer? buffer = null;
        try
        {
            sample.ConvertToContiguousBuffer(out buffer);
            buffer.Lock(out var pointer, out _, out var length);
            try
            {
                var required = _stride * _height * 3 / 2;
                if (length < required)
                {
                    var tightStride = _width;
                    var tightRequired = tightStride * _height * 3 / 2;
                    if (length < tightRequired)
                    {
                        return null;
                    }

                    _stride = tightStride;
                    required = tightRequired;
                }

                var pixels = new byte[required];
                Marshal.Copy(pointer, pixels, 0, required);
                sample.GetSampleTime(out var sampleTime);
                return new Nv12Frame(
                    pixels,
                    _width,
                    _height,
                    _stride,
                    sampleTime > 0 ? sampleTime / 10L : 0);
            }
            finally
            {
                buffer.Unlock();
            }
        }
        finally
        {
            Release(buffer);
        }
    }

    private void ConfigureOutput(
        IMFMediaType outputType,
        VideoSize requestedSize)
    {
        _transform.GetOutputStreamInfo(0, out _outputInfo);
        var width = requestedSize.Width;
        var height = requestedSize.Height;
        try
        {
            var frameSizeKey = MfGuids.MfMtFrameSize;
            outputType.GetUINT64(ref frameSizeKey, out var packedSize);
            var candidateWidth = (int)(packedSize >> 32);
            var candidateHeight = (int)(packedSize & 0xffff_ffff);
            if (candidateWidth > 0 && candidateHeight > 0)
            {
                width = candidateWidth;
                height = candidateHeight;
            }
        }
        catch
        {
        }

        _width = width;
        _height = height;
        _stride = MfPlatform.StrideForNv12(width);
        try
        {
            var strideKey = MfGuids.MfMtDefaultStride;
            outputType.GetUINT32(ref strideKey, out var declaredStride);
            var signedStride = unchecked((int)declaredStride);
            if (signedStride != 0)
            {
                _stride = Math.Abs(signedStride);
            }
        }
        catch
        {
        }

        if ((_outputInfo.Flags & OutputWholeSamples) == 0 &&
            _outputInfo.Size == 0)
        {
            _outputInfo.Size = (uint)(_stride * height * 3 / 2);
        }
    }

    private void RenegotiateOutput()
    {
        var size = new VideoSize(_width, _height);
        var outputType = MediaFoundationH264MftProbe.SetOutputTypeNv12(
            _transform,
            size);
        ConfigureOutput(outputType, size);
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(MediaFoundationH264Decoder));
        }
    }

    private static void Release(object? value)
    {
        if (value is null)
        {
            return;
        }

        try
        {
            Marshal.ReleaseComObject(value);
        }
        catch
        {
        }
    }
}
