using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using TXZRemote.Media.Interop;

namespace TXZRemote.App.Media;

/// <summary>
/// Renders decoded NV12 frames into a SwapChainPanel through a D3D11
/// composition swap chain. Frames arrive from the decoder thread and are
/// coalesced to the latest frame before presentation on the UI thread.
/// </summary>
public sealed class D3D11SwapChainNv12Backend : INv12PresenterBackend
{
    private const string VertexShaderSource = """
        struct VSOut
        {
            float4 position : SV_Position;
            float2 uv : TEXCOORD0;
        };

        VSOut main(uint vertexId : SV_VertexID)
        {
            float2 p = float2((vertexId << 1) & 2, vertexId & 2);
            VSOut output;
            output.position = float4(p * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
            output.uv = p;
            return output;
        }
        """;

    private const string PixelShaderSource = """
        Texture2D<float> luma : register(t0);
        Texture2D<float2> chroma : register(t1);
        SamplerState linearSampler : register(s0);

        float4 main(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target
        {
            float y = luma.Sample(linearSampler, uv).r;
            float2 c = chroma.Sample(linearSampler, uv).rg - 0.5;
            float3 rgb = float3(
                y + 1.402 * c.y,
                y - 0.344136 * c.x - 0.714136 * c.y,
                y + 1.772 * c.x);
            return float4(saturate(rgb), 1.0);
        }
        """;

    private readonly SwapChainPanel _panel;
    private readonly Microsoft.UI.Dispatching.DispatcherQueue _dispatcher;
    private readonly object _gate = new();
    private Nv12Frame? _pendingFrame;
    private int _renderQueued;
    private int _disposed;
    private bool _initialized;
    private bool _ready;
    private bool _hasRenderedFrame;
    private int _swapWidth;
    private int _swapHeight;
    private int _frameWidth;
    private int _frameHeight;

    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;
    private IDXGISwapChain1? _swapChain;
    private ID3D11RenderTargetView? _renderTarget;
    private ID3D11Texture2D? _lumaTexture;
    private ID3D11Texture2D? _chromaTexture;
    private ID3D11ShaderResourceView? _lumaView;
    private ID3D11ShaderResourceView? _chromaView;
    private ID3D11VertexShader? _vertexShader;
    private ID3D11PixelShader? _pixelShader;
    private ID3D11SamplerState? _sampler;

    public D3D11SwapChainNv12Backend(SwapChainPanel panel)
    {
        _panel = panel;
        _dispatcher = panel.DispatcherQueue;
        _panel.SizeChanged += Panel_SizeChanged;
    }

    public bool IsReady => Volatile.Read(ref _ready);

    public event Action<string>? Failed;

    public string Backend => IsReady
        ? "Direct3D 11 / NV12"
        : "Direct3D 11 未初始化";

    public string? LastError { get; private set; }

    public void Present(Nv12Frame frame)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        lock (_gate)
        {
            _pendingFrame = frame;
        }

        ScheduleRender();
    }

    public void Clear()
    {
        lock (_gate)
        {
            _pendingFrame = null;
        }

        if (_dispatcher.HasThreadAccess)
        {
            ClearSurface();
        }
        else
        {
            _dispatcher.TryEnqueue(ClearSurface);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _panel.SizeChanged -= Panel_SizeChanged;
        lock (_gate)
        {
            _pendingFrame = null;
        }

        if (_dispatcher.HasThreadAccess)
        {
            DisposeGraphics();
        }
        else
        {
            _dispatcher.TryEnqueue(DisposeGraphics);
        }
    }

    private void Panel_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_disposed == 0)
        {
            _ = e;
            ScheduleRender();
        }
    }

    private void ScheduleRender()
    {
        if (Interlocked.CompareExchange(ref _renderQueued, 1, 0) != 0)
        {
            return;
        }

        if (_dispatcher.HasThreadAccess)
        {
            RenderLatest();
        }
        else
        {
            _dispatcher.TryEnqueue(RenderLatest);
        }
    }

    private void RenderLatest()
    {
        try
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            EnsureInitialized();
            if (!_ready)
            {
                return;
            }

            Nv12Frame? frame;
            lock (_gate)
            {
                frame = _pendingFrame;
                _pendingFrame = null;
            }

            if (frame is not null)
            {
                UploadFrame(frame);
                DrawFrame();
                _hasRenderedFrame = true;
            }
            else if (_hasRenderedFrame)
            {
                DrawFrame();
            }
        }
        catch (Exception error)
        {
            LastError = error.Message;
            _ready = false;
            try
            {
                DisposeGraphics();
            }
            catch
            {
            }

            Failed?.Invoke(error.Message);
        }
        finally
        {
            Volatile.Write(ref _renderQueued, 0);
            if (HasPendingFrame())
            {
                ScheduleRender();
            }
        }
    }

    private void EnsureInitialized()
    {
        if (_initialized)
        {
            return;
        }

        var width = Math.Max(
            1,
            (int)Math.Round(_panel.ActualWidth * _panel.CompositionScaleX));
        var height = Math.Max(
            1,
            (int)Math.Round(_panel.ActualHeight * _panel.CompositionScaleY));

        var result = D3D11.D3D11CreateDevice(
            IntPtr.Zero,
            DriverType.Hardware,
            DeviceCreationFlags.BgraSupport,
            [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1],
            out var device,
            out _,
            out var context);
        result.CheckError();
        _device = device;
        _context = context;

        using var factory = DXGI.CreateDXGIFactory2<IDXGIFactory2>(false);
        var description = new SwapChainDescription1(
            (uint)width,
            (uint)height,
            Format.B8G8R8A8_UNorm,
            false,
            Usage.RenderTargetOutput,
            2,
            Scaling.Stretch,
            SwapEffect.FlipSequential,
            AlphaMode.Ignore,
            SwapChainFlags.None);
        _swapChain = factory.CreateSwapChainForComposition(
            _device,
            description,
            null);
        SetSwapChain(_panel, _swapChain.NativePointer);
        CreateSwapChainTarget(width, height);

        var vertexBytecode = D3DCompilerBridge.Compile(
            VertexShaderSource,
            "main",
            "vs_5_0");
        var pixelBytecode = D3DCompilerBridge.Compile(
            PixelShaderSource,
            "main",
            "ps_5_0");
        _vertexShader = _device.CreateVertexShader(vertexBytecode, null);
        _pixelShader = _device.CreatePixelShader(pixelBytecode, null);
        _sampler = _device.CreateSamplerState(new SamplerDescription(
            Filter.MinMagMipLinear,
            TextureAddressMode.Clamp,
            0,
            1,
            ComparisonFunction.Never,
            0,
            float.MaxValue));

        _swapWidth = width;
        _swapHeight = height;
        _initialized = true;
        _ready = true;
    }

    private void CreateSwapChainTarget(int width, int height)
    {
        _renderTarget?.Dispose();
        using var backBuffer = _swapChain!.GetBuffer<ID3D11Texture2D>(0);
        _renderTarget = _device!.CreateRenderTargetView(backBuffer);
        _context!.RSSetViewports(
        [
            new Viewport(0, 0, width, height, 0, 1)
        ]);
    }

    private void UploadFrame(Nv12Frame frame)
    {
        if (frame.Width != _frameWidth || frame.Height != _frameHeight)
        {
            DisposeFrameResources();
            _frameWidth = frame.Width;
            _frameHeight = frame.Height;
            var lumaDesc = new Texture2DDescription(
                Format.R8_UNorm,
                (uint)frame.Width,
                (uint)frame.Height,
                1,
                1,
                BindFlags.ShaderResource,
                ResourceUsage.Default,
                CpuAccessFlags.None,
                1,
                0,
                ResourceOptionFlags.None);
            var chromaDesc = new Texture2DDescription(
                Format.R8G8_UNorm,
                (uint)((frame.Width + 1) / 2),
                (uint)((frame.Height + 1) / 2),
                1,
                1,
                BindFlags.ShaderResource,
                ResourceUsage.Default,
                CpuAccessFlags.None,
                1,
                0,
                ResourceOptionFlags.None);
            _lumaTexture = _device!.CreateTexture2D(lumaDesc);
            _chromaTexture = _device.CreateTexture2D(chromaDesc);
            _lumaView = _device.CreateShaderResourceView(_lumaTexture);
            _chromaView = _device.CreateShaderResourceView(_chromaTexture);
        }

        var lumaLength = frame.Stride * frame.Height;
        var chromaLength = frame.Stride * ((frame.Height + 1) / 2);
        if (frame.Pixels.Length < lumaLength + chromaLength)
        {
            throw new InvalidOperationException("NV12 画面数据长度不足");
        }

        _context!.UpdateSubresource(
            frame.Pixels.AsSpan(0, lumaLength),
            _lumaTexture!,
            0,
            (uint)frame.Stride,
            (uint)lumaLength,
            null);
        _context.UpdateSubresource(
            frame.Pixels.AsSpan(lumaLength, chromaLength),
            _chromaTexture!,
            0,
            (uint)frame.Stride,
            (uint)chromaLength,
            null);
    }

    private void DrawFrame()
    {
        if (_swapWidth != Math.Max(1, (int)Math.Round(_panel.ActualWidth * _panel.CompositionScaleX)) ||
            _swapHeight != Math.Max(1, (int)Math.Round(_panel.ActualHeight * _panel.CompositionScaleY)))
        {
            ResizeSwapChain();
        }

        _context!.ClearRenderTargetView(
            _renderTarget!,
            new Color4(0, 0, 0, 1));
        ApplyCompositionScale();
        _context.OMSetRenderTargets(new[] { _renderTarget! }, null);
        _context.RSSetViewports(
        [
            FitViewport(
                _swapWidth,
                _swapHeight,
                _frameWidth,
                _frameHeight)
        ]);
        _context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        _context.VSSetShader(_vertexShader, null, 0);
        _context.PSSetShader(_pixelShader, null, 0);
        _context.PSSetShaderResources(0, [_lumaView!, _chromaView!]);
        _context.PSSetSamplers(0, [_sampler!]);
        _context.Draw(3, 0);
        _swapChain!.Present(1, PresentFlags.None);
    }

    private void ApplyCompositionScale()
    {
        if (_swapChain is not IDXGISwapChain2 swapChain)
        {
            return;
        }

        var scaleX = Math.Max(0.01f, _panel.CompositionScaleX);
        var scaleY = Math.Max(0.01f, _panel.CompositionScaleY);
        swapChain.MatrixTransform = Matrix3x2.CreateScale(
            1f / scaleX,
            1f / scaleY);
    }

    private static Viewport FitViewport(
        int surfaceWidth,
        int surfaceHeight,
        int frameWidth,
        int frameHeight)
    {
        if (frameWidth <= 0 ||
            frameHeight <= 0 ||
            surfaceWidth <= 0 ||
            surfaceHeight <= 0)
        {
            return new Viewport(0, 0, Math.Max(1, surfaceWidth), Math.Max(1, surfaceHeight), 0, 1);
        }

        var scale = Math.Min(
            surfaceWidth / (double)frameWidth,
            surfaceHeight / (double)frameHeight);
        var width = Math.Max(1, (int)Math.Floor(frameWidth * scale));
        var height = Math.Max(1, (int)Math.Floor(frameHeight * scale));
        return new Viewport(
            (surfaceWidth - width) / 2,
            (surfaceHeight - height) / 2,
            width,
            height,
            0,
            1);
    }

    private void ResizeSwapChain()
    {
        var width = Math.Max(
            1,
            (int)Math.Round(_panel.ActualWidth * _panel.CompositionScaleX));
        var height = Math.Max(
            1,
            (int)Math.Round(_panel.ActualHeight * _panel.CompositionScaleY));
        _context!.ClearState();
        _context.Flush();
        _renderTarget?.Dispose();
        _renderTarget = null;
        _swapChain!.ResizeBuffers(
            2,
            (uint)width,
            (uint)height,
            Format.B8G8R8A8_UNorm,
            SwapChainFlags.None);
        CreateSwapChainTarget(width, height);
        _swapWidth = width;
        _swapHeight = height;
    }

    private void ClearSurface()
    {
        _hasRenderedFrame = false;
        if (!_ready || _renderTarget is null)
        {
            return;
        }

        _context!.ClearRenderTargetView(
            _renderTarget,
            new Color4(0, 0, 0, 1));
        _swapChain!.Present(1, PresentFlags.None);
    }

    private bool HasPendingFrame()
    {
        lock (_gate)
        {
            return _pendingFrame is not null;
        }
    }

    private void DisposeFrameResources()
    {
        _lumaView?.Dispose();
        _lumaView = null;
        _chromaView?.Dispose();
        _chromaView = null;
        _lumaTexture?.Dispose();
        _lumaTexture = null;
        _chromaTexture?.Dispose();
        _chromaTexture = null;
        _frameWidth = 0;
        _frameHeight = 0;
    }

    private void DisposeGraphics()
    {
        _ready = false;
        _hasRenderedFrame = false;
        _context?.ClearState();
        _context?.Flush();
        DisposeFrameResources();
        _sampler?.Dispose();
        _sampler = null;
        _pixelShader?.Dispose();
        _pixelShader = null;
        _vertexShader?.Dispose();
        _vertexShader = null;
        _renderTarget?.Dispose();
        _renderTarget = null;
        SetSwapChain(_panel, nint.Zero);
        _swapChain?.Dispose();
        _swapChain = null;
        _context?.Dispose();
        _context = null;
        _device?.Dispose();
        _device = null;
        _initialized = false;
    }

    private static void SetSwapChain(
        SwapChainPanel panel,
        nint swapChain)
    {
        var unknown = Marshal.GetIUnknownForObject(panel);
        var iid = typeof(ISwapChainPanelNative).GUID;
        try
        {
            Marshal.ThrowExceptionForHR(
                Marshal.QueryInterface(unknown, in iid, out var nativePointer));
            try
            {
                var native = (ISwapChainPanelNative)Marshal.GetObjectForIUnknown(
                    nativePointer);
                try
                {
                    Marshal.ThrowExceptionForHR(
                        native.SetSwapChain(swapChain));
                }
                finally
                {
                    Marshal.ReleaseComObject(native);
                }
            }
            finally
            {
                Marshal.Release(nativePointer);
            }
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }

    [ComImport]
    [Guid("F92F19D2-3ADE-45A6-A20C-F6F1EA90554B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISwapChainPanelNative
    {
        [PreserveSig]
        int SetSwapChain(nint swapChain);
    }

    private static class D3DCompilerBridge
    {
        public static byte[] Compile(
            string source,
            string entryPoint,
            string profile)
        {
            var sourceBytes = System.Text.Encoding.UTF8.GetBytes(source);
            var result = D3DCompile(
                sourceBytes,
                (nuint)sourceBytes.Length,
                "txzremote-nv12.hlsl",
                nint.Zero,
                nint.Zero,
                entryPoint,
                profile,
                0,
                0,
                out var codeBlob,
                out var errorBlob);
            try
            {
                if (result != 0)
                {
                    var message = ReadBlob(errorBlob);
                    throw new InvalidOperationException(
                        string.IsNullOrWhiteSpace(message)
                            ? $"D3DCompile 失败 hr=0x{result:x8}"
                            : message);
                }

                return ReadBlobBytes(codeBlob);
            }
            finally
            {
                ReleaseBlob(codeBlob);
                ReleaseBlob(errorBlob);
            }
        }

        private static string ReadBlob(nint blob)
        {
            var bytes = ReadBlobBytes(blob);
            return bytes.Length == 0
                ? ""
                : System.Text.Encoding.UTF8.GetString(bytes).TrimEnd('\0');
        }

        private static byte[] ReadBlobBytes(nint blob)
        {
            if (blob == nint.Zero)
            {
                return Array.Empty<byte>();
            }

            var value = (ID3D10Blob)Marshal.GetObjectForIUnknown(blob);
            try
            {
                var pointer = value.GetBufferPointer();
                var size = checked((int)value.GetBufferSize());
                var bytes = new byte[size];
                Marshal.Copy(pointer, bytes, 0, size);
                return bytes;
            }
            finally
            {
                Marshal.ReleaseComObject(value);
            }
        }

        private static void ReleaseBlob(nint blob)
        {
            if (blob != nint.Zero)
            {
                Marshal.Release(blob);
            }
        }

        [DllImport(
            "d3dcompiler_47.dll",
            CallingConvention = CallingConvention.StdCall,
            ExactSpelling = true)]
        private static extern int D3DCompile(
            byte[] source,
            nuint sourceSize,
            string sourceName,
            nint defines,
            nint include,
            string entryPoint,
            string profile,
            uint flags1,
            uint flags2,
            out nint code,
            out nint errors);

        [ComImport]
        [Guid("8BA5FB08-5195-40E2-AC58-0D989C3A0102")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ID3D10Blob
        {
            nint GetBufferPointer();

            nuint GetBufferSize();
        }
    }
}
