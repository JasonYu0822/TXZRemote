namespace TXZRemote.Core.Abstractions;

public interface IPcmSpeechSynthesizer
{
    Task<short[]> SynthesizePcm16Async(
        string text,
        string voiceId,
        CancellationToken cancellationToken = default);
}
