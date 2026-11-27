using System.Text;
using TXZRemote.Core.Tts;

namespace TXZRemote.Infrastructure.Tts;

public enum EdgeTtsErrorKind
{
    EmptyText,
    Network,
    Service,
    EmptyAudio,
    Decode,
    Timeout
}

public sealed class EdgeTtsException : Exception
{
    public EdgeTtsException(EdgeTtsErrorKind kind, string message)
        : base(message)
    {
        Kind = kind;
    }

    public EdgeTtsErrorKind Kind { get; }
}

public sealed record EdgeSynthesisRequest(string Text, string VoiceId);

public sealed class EdgeTtsClient
{
    private readonly IEdgeWebSocketFactory socketFactory;
    private readonly TimeSpan timeout;
    private readonly Func<DateTimeOffset> utcNow;

    public EdgeTtsClient(
        IEdgeWebSocketFactory? socketFactory = null,
        TimeSpan? timeout = null,
        Func<DateTimeOffset>? utcNow = null)
    {
        this.socketFactory = socketFactory ?? new ClientWebSocketFactory();
        this.timeout = timeout ?? EdgeTtsProtocol.RequestTimeout;
        this.utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    public IReadOnlyList<EdgeTtsVoice> Voices => EdgeTtsVoiceCatalog.ChineseVoices;

    public Task<byte[]> SynthesizeAsync(
        EdgeSynthesisRequest request,
        CancellationToken cancellationToken = default)
    {
        return SynthesizeMp3Async(
            request.Text,
            request.VoiceId,
            cancellationToken
        );
    }

    public async Task<byte[]> SynthesizeMp3Async(
        string text,
        string voiceId,
        CancellationToken cancellationToken = default)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            throw new EdgeTtsException(EdgeTtsErrorKind.EmptyText, "请输入语音文本");
        }

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken
        );
        timeoutSource.CancelAfter(timeout);
        IEdgeWebSocket? socket = null;

        try
        {
            var now = utcNow();
            var timestamp = EdgeTtsProtocol.EdgeTimestamp(now);
            var headers = BuildHeaders();
            var nowSeconds = now.ToUnixTimeMilliseconds() / 1_000d;
            socket = await socketFactory.ConnectAsync(
                new Uri(EdgeTtsProtocol.BuildRequestUrl(nowSeconds)),
                headers,
                timeoutSource.Token
            ).ConfigureAwait(false);

            await socket.SendTextAsync(
                EdgeTtsProtocol.BuildSpeechConfigFrame(timestamp),
                timeoutSource.Token
            ).ConfigureAwait(false);
            await socket.SendTextAsync(
                EdgeTtsProtocol.BuildSsmlFrame(
                    trimmed,
                    voiceId,
                    timestamp: timestamp
                ),
                timeoutSource.Token
            ).ConfigureAwait(false);

            var chunks = new List<byte[]>();
            while (true)
            {
                var message = await socket.ReceiveAsync(timeoutSource.Token)
                    .ConfigureAwait(false);
                if (message is null)
                {
                    throw NetworkError("WebSocket 在返回音频前已关闭");
                }

                if (!message.IsBinary)
                {
                    var textMessage = Encoding.UTF8.GetString(message.Data);
                    if (textMessage.Contains("Path:turn.end", StringComparison.Ordinal))
                    {
                        if (chunks.Count == 0)
                        {
                            throw new EdgeTtsException(
                                EdgeTtsErrorKind.EmptyAudio,
                                "语音服务未返回音频"
                            );
                        }

                        return Concatenate(chunks);
                    }

                    if (textMessage.Contains("Path:error", StringComparison.Ordinal)
                        || textMessage.Contains("\"error\"", StringComparison.Ordinal))
                    {
                        throw ServiceError(textMessage);
                    }

                    continue;
                }

                var frame = EdgeTtsProtocol.ParseAudioFrame(message.Data);
                if (frame is not null
                    && frame.Header.Contains("Path:audio", StringComparison.Ordinal))
                {
                    chunks.Add(frame.Payload);
                }
            }
        }
        catch (OperationCanceledException)
            when (!cancellationToken.IsCancellationRequested
                  && timeoutSource.IsCancellationRequested)
        {
            throw new EdgeTtsException(
                EdgeTtsErrorKind.Timeout,
                "无法连接语音服务\n语音服务等待超过 20 秒"
            );
        }
        catch (EdgeTtsException)
        {
            throw;
        }
        catch (Exception error)
        {
            throw NetworkError(ErrorMessage(error));
        }
        finally
        {
            if (socket is not null)
            {
                try
                {
                    await socket.CloseAsync(CancellationToken.None)
                        .ConfigureAwait(false);
                }
                catch
                {
                }
                finally
                {
                    try
                    {
                        await socket.DisposeAsync().ConfigureAwait(false);
                    }
                    catch
                    {
                    }
                }
            }
        }
    }

    private static Dictionary<string, string> BuildHeaders()
    {
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Pragma"] = "no-cache",
            ["Cache-Control"] = "no-cache",
            ["Origin"] = EdgeTtsProtocol.Origin,
            ["User-Agent"] = EdgeTtsProtocol.UserAgent,
            ["Accept-Language"] = EdgeTtsProtocol.AcceptLanguage,
            ["Cookie"] = $"muid={EdgeTtsProtocol.NewMuid()};"
        };
    }

    private static byte[] Concatenate(IReadOnlyList<byte[]> chunks)
    {
        var length = chunks.Sum(chunk => chunk.Length);
        var output = new byte[length];
        var offset = 0;
        foreach (var chunk in chunks)
        {
            chunk.CopyTo(output, offset);
            offset += chunk.Length;
        }

        return output;
    }

    private static EdgeTtsException NetworkError(string detail)
    {
        return new EdgeTtsException(
            EdgeTtsErrorKind.Network,
            string.Concat("无法连接语音服务\n", detail)
        );
    }

    private static EdgeTtsException ServiceError(string text)
    {
        var detail = text[..Math.Min(text.Length, 200)];
        return new EdgeTtsException(
            EdgeTtsErrorKind.Service,
            string.Concat("语音服务出错\n", detail)
        );
    }

    private static string ErrorMessage(Exception error)
    {
        return string.IsNullOrWhiteSpace(error.Message)
            ? "未知网络错误"
            : error.Message;
    }
}
