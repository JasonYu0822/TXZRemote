using System.Runtime.InteropServices;
using TXZRemote.Core.Domain;
using TXZRemote.Media.Interop;

namespace TXZRemote.Media.Interop.MediaFoundation;

internal static class MediaFoundationH264MftProbe
{
    public static MfProbeResult Probe(
        H264ProbeRequest request,
        CancellationToken cancellationToken)
    {
        var transform = CreateDecoder();
        try
        {
            // H264StreamGate prepends SPS/PPS in-band. The MFT input samples
            // are consequently Annex-B access units, not length-prefixed AVCC.
            var inputType = CreateInputTypeForSession(request.VideoSize);
            try
            {
                transform.SetInputType(0, inputType, 0);
            }
            finally
            {
                ReleaseComObject(inputType);
            }

            var outputType = SetOutputTypeNv12(transform, request.VideoSize);
            cancellationToken.ThrowIfCancellationRequested();
            var subtypeKey = MfGuids.MfMtSubtype;
            Guid outputSubtype;
            var width = 0;
            var height = 0;
            try
            {
                outputType.GetGUID(ref subtypeKey, out outputSubtype);
                try
                {
                    var frameSizeKey = MfGuids.MfMtFrameSize;
                    outputType.GetUINT64(
                        ref frameSizeKey,
                        out var packedSize);
                    width = (int)(packedSize >> 32);
                    height = (int)(packedSize & 0xffff_ffff);
                }
                catch
                {
                }
            }
            finally
            {
                ReleaseComObject(outputType);
            }

            if (width <= 0 || height <= 0)
            {
                width = request.VideoSize.Width;
                height = request.VideoSize.Height;
            }
            var subtypeName = outputSubtype == MfGuids.MfVideoFormatNv12
                ? "NV12"
                : outputSubtype.ToString("D");

            return new MfProbeResult(
                MfProbeStatus.Ready,
                $"H.264 MFT 类型协商通过（Annex-B → {subtypeName}）",
                "CMSH264DecoderMFT",
                null,
                request.VideoSize.Width,
                request.VideoSize.Height,
                width,
                height,
                subtypeName);
        }
        finally
        {
            ReleaseComObject(transform);
        }
    }

    public static IMFTransform CreateDecoder()
    {
        var clsid = MfGuids.Cmsh264DecoderMft;
        var iid = typeof(IMFTransform).GUID;
        var hr = CoCreateInstance(
            ref clsid,
            nint.Zero,
            1,
            ref iid,
            out var pointer);
        MfPlatform.ThrowIfFailed(hr);
        try
        {
            return (IMFTransform)Marshal.GetObjectForIUnknown(pointer);
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    public static IMFMediaType CreateInputTypeForSession(VideoSize size)
    {
        var mediaType = MfPlatform.CreateMediaType();
        var majorKey = MfGuids.MfMtMajorType;
        var videoValue = MfGuids.VideoFormat;
        mediaType.SetGUID(ref majorKey, ref videoValue);
        var subtypeKey = MfGuids.MfMtSubtype;
        var h264Value = MfGuids.MfVideoFormatH264;
        mediaType.SetGUID(ref subtypeKey, ref h264Value);
        var frameSizeKey = MfGuids.MfMtFrameSize;
        mediaType.SetUINT64(
            ref frameSizeKey,
            PackSize(size.Width, size.Height));
        var frameRateKey = MfGuids.MfMtFrameRate;
        mediaType.SetUINT64(
            ref frameRateKey,
            PackRate(60, 1));
        var fixedSizeKey = MfGuids.MfMtFixedSizeSamples;
        mediaType.SetUINT32(ref fixedSizeKey, 0);
        var temporalKey = MfGuids.MfMtTemporalCompression;
        mediaType.SetUINT32(ref temporalKey, 1);
        var independentKey = MfGuids.MfMtAllSamplesIndependent;
        mediaType.SetUINT32(ref independentKey, 0);
        var interlaceKey = MfGuids.MfMtInterlaceMode;
        mediaType.SetUINT32(ref interlaceKey, 2);
        return mediaType;
    }

    public static IMFMediaType SetOutputTypeNv12(
        IMFTransform transform,
        VideoSize size)
    {
        var outputType = MfPlatform.CreateMediaType();
        var majorKey = MfGuids.MfMtMajorType;
        var videoValue = MfGuids.VideoFormat;
        outputType.SetGUID(ref majorKey, ref videoValue);
        var subtypeKey = MfGuids.MfMtSubtype;
        var nv12Value = MfGuids.MfVideoFormatNv12;
        outputType.SetGUID(ref subtypeKey, ref nv12Value);
        var interlaceKey = MfGuids.MfMtInterlaceMode;
        outputType.SetUINT32(ref interlaceKey, 2);
        var frameSizeKey = MfGuids.MfMtFrameSize;
        outputType.SetUINT64(
            ref frameSizeKey,
            PackSize(size.Width, size.Height));
        try
        {
            transform.SetOutputType(0, outputType, 0);
            return outputType;
        }
        catch
        {
            ReleaseComObject(outputType);
        }

        for (uint index = 0; ; index++)
        {
            IMFMediaType candidate;
            try
            {
                transform.GetOutputAvailableType(
                    0,
                    index,
                    out candidate);
            }
            catch
            {
                break;
            }

            var candidateSubtypeKey = MfGuids.MfMtSubtype;
            candidate.GetGUID(
                ref candidateSubtypeKey,
                out var candidateSubtype);
            if (candidateSubtype != MfGuids.MfVideoFormatNv12)
            {
                ReleaseComObject(candidate);
                continue;
            }

            try
            {
                transform.SetOutputType(0, candidate, 0);
                return candidate;
            }
            catch
            {
                ReleaseComObject(candidate);
            }
        }

        throw new InvalidOperationException(
            "CMSH264DecoderMFT 没有可用的 NV12 输出类型");
    }

    public static ulong PackSize(int width, int height)
    {
        return ((ulong)(uint)width << 32) |
               (uint)height;
    }

    public static ulong PackRate(int numerator, int denominator)
    {
        return ((ulong)(uint)numerator << 32) |
               (uint)denominator;
    }

    private static void ReleaseComObject(object value)
    {
        try
        {
            Marshal.FinalReleaseComObject(value);
        }
        catch
        {
        }
    }

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoCreateInstance(
        ref Guid clsid,
        nint outer,
        uint classContext,
        ref Guid iid,
        out nint instance);
}
