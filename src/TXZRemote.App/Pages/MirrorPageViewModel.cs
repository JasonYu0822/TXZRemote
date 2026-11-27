using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using TXZRemote.App.Services;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Protocol;
using TXZRemote.Media.Interop;
using TXZRemote.Media.Mirror;

namespace TXZRemote.App.Pages;

public sealed record MirrorRemoteKeyItem(
    RemoteKeyId Id,
    string Label,
    string Icon,
    int KeyCode)
{
    public string Key => Id.ToString();
}

public sealed partial class MirrorPageViewModel : ObservableObject, IDisposable
{
    public MirrorPageViewModel()
    {
        SystemKeys = RemoteKeys.Take(7).ToArray();
        MediaKeys = RemoteKeys.Skip(12).ToArray();
        DpadUpKey = RemoteKeys[7];
        DpadDownKey = RemoteKeys[8];
        DpadLeftKey = RemoteKeys[9];
        DpadRightKey = RemoteKeys[10];
        DpadCenterKey = RemoteKeys[11];
    }

    private readonly DispatcherQueue? dispatcher =
        DispatcherQueue.GetForCurrentThread();

    private AppSession? session;
    private MirrorFrameQueue? frameQueue;
    private INv12Presenter? presenter;
    private bool isBusy;
    private bool canStart;
    private bool canStop;
    private bool canChangeControl;
    private bool canSendRemoteKey;
    private bool isRunning;
    private bool isTransitioning;
    private bool controlEnabled;
    private bool firstFrameReceived;
    private string decoderError = "";
    private bool overlayVisible = true;
    private bool localNoticeVisible;
    private string targetText = "尚未连接设备";
    private string statusText = "尚未连接画面";
    private string statusDetail = "点击连接画面，默认仅查看。";
    private string phaseMessage = "";
    private string videoSizeText = "—";
    private string overlayTitle = "尚未连接画面";
    private string overlayMessage = "连接设备后可建立投屏会话。";
    private string overlayIcon = "monitor";
    private string probeDetail = "等待 SPS/PPS 与视频尺寸";
    private string rendererStatus =
        "Direct3D 11 NV12→RGB 渲染器已接入；等待首帧。";
    private string localNotice = "";
    private Brush statusBrush = new SolidColorBrush(Microsoft.UI.Colors.Gray);

    public IReadOnlyList<MirrorRemoteKeyItem> RemoteKeys { get; } =
    [
        new(RemoteKeyId.Back, "返回", "Back", 4),
        new(RemoteKeyId.Home, "主屏幕", "Home", 3),
        new(RemoteKeyId.Power, "电源", "PowerButton", 26),
        new(RemoteKeyId.VolumeUp, "增大音量", "VolumeUp", 24),
        new(RemoteKeyId.VolumeDown, "减小音量", "VolumeDown", 25),
        new(RemoteKeyId.Menu, "菜单", "More", 82),
        new(RemoteKeyId.Search, "搜索", "search", 84),
        new(RemoteKeyId.DpadUp, "上", "arrowUp", 19),
        new(RemoteKeyId.DpadDown, "下", "arrowDown", 20),
        new(RemoteKeyId.DpadLeft, "左", "arrowLeft", 21),
        new(RemoteKeyId.DpadRight, "右", "arrowRight", 22),
        new(RemoteKeyId.DpadCenter, "确认", "confirm", 23),
        new(RemoteKeyId.MediaPrevious, "上一首", "previous", 88),
        new(RemoteKeyId.MediaPlayPause, "播放 / 暂停", "playPause", 85),
        new(RemoteKeyId.MediaNext, "下一首", "next", 87),
        new(RemoteKeyId.MediaStop, "停止", "stop", 86)
    ];

    public IReadOnlyList<MirrorRemoteKeyItem> SystemKeys { get; }

    public IReadOnlyList<MirrorRemoteKeyItem> MediaKeys { get; }

    public MirrorRemoteKeyItem DpadUpKey { get; }

    public MirrorRemoteKeyItem DpadDownKey { get; }

    public MirrorRemoteKeyItem DpadLeftKey { get; }

    public MirrorRemoteKeyItem DpadRightKey { get; }

    public MirrorRemoteKeyItem DpadCenterKey { get; }

    public bool IsBusy
    {
        get => isBusy;
        private set => SetProperty(ref isBusy, value);
    }

    public bool CanStart
    {
        get => canStart;
        private set => SetProperty(ref canStart, value);
    }

    public bool CanStop
    {
        get => canStop;
        private set
        {
            if (SetProperty(ref canStop, value))
            {
                OnPropertyChanged(nameof(ShowStartButton));
                OnPropertyChanged(nameof(ShowStopButton));
            }
        }
    }

    public bool CanChangeControl
    {
        get => canChangeControl;
        private set => SetProperty(ref canChangeControl, value);
    }

    public bool CanSendRemoteKey
    {
        get => canSendRemoteKey;
        private set => SetProperty(ref canSendRemoteKey, value);
    }

    public bool IsRunning
    {
        get => isRunning;
        private set
        {
            if (SetProperty(ref isRunning, value))
            {
                OnPropertyChanged(nameof(ShowStartButton));
                OnPropertyChanged(nameof(ShowStopButton));
            }
        }
    }

    public bool IsTransitioning
    {
        get => isTransitioning;
        private set => SetProperty(ref isTransitioning, value);
    }

    public bool ControlEnabled
    {
        get => controlEnabled;
        private set
        {
            if (SetProperty(ref controlEnabled, value))
            {
                OnPropertyChanged(nameof(ControlModeText));
                OnPropertyChanged(nameof(ControlActive));
            }
        }
    }

    public string ControlModeText => ControlEnabled ? "可操作" : "仅查看";

    public bool ControlActive => CanInteract;

    public bool FirstFrameReceived
    {
        get => firstFrameReceived;
        private set => SetProperty(ref firstFrameReceived, value);
    }

    public bool OverlayVisible
    {
        get => overlayVisible;
        private set => SetProperty(ref overlayVisible, value);
    }

    public bool LocalNoticeVisible
    {
        get => localNoticeVisible;
        private set => SetProperty(ref localNoticeVisible, value);
    }

    public string TargetText
    {
        get => targetText;
        private set => SetProperty(ref targetText, value);
    }

    public string StatusText
    {
        get => statusText;
        private set => SetProperty(ref statusText, value);
    }

    public string StatusDetail
    {
        get => statusDetail;
        private set => SetProperty(ref statusDetail, value);
    }

    public string PhaseMessage
    {
        get => phaseMessage;
        private set
        {
            if (SetProperty(ref phaseMessage, value))
            {
                OnPropertyChanged(nameof(HasPhaseMessage));
            }
        }
    }

    public string VideoSizeText
    {
        get => videoSizeText;
        private set => SetProperty(ref videoSizeText, value);
    }

    public string OverlayTitle
    {
        get => overlayTitle;
        private set => SetProperty(ref overlayTitle, value);
    }

    public string OverlayMessage
    {
        get => overlayMessage;
        private set => SetProperty(ref overlayMessage, value);
    }

    public string OverlayIcon
    {
        get => overlayIcon;
        private set => SetProperty(ref overlayIcon, value);
    }

    public string ProbeDetail
    {
        get => probeDetail;
        private set => SetProperty(ref probeDetail, value);
    }

    public string RendererStatus
    {
        get => rendererStatus;
        private set => SetProperty(ref rendererStatus, value);
    }

    public string LocalNotice
    {
        get => localNotice;
        private set => SetProperty(ref localNotice, value);
    }

    public Brush StatusBrush
    {
        get => statusBrush;
        private set => SetProperty(ref statusBrush, value);
    }

    public bool ShowStartButton => !IsRunning;

    public bool ShowStopButton => IsRunning;

    public bool HasPhaseMessage => PhaseMessage.Length > 0;

    public bool CanInteract =>
        FirstFrameReceived &&
        session?.Mirror.IsControlActive == true;

    public void SetPresenter(INv12Presenter value)
    {
        if (ReferenceEquals(presenter, value))
        {
            return;
        }

        var previous = presenter;
        if (previous is not null)
        {
            previous.Failed -= Presenter_Failed;
        }

        presenter = value;
        presenter.Failed += Presenter_Failed;
        RecreateFrameQueue();
        previous?.Dispose();
    }

    public void Attach(AppSession appSession)
    {
        if (ReferenceEquals(session, appSession))
        {
            return;
        }

        Detach();
        session = appSession;
        RecreateFrameQueue();
        session.PropertyChanged += Session_PropertyChanged;
        session.Mirror.SnapshotChanged += Mirror_SnapshotChanged;
        session.Mirror.VideoPacketReceived += Mirror_VideoPacketReceived;
        SeedFrameQueue();
        UpdateFromSession();
    }

    public void Detach()
    {
        if (session is not null)
        {
            session.PropertyChanged -= Session_PropertyChanged;
            session.Mirror.SnapshotChanged -= Mirror_SnapshotChanged;
            session.Mirror.VideoPacketReceived -= Mirror_VideoPacketReceived;
        }

        session = null;
        var queue = frameQueue;
        frameQueue = null;
        if (queue is not null)
        {
            queue.ProbeCompleted -= Queue_ProbeCompleted;
            queue.FirstFrame -= Queue_FirstFrame;
            queue.PipelineFailed -= Queue_PipelineFailed;
            _ = queue.DisposeAsync();
        }

        OverlayVisible = true;
        OverlayTitle = "尚未连接画面";
        OverlayMessage = "连接设备后可建立投屏会话。";
        OverlayIcon = "monitor";
        StatusText = "尚未连接画面";
        StatusDetail = "点击连接画面，默认仅查看。";
        TargetText = "尚未连接设备";
        VideoSizeText = "—";
        ProbeDetail = "等待 SPS/PPS 与视频尺寸";
        RendererStatus =
            "Direct3D 11 NV12→RGB 渲染器已接入；等待首帧。";
        LocalNoticeVisible = false;
        LocalNotice = "";
        IsRunning = false;
        IsTransitioning = false;
        CanStart = false;
        CanStop = false;
        CanChangeControl = false;
        CanSendRemoteKey = false;
        FirstFrameReceived = false;
        OnPropertyChanged(nameof(ControlActive));
        decoderError = "";
        ControlEnabled = false;
        StatusBrush = BrushFor("MutedBrush");
    }

    public async Task StartAsync()
    {
        if (session is null)
        {
            return;
        }

        frameQueue?.Reset();
        ProbeDetail = "等待 SPS/PPS 与视频尺寸";
        FirstFrameReceived = false;
        OnPropertyChanged(nameof(ControlActive));
        decoderError = "";
        await session.StartMirrorAsync();
        UpdateFromSession();
    }

    public async Task StopAsync()
    {
        if (session is null)
        {
            return;
        }

        await session.StopMirrorAsync();
        frameQueue?.Reset();
        ProbeDetail = "等待 SPS/PPS 与视频尺寸";
        FirstFrameReceived = false;
        OnPropertyChanged(nameof(ControlActive));
        decoderError = "";
        UpdateFromSession();
    }

    public async Task SetControlEnabledAsync(bool enabled)
    {
        if (session is null || enabled == ControlEnabled)
        {
            return;
        }

        ControlEnabled = enabled;
        frameQueue?.Reset();
        await session.SetMirrorControlEnabledAsync(enabled);
        UpdateFromSession();
    }

    public async Task PressRemoteKeyAsync(RemoteKeyId key)
    {
        if (session is null)
        {
            return;
        }

        await session.PressRemoteKeyAsync(key);
    }

    public bool SendTouch(
        TouchAction action,
        ulong pointerId,
        double x,
        double y,
        double viewWidth,
        double viewHeight)
    {
        if (!CanInteract ||
            session is null ||
            session.Mirror.VideoSize is not { } videoSize)
        {
            return false;
        }

        var view = new VideoSize(
            Math.Max(1, (int)Math.Round(viewWidth)),
            Math.Max(1, (int)Math.Round(viewHeight)));
        var point = ScrcpyGeometry.DevicePoint(
            new ScrcpyPoint(x, y),
            view,
            videoSize,
            clampingToVideo: action != TouchAction.Down);
        if (point is null)
        {
            return false;
        }

        return session.Mirror.SendControl(
            ScrcpyControlProtocol.TouchMessage(
                action,
                pointerId,
                point.Value.X,
                point.Value.Y,
                videoSize.Width,
                videoSize.Height));
    }

    public bool SendScroll(
        double x,
        double y,
        double viewWidth,
        double viewHeight,
        double horizontal,
        double vertical)
    {
        if (!CanInteract ||
            session is null ||
            session.Mirror.VideoSize is not { } videoSize)
        {
            return false;
        }

        var view = new VideoSize(
            Math.Max(1, (int)Math.Round(viewWidth)),
            Math.Max(1, (int)Math.Round(viewHeight)));
        var point = ScrcpyGeometry.DevicePoint(
            new ScrcpyPoint(x, y),
            view,
            videoSize);
        if (point is null)
        {
            return false;
        }

        return session.Mirror.SendControl(
            ScrcpyControlProtocol.ScrollMessage(
                point.Value.X,
                point.Value.Y,
                videoSize.Width,
                videoSize.Height,
                horizontal: Math.Max(-16, Math.Min(16, horizontal)),
                vertical: Math.Max(-16, Math.Min(16, vertical))));
    }

    public bool SendKey(KeyAction action, int keycode)
    {
        if (session?.Mirror.IsControlActive != true)
        {
            return false;
        }

        return session.Mirror.SendControl(
            ScrcpyControlProtocol.KeycodeMessage(action, keycode));
    }

    public bool SendText(string text)
    {
        if (session?.Mirror.IsControlActive != true ||
            string.IsNullOrEmpty(text))
        {
            return false;
        }

        return session.Mirror.SendControl(
            ScrcpyControlProtocol.TextMessage(text));
    }

    public bool SendBack(KeyAction action)
    {
        if (session?.Mirror.IsControlActive != true)
        {
            return false;
        }

        return session.Mirror.SendControl(
            ScrcpyControlProtocol.BackMessage(action));
    }

    public void DismissLocalNotice()
    {
        LocalNoticeVisible = false;
        LocalNotice = "";
    }

    public void Dispose()
    {
        Detach();
    }

    private void RecreateFrameQueue()
    {
        var previousQueue = frameQueue;
        if (previousQueue is not null)
        {
            previousQueue.ProbeCompleted -= Queue_ProbeCompleted;
            previousQueue.FirstFrame -= Queue_FirstFrame;
            previousQueue.PipelineFailed -= Queue_PipelineFailed;
            _ = previousQueue.DisposeAsync();
        }

        var activePresenter = presenter ?? new Nv12FramePresenter(
            new NullNv12PresenterBackend());
        var queue = new MirrorFrameQueue(
            activePresenter,
            new MediaFoundationH264Probe());
        queue.ProbeCompleted += Queue_ProbeCompleted;
        queue.FirstFrame += Queue_FirstFrame;
        queue.PipelineFailed += Queue_PipelineFailed;
        frameQueue = queue;
        RendererStatus = activePresenter.IsReady
            ? $"D3D11 NV12→RGB 渲染器已就绪（{activePresenter.Backend}）"
            : $"D3D11 NV12→RGB 渲染器未就绪（{activePresenter.Backend}）";
    }

    private void SeedFrameQueue()
    {
        if (session is null || frameQueue is null)
        {
            return;
        }

        var cache = session.Mirror.GetCache();
        if (cache.VideoSize is not { } size)
        {
            return;
        }

        if (cache.ConfigPayload is not null)
        {
            frameQueue.Accept(
                new MirrorVideoPacket(
                    cache.ConfigPayload,
                    IsConfig: true,
                    IsKeyFrame: false,
                    PresentationTime: 0),
                size);
        }

        foreach (var packet in cache.GopPackets)
        {
            frameQueue.Accept(packet, size);
        }
    }

    private void Queue_ProbeCompleted(MfProbeResult result)
    {
        Dispatch(() =>
        {
            ProbeDetail = result.Status switch
            {
                MfProbeStatus.Ready =>
                    $"H.264 MFT 探针就绪，{result.OutputSubtype} " +
                    $"{result.OutputWidth}×{result.OutputHeight}",
                MfProbeStatus.Unsupported =>
                    $"H.264 MFT 不可用：{result.Detail}",
                _ => $"H.264 MFT 探测失败：{result.Detail}"
            };
        });
    }

    private void Queue_FirstFrame(Nv12Frame frame)
    {
        var activeSession = session;
        Dispatch(() =>
        {
            if (!ReferenceEquals(session, activeSession))
            {
                return;
            }

            FirstFrameReceived = true;
            decoderError = "";
            RendererStatus = "Direct3D 11 NV12→RGB 已输出首帧";
            OnPropertyChanged(nameof(ControlActive));
            activeSession?.ReportMirrorFirstFrame();
        });
    }

    private void Queue_PipelineFailed(string message)
    {
        Dispatch(() =>
        {
            decoderError = message;
            ProbeDetail = message;
            RendererStatus = message;
        });
    }

    private void Presenter_Failed(string message)
    {
        Dispatch(() =>
        {
            decoderError = message;
            RendererStatus = $"D3D11 渲染失败：{message}";
            OverlayVisible = true;
            OverlayIcon = "warning";
            OverlayTitle = "画面渲染失败";
            OverlayMessage = message;
        });
    }

    private void Session_PropertyChanged(
        object? sender,
        PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppSession.MirrorState)
            or nameof(AppSession.ScreenState)
            or nameof(AppSession.TargetSerial)
            or nameof(AppSession.SelectedSerial)
            or nameof(AppSession.TargetDevice)
            or nameof(AppSession.IsBusy)
            or nameof(AppSession.AdbMissing)
            or nameof(AppSession.ScreenMirrorActive)
            or nameof(AppSession.MirrorControlPreference))
        {
            Dispatch(UpdateFromSession);
        }
    }

    private void Mirror_SnapshotChanged(MirrorSnapshot snapshot)
    {
        Dispatch(UpdateFromSession);
    }

    private void Mirror_VideoPacketReceived(MirrorVideoPacket packet)
    {
        var size = session?.Mirror.VideoSize;
        if (size is not null)
        {
            frameQueue?.Accept(packet, size);
        }
    }

    private void UpdateFromSession()
    {
        if (session is null)
        {
            return;
        }

        var snapshot = session.MirrorState;
        var screenState = session.ScreenState;
        ControlEnabled = snapshot.ControlEnabled;
        IsBusy = session.IsBusy;
        IsRunning = snapshot.Phase is
            MirrorPhase.Starting or
            MirrorPhase.WaitingForVideo or
            MirrorPhase.Streaming or
            MirrorPhase.Stopping;
        IsTransitioning = snapshot.Phase is
            MirrorPhase.Starting or
            MirrorPhase.Stopping;
        CanStart = snapshot.CanStart &&
            !session.IsBusy &&
            !session.AdbMissing &&
            session.TargetSerial is not null;
        CanStop = snapshot.CanStop;
        CanChangeControl = snapshot.CanChangeControlMode &&
            !session.IsBusy;
        CanSendRemoteKey = !session.IsBusy &&
            !session.AdbMissing &&
            session.TargetSerial is not null;
        FirstFrameReceived = snapshot.FirstFrameReceived;
        OnPropertyChanged(nameof(ControlActive));
        StatusText = snapshot.StatusText;
        StatusDetail = snapshot.StatusDetail;
        PhaseMessage = snapshot.PhaseMessage ?? "";
        TargetText = DescribeTarget(session);
        VideoSizeText = snapshot.VideoSize is null
            ? "—"
            : $"{snapshot.VideoSize.Width} × {snapshot.VideoSize.Height}";
        StatusBrush = BrushFor(snapshot.Phase switch
        {
            MirrorPhase.Streaming => "SuccessBrush",
            MirrorPhase.Failed => "DangerBrush",
            MirrorPhase.Starting or
                MirrorPhase.WaitingForVideo or
                MirrorPhase.Stopping => "WarningBrush",
            _ => "MutedBrush"
        });

        var hasDevice = session.Devices.Count > 0;
        var hasTarget = session.TargetSerial is not null;
        var disconnected =
            snapshot.ShowsDisconnectedOverlay ||
            snapshot.Phase == MirrorPhase.Failed ||
            (snapshot.Phase == MirrorPhase.Idle && FirstFrameReceived);

        if (disconnected)
        {
            ShowOverlay("warning", "画面连接已断开", "");
        }
        else if (screenState == DeviceScreenState.Locked)
        {
            ShowOverlay("lock", "屏幕已锁定", "解锁设备后继续显示。");
        }
        else if (screenState == DeviceScreenState.ScreenOff)
        {
            ShowOverlay("moon", "屏幕已熄灭", "点亮设备后继续显示。");
        }
        else if (decoderError.Length > 0)
        {
            ShowOverlay("warning", "画面连接失败", decoderError);
        }
        else if (FirstFrameReceived)
        {
            OverlayVisible = false;
            OverlayTitle = "";
            OverlayMessage = "";
            OverlayIcon = "monitor";
        }
        else if (!hasDevice)
        {
            ShowOverlay(
                "wifiOff",
                "尚无设备",
                "请在连接管理中添加设备。");
        }
        else if (!hasTarget)
        {
            ShowOverlay(
                "monitorOff",
                "设备连接已断开",
                "请检查设备连接。");
        }
        else
        {
            var (title, message) = snapshot.Phase switch
            {
                MirrorPhase.Starting =>
                    ("正在连接画面", "正在准备设备端组件。"),
                MirrorPhase.WaitingForVideo =>
                    ("等待设备画面", "视频通道已就绪。"),
                MirrorPhase.Stopping =>
                    ("正在断开画面", "正在清理投屏会话。"),
                MirrorPhase.Streaming =>
                    ("正在显示画面", "正在解码视频。"),
                MirrorPhase.Failed =>
                    ("画面连接失败", snapshot.PhaseMessage ?? snapshot.StatusText),
                _ => ("等待连接画面", "点击连接画面，默认仅查看。")
            };
            ShowOverlay(
                snapshot.Phase is
                    MirrorPhase.WaitingForVideo or
                    MirrorPhase.Streaming
                    ? "monitorPlay"
                    : "monitor",
                title,
                message);
        }
    }

    private void ShowOverlay(
        string icon,
        string title,
        string message)
    {
        OverlayVisible = true;
        OverlayIcon = icon;
        OverlayTitle = title;
        OverlayMessage = message;
    }

    private void Dispatch(Action action)
    {
        if (dispatcher is null || dispatcher.HasThreadAccess)
        {
            action();
            return;
        }

        dispatcher.TryEnqueue(() => action());
    }

    private static string DescribeTarget(AppSession appSession)
    {
        var device = appSession.TargetDevice;
        if (device is null)
        {
            return "尚未连接设备";
        }

        return appSession.Nicknames.TryGetValue(
                device.Serial,
                out var nickname) &&
            !string.IsNullOrWhiteSpace(nickname)
            ? nickname
            : device.Model ??
              device.Device ??
              device.Product ??
              device.Serial;
    }

    private static Brush BrushFor(string key)
    {
        if (Microsoft.UI.Xaml.Application.Current.Resources[key]
            is Brush brush)
        {
            return brush;
        }

        return new SolidColorBrush(Microsoft.UI.Colors.Gray);
    }
}
