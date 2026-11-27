using System.Runtime.InteropServices;
using TXZRemote.Media.Interop.MediaFoundation;

namespace TXZRemote.Media.Interop;

public sealed record Nv12Frame(
    byte[] Pixels,
    int Width,
    int Height,
    int Stride,
    long PresentationTime);

public interface INv12Presenter : IDisposable
{
    event Action<string>? Failed;

    bool IsReady { get; }

    string Backend { get; }

    void Present(Nv12Frame frame);

    void Clear();
}

/// <summary>
/// Owns the frame queue and presentation boundary. The D3D11 swap chain
/// implementation can be replaced without changing the page or decoder.
/// </summary>
public sealed class Nv12FramePresenter : INv12Presenter
{
    private readonly INv12PresenterBackend _backend;
    private readonly object _gate = new();
    private Nv12Frame? _latest;
    private int _disposed;

    public Nv12FramePresenter(INv12PresenterBackend backend)
    {
        _backend = backend;
        _backend.Failed += Backend_Failed;
    }

    public event Action<string>? Failed;

    public bool IsReady =>
        Volatile.Read(ref _disposed) == 0 &&
        _backend.IsReady;

    public string Backend => _backend.Backend;

    public void Present(Nv12Frame frame)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        lock (_gate)
        {
            _latest = frame;
        }

        _backend.Present(frame);
    }

    public void Clear()
    {
        lock (_gate)
        {
            _latest = null;
        }

        _backend.Clear();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        lock (_gate)
        {
            _latest = null;
        }

        _backend.Dispose();
        _backend.Failed -= Backend_Failed;
    }

    private void Backend_Failed(string message) =>
        Failed?.Invoke(message);
}

public interface INv12PresenterBackend : IDisposable
{
    event Action<string>? Failed;

    bool IsReady { get; }

    string Backend { get; }

    void Present(Nv12Frame frame);

    void Clear();
}

public sealed class NullNv12PresenterBackend : INv12PresenterBackend
{
    public event Action<string>? Failed
    {
        add { }
        remove { }
    }

    public bool IsReady => false;

    public string Backend => "none";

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
