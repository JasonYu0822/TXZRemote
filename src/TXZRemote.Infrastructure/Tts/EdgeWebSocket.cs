using System.Net;
using System.Net.WebSockets;
using System.Text;

namespace TXZRemote.Infrastructure.Tts;

public sealed record EdgeSocketMessage(bool IsBinary, byte[] Data);

public interface IEdgeWebSocket : IAsyncDisposable
{
    Task SendTextAsync(string text, CancellationToken cancellationToken);

    Task SendBinaryAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken);

    Task<EdgeSocketMessage?> ReceiveAsync(CancellationToken cancellationToken);

    Task CloseAsync(CancellationToken cancellationToken);
}

public interface IEdgeWebSocketFactory
{
    Task<IEdgeWebSocket> ConnectAsync(
        Uri uri,
        IReadOnlyDictionary<string, string> headers,
        CancellationToken cancellationToken);
}

public sealed class ClientWebSocketFactory : IEdgeWebSocketFactory
{
    public async Task<IEdgeWebSocket> ConnectAsync(
        Uri uri,
        IReadOnlyDictionary<string, string> headers,
        CancellationToken cancellationToken)
    {
        var socket = new ClientWebSocket();
        try
        {
            foreach (var header in headers)
            {
                socket.Options.SetRequestHeader(header.Key, header.Value);
            }

            await socket.ConnectAsync(uri, cancellationToken).ConfigureAwait(false);
            return new ClientWebSocketAdapter(socket);
        }
        catch (HttpRequestException error)
            when (error.StatusCode is HttpStatusCode.Unauthorized
                  or HttpStatusCode.Forbidden)
        {
            socket.Dispose();
            throw new EdgeTtsException(
                EdgeTtsErrorKind.Service,
                "语音服务出错\n握手被拒绝；Edge TTS 令牌可能已更新"
            );
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}

internal sealed class ClientWebSocketAdapter : IEdgeWebSocket
{
    private readonly ClientWebSocket socket;
    private int disposed;

    public ClientWebSocketAdapter(ClientWebSocket socket)
    {
        this.socket = socket;
    }

    public Task SendTextAsync(string text, CancellationToken cancellationToken)
    {
        return SendAsync(
            Encoding.UTF8.GetBytes(text),
            WebSocketMessageType.Text,
            cancellationToken
        );
    }

    public Task SendBinaryAsync(
        ReadOnlyMemory<byte> data,
        CancellationToken cancellationToken)
    {
        return SendAsync(
            data.ToArray(),
            WebSocketMessageType.Binary,
            cancellationToken
        );
    }

    public async Task<EdgeSocketMessage?> ReceiveAsync(
        CancellationToken cancellationToken)
    {
        var buffer = new byte[8 * 1024];
        using var message = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(
                new ArraySegment<byte>(buffer),
                cancellationToken
            ).ConfigureAwait(false);

            if (result.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }

            message.Write(buffer, 0, result.Count);
        }
        while (!result.EndOfMessage);

        return new EdgeSocketMessage(
            result.MessageType == WebSocketMessageType.Binary,
            message.ToArray()
        );
    }

    public async Task CloseAsync(CancellationToken cancellationToken)
    {
        if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            try
            {
                await socket.CloseOutputAsync(
                    WebSocketCloseStatus.NormalClosure,
                    null,
                    cancellationToken
                ).ConfigureAwait(false);
            }
            catch
            {
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 0)
        {
            socket.Dispose();
        }

        return ValueTask.CompletedTask;
    }

    private async Task SendAsync(
        byte[] data,
        WebSocketMessageType messageType,
        CancellationToken cancellationToken)
    {
        await socket.SendAsync(
            new ArraySegment<byte>(data),
            messageType,
            true,
            cancellationToken
        ).ConfigureAwait(false);
    }
}
