using System.Buffers.Binary;
using System.Text;
using TXZRemote.Core.Tts;
using TXZRemote.Infrastructure.Tts;
using Xunit;

namespace TXZRemote.Infrastructure.Tests.Tts;

public sealed class EdgeTtsClientTests
{
    [Fact]
    public async Task RejectsEmptyTextBeforeOpeningSocket()
    {
        var factory = new FakeFactory(new FakeSocket([]));
        var client = new EdgeTtsClient(factory);

        var error = await Assert.ThrowsAsync<EdgeTtsException>(
            () => client.SynthesizeMp3Async("   ", "voice")
        );

        Assert.Equal(EdgeTtsErrorKind.EmptyText, error.Kind);
        Assert.Equal("请输入语音文本", error.Message);
        Assert.Null(factory.Uri);
    }

    [Fact]
    public async Task SendsConfigAndSsmlThenCollectsAudioFrames()
    {
        var socket = new FakeSocket(
        [
            AudioFrame("Path:audio\r\n", new byte[] { 1, 2 }),
            AudioFrame("Path:audio\r\n", new byte[] { 3, 4 }),
            new EdgeSocketMessage(false, Encoding.UTF8.GetBytes("Path:turn.end"))
        ]);
        var factory = new FakeFactory(socket);
        var client = new EdgeTtsClient(factory);

        var audio = await client.SynthesizeMp3Async(
            "你好 & <world>",
            "zh-CN-XiaoxiaoNeural"
        );

        Assert.True(new byte[] { 1, 2, 3, 4 }.SequenceEqual(audio));
        Assert.Equal(2, socket.SentText.Count);
        Assert.Contains("Path:speech.config", socket.SentText[0]);
        Assert.Contains("Path:ssml", socket.SentText[1]);
        Assert.Contains("&amp; &lt;world&gt;", socket.SentText[1]);
        Assert.NotNull(factory.Uri);
        Assert.Contains("TrustedClientToken=", factory.Uri!.Query);
        Assert.Contains("Sec-MS-GEC=", factory.Uri.Query);
        Assert.Equal(EdgeTtsProtocol.Origin, factory.Headers!["Origin"]);
        Assert.StartsWith("muid=", factory.Headers["Cookie"]);
        Assert.Equal(8, client.Voices.Count);
    }

    [Fact]
    public async Task MapsServiceErrorAndEmptyAudio()
    {
        var serviceFactory = new FakeFactory(
            new FakeSocket(
            [
                new EdgeSocketMessage(
                    false,
                    Encoding.UTF8.GetBytes("Path:error\r\n{\"error\":\"bad token\"}")
                )
            ])
        );
        var serviceError = await Assert.ThrowsAsync<EdgeTtsException>(
            () => new EdgeTtsClient(serviceFactory).SynthesizeMp3Async(
                "text",
                "voice"
            )
        );
        Assert.Equal(EdgeTtsErrorKind.Service, serviceError.Kind);
        Assert.StartsWith("语音服务出错\n", serviceError.Message);

        var emptyFactory = new FakeFactory(
            new FakeSocket(
            [
                new EdgeSocketMessage(
                    false,
                    Encoding.UTF8.GetBytes("Path:turn.end")
                )
            ])
        );
        var emptyError = await Assert.ThrowsAsync<EdgeTtsException>(
            () => new EdgeTtsClient(emptyFactory).SynthesizeMp3Async(
                "text",
                "voice"
            )
        );
        Assert.Equal(EdgeTtsErrorKind.EmptyAudio, emptyError.Kind);
    }

    [Fact]
    public async Task MapsTimeoutToTwentySecondCompatibleError()
    {
        var socket = new FakeSocket([]) { DelayForever = true };
        var client = new EdgeTtsClient(
            new FakeFactory(socket),
            timeout: TimeSpan.FromMilliseconds(40)
        );

        var error = await Assert.ThrowsAsync<EdgeTtsException>(
            () => client.SynthesizeMp3Async("text", "voice")
        );

        Assert.Equal(EdgeTtsErrorKind.Timeout, error.Kind);
        Assert.Contains("语音服务等待超过 20 秒", error.Message);
    }

    [Fact]
    public async Task MapsMp3DecodeFailureToDecodeError()
    {
        var socket = new FakeSocket(
        [
            AudioFrame("Path:audio\r\n", new byte[] { 1, 2, 3 }),
            new EdgeSocketMessage(false, Encoding.UTF8.GetBytes("Path:turn.end"))
        ]);
        var service = new EdgeTtsSpeechService(
            new EdgeTtsClient(new FakeFactory(socket))
        );

        var error = await Assert.ThrowsAsync<EdgeTtsException>(
            () => service.SynthesizePcm16Async("text", "voice")
        );

        Assert.Equal(EdgeTtsErrorKind.Decode, error.Kind);
        Assert.StartsWith("合成音频解码失败\n", error.Message);
    }

    [Fact]
    public async Task MapsClosedSocketBeforeAudioToNetworkError()
    {
        var client = new EdgeTtsClient(new FakeFactory(new FakeSocket()));

        var error = await Assert.ThrowsAsync<EdgeTtsException>(
            () => client.SynthesizeMp3Async("text", "voice")
        );

        Assert.Equal(EdgeTtsErrorKind.Network, error.Kind);
        Assert.Contains("WebSocket 在返回音频前已关闭", error.Message);
    }

    [Fact]
    public void ParsesBinaryFramesAndBuildsProtocolText()
    {
        var payload = new byte[] { 9, 8, 7 };
        var frame = Assert.IsType<EdgeAudioFrame>(
            EdgeTtsProtocol.ParseAudioFrame(
                AudioFrame("Path:audio\r\n", payload).Data
            )
        );
        Assert.Equal("Path:audio\r\n", frame.Header);
        Assert.True(payload.SequenceEqual(frame.Payload));

        Assert.Equal(
            "Tue Nov 24 2026 12:34:56 GMT+0000 (Coordinated Universal Time)",
            EdgeTtsProtocol.EdgeTimestamp(
                new DateTimeOffset(2026, 11, 24, 12, 34, 56, TimeSpan.Zero)
            )
        );
        Assert.Contains(
            "&amp;&lt;&gt;&apos;&quot;",
            EdgeTtsProtocol.EscapeSsmlXml("&<>'\"")
        );
        Assert.Contains(
            "Path:speech.config",
            EdgeTtsProtocol.BuildSpeechConfigFrame("Tue")
        );
        var url = EdgeTtsProtocol.BuildRequestUrl(0);
        Assert.Contains(
            Uri.EscapeDataString(EdgeToken.Value(0)),
            url
        );
        Assert.Contains(
            Uri.EscapeDataString(EdgeToken.ClientVersion),
            url
        );
    }

    private static EdgeSocketMessage AudioFrame(string header, byte[] payload)
    {
        var headerBytes = Encoding.UTF8.GetBytes(header);
        var data = new byte[2 + headerBytes.Length + payload.Length];
        BinaryPrimitives.WriteUInt16BigEndian(data, (ushort)headerBytes.Length);
        headerBytes.CopyTo(data, 2);
        payload.CopyTo(data, 2 + headerBytes.Length);
        return new EdgeSocketMessage(true, data);
    }

    private sealed class FakeFactory : IEdgeWebSocketFactory
    {
        private readonly FakeSocket socket;

        public FakeFactory(FakeSocket socket)
        {
            this.socket = socket;
        }

        public Uri? Uri { get; private set; }

        public IReadOnlyDictionary<string, string>? Headers { get; private set; }

        public Task<IEdgeWebSocket> ConnectAsync(
            Uri uri,
            IReadOnlyDictionary<string, string> headers,
            CancellationToken cancellationToken)
        {
            Uri = uri;
            Headers = headers;
            return Task.FromResult<IEdgeWebSocket>(socket);
        }
    }

    private sealed class FakeSocket : IEdgeWebSocket
    {
        private readonly Queue<EdgeSocketMessage?> messages;

        public FakeSocket(params EdgeSocketMessage?[] messages)
        {
            this.messages = new Queue<EdgeSocketMessage?>(messages);
        }

        public bool DelayForever { get; init; }

        public List<string> SentText { get; } = [];

        public Task SendTextAsync(
            string text,
            CancellationToken cancellationToken)
        {
            SentText.Add(text);
            return Task.CompletedTask;
        }

        public Task SendBinaryAsync(
            ReadOnlyMemory<byte> data,
            CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public async Task<EdgeSocketMessage?> ReceiveAsync(
            CancellationToken cancellationToken)
        {
            if (DelayForever)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            return messages.Count == 0 ? null : messages.Dequeue();
        }

        public Task CloseAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            return ValueTask.CompletedTask;
        }
    }
}
