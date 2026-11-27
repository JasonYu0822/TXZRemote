using TXZRemote.Core.Domain;
using TXZRemote.Media.Interop.MediaFoundation;

namespace TXZRemote.Media.Interop;

public enum MfProbeStatus
{
    Unsupported,
    Ready,
    Failed
}

public sealed record MfProbeResult(
    MfProbeStatus Status,
    string Detail,
    string? DecoderName,
    bool? HardwareAccelerated,
    int InputWidth,
    int InputHeight,
    int OutputWidth,
    int OutputHeight,
    string OutputSubtype);

public interface IH264DecoderProbe
{
    Task<MfProbeResult> ProbeAsync(
        H264ProbeRequest request,
        CancellationToken cancellationToken = default);
}

public sealed record H264ProbeRequest(
    VideoSize VideoSize,
    byte[] ConfigPayload);

public sealed class MediaFoundationH264Probe : IH264DecoderProbe
{
    public async Task<MfProbeResult> ProbeAsync(
        H264ProbeRequest request,
        CancellationToken cancellationToken = default)
    {
        var probe = Task.Run(
            () => ProbeCore(request, cancellationToken),
            cancellationToken);
        return await probe.WaitAsync(
                TimeSpan.FromSeconds(10),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static MfProbeResult ProbeCore(
        H264ProbeRequest request,
        CancellationToken cancellationToken)
    {
        if (request.VideoSize.Width <= 0 ||
            request.VideoSize.Height <= 0)
        {
            return Failure("视频尺寸无效");
        }

        var config = H264Bitstream.BuildAnnexBConfig(
            request.ConfigPayload);
        if (config.Length == 0)
        {
            return Failure("没有可用的 SPS/PPS 参数集");
        }

        var session = MfPlatform.Startup();
        if (!session.IsStarted)
        {
            return new MfProbeResult(
                MfProbeStatus.Unsupported,
                session.Detail,
                null,
                null,
                request.VideoSize.Width,
                request.VideoSize.Height,
                0,
                0,
                string.Empty);
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = MediaFoundationH264MftProbe.Probe(
                request,
                cancellationToken);
            return result;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return Failure(exception.Message);
        }
        finally
        {
            session.Dispose();
        }
    }

    private static MfProbeResult Failure(string detail)
    {
        return new MfProbeResult(
            MfProbeStatus.Failed,
            detail,
            null,
            false,
            0,
            0,
            0,
            0,
            string.Empty);
    }
}
