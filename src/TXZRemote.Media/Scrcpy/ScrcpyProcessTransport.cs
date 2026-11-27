using System.Diagnostics;
using System.Net.Sockets;
using System.Text;

namespace TXZRemote.Media.Scrcpy;

public sealed class ProcessScrcpyProcessLauncher : IScrcpyProcessLauncher
{
    public IScrcpyProcess Start(
        string executablePath,
        IReadOnlyList<string> arguments,
        Action<string> onOutputLine,
        Action<int?> onExited)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        var process = new Process
        {
            StartInfo = startInfo
        };
        var handle = new ProcessScrcpyProcess(process, onOutputLine, onExited);
        try
        {
            handle.Start();
            return handle;
        }
        catch
        {
            handle.DisposeAsync().AsTask().GetAwaiter().GetResult();
            throw;
        }
    }
}

internal sealed class ProcessScrcpyProcess : IScrcpyProcess
{
    private readonly Process _process;
    private readonly Action<string> _onOutputLine;
    private readonly Action<int?> _onExited;
    private int _started;
    private int _disposed;

    public ProcessScrcpyProcess(
        Process process,
        Action<string> onOutputLine,
        Action<int?> onExited)
    {
        _process = process;
        _onOutputLine = onOutputLine;
        _onExited = onExited;
        _process.OutputDataReceived += OnOutputDataReceived;
        _process.ErrorDataReceived += OnOutputDataReceived;
        _process.Exited += OnExited;
    }

    public bool HasExited
    {
        get
        {
            try
            {
                return _process.HasExited;
            }
            catch
            {
                return true;
            }
        }
    }

    public int? ExitCode
    {
        get
        {
            try
            {
                return _process.HasExited ? _process.ExitCode : null;
            }
            catch
            {
                return null;
            }
        }
    }

    public void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            return;
        }

        if (!_process.Start())
        {
            throw new InvalidOperationException("无法启动 scrcpy server 进程。");
        }

        _process.EnableRaisingEvents = true;
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
        if (_process.HasExited)
        {
            _onExited(_process.ExitCode);
        }
    }

    public void Kill()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
        }
    }

    public async Task WaitForExitAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        if (HasExited)
        {
            return;
        }

        using var timeoutSource =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        try
        {
            await _process.WaitForExitAsync(timeoutSource.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return ValueTask.CompletedTask;
        }

        Kill();
        _process.OutputDataReceived -= OnOutputDataReceived;
        _process.ErrorDataReceived -= OnOutputDataReceived;
        _process.Exited -= OnExited;
        _process.Dispose();
        return ValueTask.CompletedTask;
    }

    private void OnOutputDataReceived(
        object sender,
        DataReceivedEventArgs args)
    {
        if (args.Data is not null)
        {
            _onOutputLine(args.Data);
        }
    }

    private void OnExited(object? sender, EventArgs args)
    {
        _onExited(ExitCode);
    }
}

public sealed class TcpScrcpyConnector : ITcpConnector
{
    public async Task<IScrcpySocket> ConnectAsync(
        string host,
        int port,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var client = new TcpClient();
        using var timeoutSource =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);

        try
        {
            await client.ConnectAsync(
                    host,
                    port,
                    timeoutSource.Token)
                .ConfigureAwait(false);
            client.NoDelay = true;
            return new TcpScrcpySocket(client);
        }
        catch (OperationCanceledException) when (
            !cancellationToken.IsCancellationRequested)
        {
            client.Dispose();
            throw new ScrcpySessionException(
                ScrcpySessionErrorKind.Timeout,
                $"连接 {host}:{port} 超时");
        }
        catch (OperationCanceledException)
        {
            client.Dispose();
            throw;
        }
        catch (Exception exception) when (
            exception is not ScrcpySessionException)
        {
            client.Dispose();
            throw new ScrcpySessionException(
                ScrcpySessionErrorKind.Socket,
                $"连接 {host}:{port} 失败\n{exception.Message}",
                exception);
        }
    }
}

internal sealed class TcpScrcpySocket : IScrcpySocket
{
    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private int _disposed;

    public TcpScrcpySocket(TcpClient client)
    {
        _client = client;
        _stream = client.GetStream();
    }

    public bool IsOpen =>
        Volatile.Read(ref _disposed) == 0 &&
        _client.Connected;

    public ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken)
    {
        return _stream.ReadAsync(buffer, cancellationToken);
    }

    public ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken)
    {
        return _stream.WriteAsync(buffer, cancellationToken);
    }

    public void Close()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            _client.Close();
        }
        catch
        {
        }
    }

    public ValueTask DisposeAsync()
    {
        Close();
        _stream.Dispose();
        _client.Dispose();
        return ValueTask.CompletedTask;
    }
}
