using TXZRemote.Infrastructure.Tts;
using Xunit;

namespace TXZRemote.Infrastructure.Tests.Tts;

public sealed class Mp3PcmDecoderTests
{
    [Fact]
    public void AddsLeadAndTailSilence()
    {
        var decoder = new Mp3PcmDecoder();
        var pcm = new short[] { 1, 2, 3 };

        var padded = decoder.ApplySilencePadding(pcm);

        Assert.Equal(
            Mp3PcmDecoder.LeadSamples + pcm.Length + Mp3PcmDecoder.TailSamples,
            padded.Length
        );
        Assert.All(
            padded[..Mp3PcmDecoder.LeadSamples],
            value => Assert.Equal(0, value)
        );
        Assert.True(
            pcm.SequenceEqual(
                padded[Mp3PcmDecoder.LeadSamples..^Mp3PcmDecoder.TailSamples]
            )
        );
        Assert.All(
            padded[^Mp3PcmDecoder.TailSamples..],
            value => Assert.Equal(0, value)
        );
    }

    [Fact]
    public void Resamples24KTo48KAndConvertsToPcm16()
    {
        var decoder = new Mp3PcmDecoder();
        var pcm = decoder.ResampleToPcm16(
            new[] { 0f, 0.5f, -1f, 1f },
            24_000
        );

        Assert.Equal(8, pcm.Length);
        Assert.Equal(0, pcm[0]);
        Assert.Equal(16_384, pcm[2]);
        Assert.Equal(-32_768, pcm[4]);
        Assert.Equal(32_767, pcm[6]);
    }

    [Fact]
    public void RejectsEmptyOrInvalidMp3Data()
    {
        var decoder = new Mp3PcmDecoder();

        Assert.Throws<Mp3DecodeException>(
            () =>
            {
                _ = decoder.DecodeToPcm16(ReadOnlyMemory<byte>.Empty);
            }
        );
        Assert.Throws<Mp3DecodeException>(
            () =>
            {
                _ = decoder.DecodeToPcm16(new byte[] { 1, 2, 3 });
            }
        );
    }

    [Fact]
    public async Task HonorsCancellationBeforeDecode()
    {
        var decoder = new Mp3PcmDecoder();
        using var source = new CancellationTokenSource();
        source.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => decoder.DecodeToPcm16Async(
                new byte[] { 1, 2, 3 },
                cancellationToken: source.Token
            )
        );
    }
}
