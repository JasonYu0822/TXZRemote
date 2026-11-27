using TXZRemote.Core.Domain;
using TXZRemote.Core.Abstractions;
using TXZRemote.Media.Mirror;
using TXZRemote.Media.Scrcpy;
using TXZRemote.Media.Tests.Scrcpy;
using Xunit;

namespace TXZRemote.Media.Tests.Mirror;

public sealed class MirrorControllerTests
{
    [Fact]
    public async Task StartsWaitingForVideoAndStopsCleanly()
    {
        var host = new FakeMirrorHost();
        var session = new FakeMirrorSession("S");
        var controller = new MirrorController(
            host,
            new MirrorControllerOptions
            {
                SessionFactory = _ => session
            });

        await controller.StartAsync();

        Assert.Equal(MirrorPhase.WaitingForVideo, controller.Phase);
        Assert.True(host.BusyAcquired);
        Assert.True(host.Active);
        Assert.True(host.ActiveSerial == "S");

        session.RaiseSize(new VideoSize(1080, 1920));
        session.RaisePacket(
            new MirrorVideoPacket(
                new byte[] { 1, 2 },
                IsConfig: false,
                IsKeyFrame: true,
                PresentationTime: 1));
        controller.ReportFirstFrame();

        Assert.Equal(MirrorPhase.Streaming, controller.Phase);
        Assert.True(controller.FirstFrameReceived);
        Assert.Single(controller.GetCache().GopPackets);

        await controller.StopAsync();

        Assert.Equal(MirrorPhase.Idle, controller.Phase);
        Assert.False(host.Active);
        Assert.True(host.BusyReleased);
        Assert.True(session.StopCalls > 0);
        Assert.Empty(controller.GetCache().GopPackets);
    }

    [Fact]
    public async Task FirstFrameDuringStartKeepsStreamingPhase()
    {
        var host = new FakeMirrorHost();
        var gate = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var session = new FakeMirrorSession("S")
        {
            StartGate = gate
        };
        var controller = new MirrorController(
            host,
            new MirrorControllerOptions
            {
                SessionFactory = _ => session
            });

        var start = controller.StartAsync();
        Assert.Equal(MirrorPhase.Starting, controller.Phase);
        controller.ReportFirstFrame();
        gate.SetResult(true);
        await start;

        Assert.Equal(MirrorPhase.Streaming, controller.Phase);
        Assert.True(controller.FirstFrameReceived);
        await controller.StopAsync();
    }

    [Fact]
    public async Task FailedStartReleasesBusyAndMarksFailed()
    {
        var host = new FakeMirrorHost();
        var session = new FakeMirrorSession("S")
        {
            StartException = new InvalidOperationException("无法启动")
        };
        var controller = new MirrorController(
            host,
            new MirrorControllerOptions
            {
                SessionFactory = _ => session
            });

        await controller.StartAsync();

        Assert.Equal(MirrorPhase.Failed, controller.Phase);
        Assert.Equal("无法启动", controller.Snapshot().PhaseMessage!);
        Assert.False(host.Active);
        Assert.True(host.BusyAcquired);
        Assert.True(host.BusyReleased);
        Assert.True(session.Disposed);
    }

    [Fact]
    public async Task TerminationMovesToFailedAndReleasesActiveState()
    {
        var host = new FakeMirrorHost();
        var session = new FakeMirrorSession("S");
        var controller = new MirrorController(
            host,
            new MirrorControllerOptions
            {
                SessionFactory = _ => session
            });

        await controller.StartAsync();
        session.RaiseTerminated("设备端投屏服务已结束");

        Assert.Equal(MirrorPhase.Failed, controller.Phase);
        Assert.False(host.Active);
        Assert.True(host.BusyReleased);
        Assert.True(controller.Snapshot().ShowsDisconnectedOverlay);
        await controller.StopAsync();
    }

    [Fact]
    public async Task ControlToggleRestartsWaitingSession()
    {
        var host = new FakeMirrorHost();
        var session = new FakeMirrorSession("S");
        var controller = new MirrorController(
            host,
            new MirrorControllerOptions
            {
                SessionFactory = _ => session
            });

        await controller.StartAsync();
        await controller.SetControlEnabledAsync(true);

        Assert.True(controller.ControlEnabled);
        Assert.True(host.ControlPreference);
        Assert.True(session.StartCalls >= 2);
        Assert.Equal(MirrorPhase.WaitingForVideo, controller.Phase);
        await controller.StopAsync();
    }

    [Fact]
    public async Task ShutdownStopsAndDisposesActiveSession()
    {
        var host = new FakeMirrorHost();
        var session = new FakeMirrorSession("S");
        var controller = new MirrorController(
            host,
            new MirrorControllerOptions
            {
                SessionFactory = _ => session
            });

        await controller.StartAsync();
        await controller.ShutdownAndWaitAsync();

        Assert.Equal(MirrorPhase.Idle, controller.Phase);
        Assert.False(host.Active);
        Assert.True(host.BusyReleased);
        Assert.True(session.StopCalls > 0);
        Assert.True(session.Disposed);
    }
}

internal sealed class FakeMirrorHost : IMirrorHost
{
    public IAdbRunner Adb { get; } = new FakeAdbRunner();

    public string? TargetSerial { get; set; } = "S";

    public string? SelectedSerial { get; set; } = "S";

    public bool MirrorControlPreference { get; set; }

    public bool BusyAcquired { get; private set; }

    public bool BusyReleased { get; private set; }

    public bool Active { get; private set; }

    public string? ActiveSerial { get; private set; }

    public bool ControlPreference { get; private set; }

    public List<(LogLevel Level, string Text, string? Detail)> Logs { get; } =
        new();

    public bool TryAcquireBusy()
    {
        BusyAcquired = true;
        return true;
    }

    public void ReleaseBusy()
    {
        BusyReleased = true;
    }

    public void SetScreenMirrorActive(bool active, string? serial = null)
    {
        Active = active;
        ActiveSerial = active ? serial : null;
    }

    public void Log(LogLevel level, string text, string? detail = null)
    {
        Logs.Add((level, text, detail));
    }

    public void SetMirrorControlPreference(bool enabled)
    {
        ControlPreference = enabled;
    }
}

internal sealed class FakeMirrorSession : IScrcpySession
{
    public FakeMirrorSession(string serial)
    {
        Serial = serial;
    }

    public string Serial { get; }

    public bool ControlEnabled { get; private set; }

    public bool IsRunning { get; private set; }

    public VideoSize? VideoSize { get; private set; }

    public byte[]? ConfigPayload { get; private set; }

    public int StartCalls { get; private set; }

    public int StopCalls { get; private set; }

    public bool Disposed { get; private set; }

    public Exception? StartException { get; init; }

    public TaskCompletionSource<bool>? StartGate { get; init; }

    public event Action<MirrorVideoPacket>? VideoPacketReceived;

    public event Action<VideoSize>? SessionSizeChanged;

    public event Action<string>? StateChanged
    {
        add { }
        remove { }
    }

    public event Action<string>? LogReceived
    {
        add { }
        remove { }
    }

    public event Action<string>? Terminated;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        StartCalls++;
        if (StartException is not null)
        {
            throw StartException;
        }

        if (StartGate is not null)
        {
            await StartGate.Task.WaitAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        IsRunning = true;
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        StopCalls++;
        IsRunning = false;
        return Task.CompletedTask;
    }

    public bool SendControl(ReadOnlyMemory<byte> data)
    {
        return ControlEnabled;
    }

    public ScrcpySessionCache GetCache()
    {
        return new ScrcpySessionCache(
            VideoSize,
            ConfigPayload,
            Array.Empty<MirrorVideoPacket>(),
            ControlEnabled,
            Serial);
    }

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        IsRunning = false;
        return ValueTask.CompletedTask;
    }

    public void RaiseSize(VideoSize size)
    {
        VideoSize = size;
        SessionSizeChanged?.Invoke(size);
    }

    public void RaisePacket(MirrorVideoPacket packet)
    {
        VideoPacketReceived?.Invoke(packet);
    }

    public void RaiseTerminated(string message)
    {
        Terminated?.Invoke(message);
    }
}
