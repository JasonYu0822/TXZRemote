using NLayer;

namespace TXZRemote.Infrastructure.Tts;

public sealed class Mp3DecodeException : Exception
{
    public Mp3DecodeException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

public sealed class Mp3PcmDecoder
{
    public const int TargetSampleRate = 48_000;
    public const int LeadSamples = 48_000 * 120 / 1_000;
    public const int TailSamples = 48_000 * 300 / 1_000;

    public short[] DecodeToPcm16(
        ReadOnlyMemory<byte> mp3,
        bool includeSilence = true,
        CancellationToken cancellationToken = default)
    {
        if (mp3.IsEmpty)
        {
            throw new Mp3DecodeException("合成音频为空");
        }

        try
        {
            using var stream = new MemoryStream(mp3.ToArray(), writable: false);
            using var mpeg = new MpegFile(stream);
            var channels = mpeg.Channels;
            if (channels <= 0)
            {
                throw new Mp3DecodeException("MP3 声道数无效");
            }

            var samples = new List<float>();
            var buffer = new float[8_192 * channels];
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = mpeg.ReadSamples(buffer, 0, buffer.Length);
                if (read <= 0)
                {
                    break;
                }

                for (var index = 0; index < read; index += channels)
                {
                    var total = 0f;
                    for (var channel = 0; channel < channels; channel += 1)
                    {
                        total += buffer[index + channel];
                    }

                    samples.Add(total / channels);
                }
            }

            if (samples.Count == 0)
            {
                throw new Mp3DecodeException("合成音频没有解码出 PCM 数据");
            }

            var pcm = ResampleToPcm16(samples.ToArray(), mpeg.SampleRate);
            return includeSilence ? ApplySilencePadding(pcm) : pcm;
        }
        catch (Mp3DecodeException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception error)
        {
            throw new Mp3DecodeException(
                $"MP3 解码失败\n{error.Message}",
                error
            );
        }
    }

    public Task<short[]> DecodeToPcm16Async(
        ReadOnlyMemory<byte> mp3,
        bool includeSilence = true,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(
            () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return DecodeToPcm16(
                    mp3,
                    includeSilence,
                    cancellationToken
                );
            },
            cancellationToken
        );
    }

    public short[] ResampleToPcm16(
        ReadOnlySpan<float> mono,
        int sourceSampleRate)
    {
        if (mono.Length == 0)
        {
            return [];
        }

        if (sourceSampleRate <= 0)
        {
            throw new Mp3DecodeException("MP3 采样率无效");
        }

        var outputLength = Math.Max(
            1,
            (int)Math.Ceiling(mono.Length * (double)TargetSampleRate / sourceSampleRate)
        );
        var output = new short[outputLength];
        if (sourceSampleRate == TargetSampleRate)
        {
            for (var index = 0; index < mono.Length; index += 1)
            {
                output[index] = FloatToPcm16(mono[index]);
            }

            return output;
        }

        for (var index = 0; index < outputLength; index += 1)
        {
            var sourcePosition = index * (double)sourceSampleRate / TargetSampleRate;
            var left = Math.Min((int)sourcePosition, mono.Length - 1);
            var right = Math.Min(left + 1, mono.Length - 1);
            var fraction = sourcePosition - left;
            var sample =
                mono[left] + ((mono[right] - mono[left]) * (float)fraction);
            output[index] = FloatToPcm16(sample);
        }

        return output;
    }

    public short[] ApplySilencePadding(ReadOnlySpan<short> pcm)
    {
        var output = new short[LeadSamples + pcm.Length + TailSamples];
        pcm.CopyTo(output.AsSpan(LeadSamples));
        return output;
    }

    private static short FloatToPcm16(float sample)
    {
        var clamped = Math.Clamp(sample, -1f, 1f);
        var scaled = clamped < 0 ? clamped * 0x8000 : clamped * 0x7fff;
        return (short)Math.Floor(scaled + 0.5);
    }
}
