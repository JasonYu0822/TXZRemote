using TXZRemote.Media.Interop;
using Xunit;

namespace TXZRemote.Media.Tests.Interop;

public sealed class H264BitstreamTests
{
    [Fact]
    public void DetectsAnnexBAndNormalizesAvccToAnnexB()
    {
        Assert.Equal(
            H264MftInputFormat.AnnexB,
            H264MftInputPolicy.SelectedFormat);
        var annexB = new byte[]
        {
            0, 0, 0, 1, 0x67, 0x42, 0x00, 0x1E,
            0, 0, 0, 1, 0x68, 0xCE, 0x3C, 0x80,
            0, 0, 0, 1, 0x65, 0x88
        };
        var avcc = new byte[]
        {
            0, 0, 0, 4, 0x67, 0x42, 0x00, 0x1E,
            0, 0, 0, 4, 0x68, 0xCE, 0x3C, 0x80,
            0, 0, 0, 2, 0x65, 0x88
        };

        Assert.Equal(
            H264ByteStreamFormat.AnnexB,
            H264Bitstream.DetectFormat(annexB));
        Assert.Equal(
            H264ByteStreamFormat.Avcc,
            H264Bitstream.DetectFormat(avcc));
        Assert.True(
            H264Bitstream.NormalizeToAnnexB(avcc).SequenceEqual(annexB));
        Assert.True(
            H264Bitstream.NormalizeToAnnexB(annexB).SequenceEqual(annexB));
    }

    [Fact]
    public void KeepsRawNalFallbackAndSingleNalLengthPrefixedData()
    {
        var raw = new byte[] { 0x65, 0x88, 0x84 };
        Assert.Equal(
            H264ByteStreamFormat.RawNalUnit,
            H264Bitstream.DetectFormat(raw));
        Assert.True(
            H264Bitstream.NormalizeToAnnexB(raw).SequenceEqual(
                new byte[] { 0, 0, 0, 1, 0x65, 0x88, 0x84 }));

        var lengthPrefixed = new byte[]
        {
            0, 0, 0, 3, 0x65, 0x88, 0x84
        };
        Assert.Equal(
            H264ByteStreamFormat.Avcc,
            H264Bitstream.DetectFormat(lengthPrefixed));
    }

    [Fact]
    public void BuildsAnnexBConfigOnlyFromSpsAndPps()
    {
        var config = new byte[]
        {
            0, 0, 0, 4, 0x67, 0x42, 0x00, 0x1E,
            0, 0, 0, 3, 0x68, 0xCE, 0x3C,
            0, 0, 0, 2, 0x65, 0x88
        };
        var annexB = H264Bitstream.BuildAnnexBConfig(config);

        Assert.True(
            annexB.SequenceEqual(new byte[]
            {
                0, 0, 0, 1, 0x67, 0x42, 0x00, 0x1E,
                0, 0, 0, 1, 0x68, 0xCE, 0x3C
            }));
        Assert.True(H264Bitstream.HasParameterSets(config));
        Assert.False(H264Bitstream.HasParameterSets(
            new byte[] { 0, 0, 0, 2, 0x65, 0x88 }));
    }

    [Fact]
    public void ParsesAvcDecoderConfigurationRecord()
    {
        var avcConfig = new byte[]
        {
            1, 0x42, 0x00, 0x1E, 0xFF, 0xE1,
            0, 4, 0x67, 0x42, 0x00, 0x1E,
            1, 0, 3, 0x68, 0xCE, 0x3C
        };
        var annexB = new byte[]
        {
            0, 0, 0, 1, 0x67, 0x42, 0x00, 0x1E,
            0, 0, 0, 1, 0x68, 0xCE, 0x3C
        };

        Assert.Equal(
            H264ByteStreamFormat.AvcDecoderConfigurationRecord,
            H264Bitstream.DetectFormat(avcConfig));
        Assert.True(
            H264Bitstream.BuildAnnexBConfig(avcConfig)
                .SequenceEqual(annexB));
        Assert.True(H264Bitstream.HasParameterSets(avcConfig));
    }

    [Fact]
    public void DetectsIdrByNalType()
    {
        var idr = new byte[]
        {
            0, 0, 0, 1, 0x65, 0x88
        };
        var nonIdr = new byte[]
        {
            0, 0, 0, 1, 0x41, 0x9A
        };

        Assert.True(H264Bitstream.IsKeyFrame(idr));
        Assert.False(H264Bitstream.IsKeyFrame(nonIdr));
    }

    [Fact]
    public void GateWaitsForKeyFrameAndInjectsConfigOnce()
    {
        var gate = new H264StreamGate();
        gate.AcceptConfig(new byte[]
        {
            0, 0, 0, 4, 0x67, 0x42, 0x00, 0x1E,
            0, 0, 0, 3, 0x68, 0xCE, 0x3C
        });

        var pFrame = new TXZRemote.Core.Domain.MirrorVideoPacket(
            new byte[] { 0, 0, 0, 2, 0x41, 0x9A },
            IsConfig: false,
            IsKeyFrame: false,
            PresentationTime: 1);
        Assert.False(gate.TryPrepare(pFrame, out var dropped));
        Assert.Null(dropped);
        Assert.True(gate.WaitingForKeyFrame);

        var idr = new TXZRemote.Core.Domain.MirrorVideoPacket(
            new byte[] { 0, 0, 0, 2, 0x65, 0x88 },
            IsConfig: false,
            IsKeyFrame: true,
            PresentationTime: 2);
        Assert.True(gate.TryPrepare(idr, out var prepared));
        Assert.NotNull(prepared);
        Assert.True(prepared!.IsKeyFrame);
        Assert.True(prepared.ResetDecoder);
        Assert.Equal((byte)0, prepared.AnnexB[0]);
        Assert.True(prepared.AnnexB.Contains((byte)0x67));
        Assert.True(prepared.AnnexB.Contains((byte)0x65));

        var next = new TXZRemote.Core.Domain.MirrorVideoPacket(
            new byte[] { 0, 0, 0, 2, 0x41, 0x9A },
            IsConfig: false,
            IsKeyFrame: false,
            PresentationTime: 3);
        Assert.True(gate.TryPrepare(next, out var second));
        Assert.False(second!.IsKeyFrame);
        Assert.False(second.ResetDecoder);
    }

    [Fact]
    public void GateRestartsAtNextKeyFrameAfterDecoderFailure()
    {
        var gate = new H264StreamGate();
        gate.AcceptConfig(new byte[]
        {
            0, 0, 0, 4, 0x67, 0x42, 0x00, 0x1E,
            0, 0, 0, 3, 0x68, 0xCE, 0x3C
        });
        var idr = new TXZRemote.Core.Domain.MirrorVideoPacket(
            new byte[] { 0, 0, 0, 2, 0x65, 0x88 },
            IsConfig: false,
            IsKeyFrame: true,
            PresentationTime: 1);
        Assert.True(gate.TryPrepare(idr, out _));

        gate.RestartAtNextKeyFrame();
        var pFrame = new TXZRemote.Core.Domain.MirrorVideoPacket(
            new byte[] { 0, 0, 0, 2, 0x41, 0x9A },
            IsConfig: false,
            IsKeyFrame: false,
            PresentationTime: 2);
        Assert.False(gate.TryPrepare(pFrame, out _));
        Assert.True(gate.WaitingForKeyFrame);

        Assert.True(gate.TryPrepare(idr, out var recovered));
        Assert.True(recovered!.ResetDecoder);
        Assert.Contains((byte)0x67, recovered.AnnexB);
        Assert.Contains((byte)0x65, recovered.AnnexB);
    }

    [Fact]
    public void FrameQueueReportsMfProbeAndReturnsFalseUntilReady()
    {
        var presenter = new FakeNv12Presenter();
        var probe = new FakeH264Probe
        {
            Result = new MfProbeResult(
                MfProbeStatus.Ready,
                "fake MFT",
                "fake",
                null,
                1080,
                1920,
                1080,
                1920,
                "NV12")
        };

        var queue = new MirrorFrameQueue(presenter, probe);
        queue.Accept(
            new TXZRemote.Core.Domain.MirrorVideoPacket(
                new byte[]
                {
                    0, 0, 0, 4, 0x67, 0x42, 0x00, 0x1E,
                    0, 0, 0, 3, 0x68, 0xCE, 0x3C
                },
                IsConfig: true,
                IsKeyFrame: false,
                PresentationTime: 0),
            new TXZRemote.Core.Domain.VideoSize(1080, 1920));
        Assert.Equal(1, queue.Status.PacketsDropped);
        queue.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    private sealed class FakeH264Probe : IH264DecoderProbe
    {
        public MfProbeResult Result { get; set; } = new(
            MfProbeStatus.Unsupported,
            "fake",
            null,
            null,
            0,
            0,
            0,
            0,
            "");

        public Task<MfProbeResult> ProbeAsync(
            H264ProbeRequest request,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Result);
        }
    }

    private sealed class FakeNv12Presenter : INv12Presenter
    {
        public event Action<string>? Failed
        {
            add { }
            remove { }
        }

        public bool IsReady => true;

        public string Backend => "fake";

        public void Present(Nv12Frame frame)
        {
        }

        public void Clear()
        {
        }

        public void Dispose()
        {
        }
    }
}
