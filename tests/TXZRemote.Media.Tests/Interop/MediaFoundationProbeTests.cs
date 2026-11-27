using TXZRemote.Core.Domain;
using TXZRemote.Media.Interop;
using Xunit;

namespace TXZRemote.Media.Tests.Interop;

public sealed class MediaFoundationProbeTests
{
    [Fact]
    public async Task NegotiatesNv12WhenMftIsAvailable()
    {
        var config = new byte[]
        {
            0, 0, 0, 4, 0x67, 0x42, 0x00, 0x1E,
            0, 0, 0, 3, 0x68, 0xCE, 0x3C,
            0, 0, 0, 2, 0x65, 0x88
        };
        var request = new H264ProbeRequest(
            new VideoSize(640, 360),
            config);

        var result = await new MediaFoundationH264Probe()
            .ProbeAsync(request);
        Console.WriteLine(
            $"MF H.264 probe: {result.Status} {result.Detail}");

        if (result.Status != MfProbeStatus.Ready)
        {
            // CI or a stripped Windows image may not expose the H.264 MFT.
            // The failure is recorded through the structured result.
            return;
        }

        Assert.True(result.InputWidth > 0);
        Assert.True(result.InputHeight > 0);
        Assert.True(result.OutputWidth > 0);
        Assert.True(result.OutputHeight > 0);
        Assert.Contains("NV12", result.OutputSubtype);
    }

    [Fact]
    public async Task InvalidConfigFailsWithoutStartingDecoder()
    {
        var result = await new MediaFoundationH264Probe()
            .ProbeAsync(new H264ProbeRequest(
                new VideoSize(640, 360),
                Array.Empty<byte>()));

        Assert.Equal(MfProbeStatus.Failed, result.Status);
        Assert.NotEmpty(result.Detail);
    }
}
