using System.Runtime.InteropServices;

namespace TXZRemote.Media.Interop.MediaFoundation;

internal static class MfPlatform
{
    private const uint MfVersion = 0x0002_0070;

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFStartup(
        uint version,
        uint flags);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFShutdown();

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateMediaType(out nint mediaType);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateSample(out nint sample);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateMemoryBuffer(
        uint maxLength,
        out nint buffer);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFGetStrideForBitmapInfoHeader(
        uint format,
        uint width,
        out int stride);

    public static MediaFoundationSession Startup()
    {
        try
        {
            var hr = MFStartup(MfVersion, 0);
            return hr == 0
                ? new MediaFoundationSession()
                : new MediaFoundationSession(
                    $"MFStartup 失败 hr=0x{hr:x8}");
        }
        catch (Exception exception)
        {
            return new MediaFoundationSession(
                $"Media Foundation 不可用：{exception.Message}");
        }
    }

    public static IMFMediaType CreateMediaType()
    {
        ThrowIfFailed(MFCreateMediaType(out var pointer));
        try
        {
            return (IMFMediaType)Marshal.GetObjectForIUnknown(pointer);
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    public static IMFSample CreateSample()
    {
        ThrowIfFailed(MFCreateSample(out var pointer));
        try
        {
            return (IMFSample)Marshal.GetObjectForIUnknown(pointer);
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    public static IMFMediaBuffer CreateMemoryBuffer(uint maxLength)
    {
        ThrowIfFailed(MFCreateMemoryBuffer(maxLength, out var pointer));
        try
        {
            return (IMFMediaBuffer)Marshal.GetObjectForIUnknown(pointer);
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    public static int StrideForNv12(int width)
    {
        var hr = MFGetStrideForBitmapInfoHeader(
            0x3231564E,
            (uint)Math.Max(1, width),
            out var stride);
        return hr == 0 && stride != 0
            ? Math.Abs(stride)
            : Math.Max(2, width);
    }

    public static void ThrowIfFailed(int hr)
    {
        if (hr != 0)
        {
            Marshal.ThrowExceptionForHR(hr);
        }
    }
}

internal sealed class MediaFoundationSession : IDisposable
{
    private int _disposed;

    public MediaFoundationSession(string? failureDetail = null)
    {
        Detail = failureDetail ?? "Media Foundation 已启动";
        IsStarted = failureDetail is null;
    }

    public bool IsStarted { get; }

    public string Detail { get; }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (IsStarted)
        {
            MFShutdown();
        }
    }

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFShutdown();
}
