namespace TXZRemote.Infrastructure.Tts;

public sealed class EdgeTtsSpeechService : TXZRemote.Core.Abstractions.IPcmSpeechSynthesizer
{
    private readonly EdgeTtsClient client;
    private readonly Mp3PcmDecoder decoder;

    public EdgeTtsSpeechService(
        EdgeTtsClient client,
        Mp3PcmDecoder? decoder = null)
    {
        this.client = client;
        this.decoder = decoder ?? new Mp3PcmDecoder();
    }

    public async Task<short[]> SynthesizePcm16Async(
        string text,
        string voiceId,
        CancellationToken cancellationToken = default)
    {
        var mp3 = await client.SynthesizeMp3Async(
            text,
            voiceId,
            cancellationToken
        ).ConfigureAwait(false);
        try
        {
            return await decoder.DecodeToPcm16Async(
                mp3,
                includeSilence: true,
                cancellationToken: cancellationToken
            ).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception error)
        {
            throw new EdgeTtsException(
                EdgeTtsErrorKind.Decode,
                string.Concat("合成音频解码失败\n", error.Message)
            );
        }
    }
}
