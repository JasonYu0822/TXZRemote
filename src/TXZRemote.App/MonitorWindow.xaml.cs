using System.ComponentModel;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using TXZRemote.App.Media;
using TXZRemote.App.Services;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Protocol;
using TXZRemote.Media.Interop;
using TXZRemote.Media.Mirror;
using TXZRemote.Platform.Windows;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.System;
using Windows.UI;

namespace TXZRemote.App;

public sealed partial class MonitorWindow : Window
{
    private readonly AppSession session;
    private readonly Nv12FramePresenter presenter;
    private readonly MirrorFrameQueue frameQueue;
    private bool syncingControl;
    private bool syncingVoice;
    private bool firstFrame;
    private string decoderError = "";
    private bool disposed;
    private uint pointerId;
    private bool pointerActive;

    public MonitorWindow(AppSession appSession)
    {
        session = appSession;
        InitializeComponent();
        Title = "独立查看";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(MonitorDragRegion);
        AppWindow.Resize(new SizeInt32(820, 620));
        WindowSizing.EnforceMinimumSize(
            WinRT.Interop.WindowNative.GetWindowHandle(this),
            640,
            480);

        if (Environment.OSVersion.Version.Build >= 22621 &&
            MicaController.IsSupported())
        {
            try
            {
                SystemBackdrop = new MicaBackdrop();
                WindowRoot.Background = new SolidColorBrush(
                    Color.FromArgb(0, 0, 0, 0));
            }
            catch
            {
            }
        }

        var backend = new D3D11SwapChainNv12Backend(MonitorSurface);
        presenter = new Nv12FramePresenter(backend);
        presenter.Failed += Presenter_Failed;
        frameQueue = new MirrorFrameQueue(
            presenter,
            new MediaFoundationH264Probe());
        frameQueue.ProbeCompleted += Queue_ProbeCompleted;
        frameQueue.FirstFrame += Queue_FirstFrame;
        frameQueue.PipelineFailed += Queue_PipelineFailed;

        session.VideoPacketReceived += Session_VideoPacketReceived;
        session.PropertyChanged += Session_PropertyChanged;
        session.Mirror.SnapshotChanged += Mirror_SnapshotChanged;
        Closed += MonitorWindow_Closed;
        SeedFrames();
        UpdateFromSession();
    }

    private void Session_VideoPacketReceived(
        object? sender,
        MirrorVideoPacket packet)
    {
        if (disposed)
        {
            return;
        }

        var size = session.Mirror.VideoSize;
        if (size is not null)
        {
            frameQueue.Accept(packet, size);
        }
    }

    private void Session_PropertyChanged(
        object? sender,
        PropertyChangedEventArgs e)
    {
        if (e.PropertyName is
            nameof(AppSession.MirrorState)
            or nameof(AppSession.ScreenState)
            or nameof(AppSession.TargetDevice)
            or nameof(AppSession.TargetSerial)
            or nameof(AppSession.Nicknames)
            or nameof(AppSession.VoiceText)
            or nameof(AppSession.CanSendBroadcast)
            or nameof(AppSession.BroadcastBlockingReason))
        {
            Dispatch(UpdateFromSession);
        }
    }

    private void Mirror_SnapshotChanged(MirrorSnapshot snapshot)
    {
        Dispatch(UpdateFromSession);
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        firstFrame = false;
        decoderError = "";
        frameQueue.Reset();
        await session.StartMirrorAsync();
        UpdateFromSession();
    }

    private async void Stop_Click(object sender, RoutedEventArgs e)
    {
        await session.StopMirrorAsync();
        firstFrame = false;
        decoderError = "";
        frameQueue.Reset();
        UpdateFromSession();
    }

    private async void ControlToggle_Toggled(
        object sender,
        RoutedEventArgs e)
    {
        if (syncingControl ||
            sender is not ToggleSwitch toggle ||
            toggle.IsOn == session.Mirror.ControlEnabled)
        {
            return;
        }

        await session.SetMirrorControlEnabledAsync(toggle.IsOn);
        UpdateFromSession();
    }

    private void VoiceInput_TextChanged(
        object sender,
        TextChangedEventArgs e)
    {
        if (!syncingVoice)
        {
            session.SetVoiceText(VoiceInput.Text);
        }
    }

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        await SendCurrentTextAsync();
    }

    private async void VoiceInput_KeyDown(
        object sender,
        KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter)
        {
            return;
        }

        e.Handled = true;
        await SendCurrentTextAsync();
    }

    private async Task SendCurrentTextAsync()
    {
        session.SetVoiceText(VoiceInput.Text);
        if (session.CanSendBroadcast)
        {
            await session.SendBroadcastAsync();
        }
        UpdateFromSession();
    }

    private void Queue_ProbeCompleted(MfProbeResult result)
    {
        if (result.Status != MfProbeStatus.Ready)
        {
            decoderError = result.Detail;
            Dispatch(() => ShowOverlay(
                "warning",
                "解码器不可用",
                result.Detail));
        }
    }

    private void Queue_FirstFrame(Nv12Frame frame)
    {
        Dispatch(() =>
        {
            firstFrame = true;
            decoderError = "";
            session.ReportMirrorFirstFrame();
            UpdateFromSession();
        });
    }

    private void Queue_PipelineFailed(string message)
    {
        decoderError = message;
        Dispatch(() => ShowOverlay(
            "warning",
            "画面解码失败",
            message));
    }

    private void Presenter_Failed(string message)
    {
        decoderError = message;
        Dispatch(() => ShowOverlay(
            "warning",
            "画面渲染失败",
            message));
    }

    private void SeedFrames()
    {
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

    private void UpdateFromSession()
    {
        if (disposed)
        {
            return;
        }

        var mirror = session.MirrorState;
        var running = mirror.Phase is
            MirrorPhase.Starting or
            MirrorPhase.WaitingForVideo or
            MirrorPhase.Streaming or
            MirrorPhase.Stopping;
        var transitioning = mirror.Phase is
            MirrorPhase.Starting or
            MirrorPhase.Stopping;
        var target = session.TargetDevice;
        TargetText.Text = target is null
            ? session.TargetSerial is null
                ? "未选择设备"
                : "所选设备已断开"
            : session.DisplayName(target);
        VideoSizeText.Text = mirror.VideoSize is null
            ? ""
            : $"{mirror.VideoSize.Width} × {mirror.VideoSize.Height}";
        StatusText.Text = mirror.StatusText;
        StatusDetailText.Text = mirror.StatusDetail;
        StatusDetailText.Visibility =
            mirror.StatusDetail.Length > 0 &&
            !string.Equals(
                mirror.StatusDetail,
                mirror.StatusText,
                StringComparison.Ordinal)
                ? Visibility.Visible
                : Visibility.Collapsed;
        StartButton.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
        StartButton.IsEnabled =
            mirror.CanStart &&
            !session.IsBusy &&
            !session.AdbMissing &&
            target is not null;
        StopButton.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        StopButton.IsEnabled = mirror.CanStop;
        TransitionSpinner.IsActive = transitioning;
        TransitionSpinner.Visibility = transitioning
            ? Visibility.Visible
            : Visibility.Collapsed;
        syncingControl = true;
        ControlToggle.IsOn = mirror.ControlEnabled;
        ControlToggle.IsEnabled =
            mirror.CanChangeControlMode &&
            !session.IsBusy;
        syncingControl = false;

        UpdateOverlay(mirror, session.ScreenState);
        UpdateFooter();
        InputHint.Visibility = CanInteract
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private bool CanInteract =>
        firstFrame &&
        session.Mirror.IsControlActive;

    private void MonitorSurface_PointerPressed(
        object sender,
        PointerRoutedEventArgs e)
    {
        if (!CanInteract)
        {
            return;
        }

        MonitorInputHost.Focus(FocusState.Pointer);
        var point = e.GetCurrentPoint(MonitorSurface);
        pointerActive = SendTouch(
            TouchAction.Down,
            e.Pointer.PointerId,
            point.Position.X,
            point.Position.Y);
        if (!pointerActive)
        {
            return;
        }

        pointerId = e.Pointer.PointerId;
        MonitorSurface.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void MonitorSurface_PointerMoved(
        object sender,
        PointerRoutedEventArgs e)
    {
        if (!pointerActive || e.Pointer.PointerId != pointerId)
        {
            return;
        }

        var point = e.GetCurrentPoint(MonitorSurface);
        SendTouch(
            TouchAction.Move,
            pointerId,
            point.Position.X,
            point.Position.Y);
        e.Handled = true;
    }

    private void MonitorSurface_PointerReleased(
        object sender,
        PointerRoutedEventArgs e)
    {
        if (!pointerActive || e.Pointer.PointerId != pointerId)
        {
            return;
        }

        var point = e.GetCurrentPoint(MonitorSurface);
        SendTouch(
            TouchAction.Up,
            pointerId,
            point.Position.X,
            point.Position.Y);
        pointerActive = false;
        MonitorSurface.ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }

    private void MonitorSurface_PointerCanceled(
        object sender,
        PointerRoutedEventArgs e)
    {
        ReleasePointer(e);
    }

    private void MonitorSurface_PointerCaptureLost(
        object sender,
        PointerRoutedEventArgs e)
    {
        if (!pointerActive || e.Pointer.PointerId != pointerId)
        {
            return;
        }

        var point = e.GetCurrentPoint(MonitorSurface);
        SendTouch(
            TouchAction.Up,
            pointerId,
            point.Position.X,
            point.Position.Y);
        pointerActive = false;
    }

    private void MonitorSurface_PointerWheelChanged(
        object sender,
        PointerRoutedEventArgs e)
    {
        if (!CanInteract)
        {
            return;
        }

        var point = e.GetCurrentPoint(MonitorSurface);
        var amount = Math.Max(
            -16,
            Math.Min(
                16,
                point.Properties.MouseWheelDelta / 40.0));
        var horizontal =
            point.Properties.IsHorizontalMouseWheel
                ? amount
                : 0;
        var vertical =
            point.Properties.IsHorizontalMouseWheel
                ? 0
                : amount;
        var size = session.Mirror.VideoSize;
        if (size is null)
        {
            return;
        }

        var mapped = ScrcpyGeometry.DevicePoint(
            new ScrcpyPoint(point.Position.X, point.Position.Y),
            new VideoSize(
                (int)Math.Round(MonitorSurface.ActualWidth),
                (int)Math.Round(MonitorSurface.ActualHeight)),
            size);
        if (mapped is null)
        {
            return;
        }

        session.Mirror.SendControl(
            ScrcpyControlProtocol.ScrollMessage(
                mapped.Value.X,
                mapped.Value.Y,
                size.Width,
                size.Height,
                horizontal: horizontal,
                vertical: vertical));
        e.Handled = true;
    }

    private async void MonitorInputHost_KeyDown(
        object sender,
        KeyRoutedEventArgs e)
    {
        if (!CanInteract)
        {
            return;
        }

        var control = MirrorKeyboard.IsControlDown();
        if (control && e.Key == VirtualKey.V)
        {
            e.Handled = true;
            await PasteClipboardAsync();
            return;
        }

        if (control ||
            MirrorKeyboard.IsAltDown() ||
            MirrorKeyboard.IsWindowsDown())
        {
            return;
        }

        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            SendBack(KeyAction.Down);
            SendBack(KeyAction.Up);
            return;
        }

        if (MirrorKeyboard.TryMapKey(e.Key, out var keycode))
        {
            e.Handled = true;
            if (e.KeyStatus.RepeatCount == 0)
            {
                SendKey(KeyAction.Down, keycode);
            }
        }
    }

    private void MonitorInputHost_KeyUp(
        object sender,
        KeyRoutedEventArgs e)
    {
        if (!CanInteract ||
            !MirrorKeyboard.TryMapKey(e.Key, out var keycode))
        {
            return;
        }

        e.Handled = true;
        SendKey(KeyAction.Up, keycode);
    }

    private void MonitorInputHost_CharacterReceived(
        UIElement sender,
        CharacterReceivedRoutedEventArgs e)
    {
        if (!CanInteract ||
            e.Character < 0x20 ||
            e.Character == 0x7f ||
            char.IsSurrogate((char)e.Character) ||
            MirrorKeyboard.IsControlDown() ||
            MirrorKeyboard.IsAltDown())
        {
            return;
        }

        e.Handled = SendText(char.ConvertFromUtf32(e.Character));
    }

    private async Task PasteClipboardAsync()
    {
        try
        {
            var content = Clipboard.GetContent();
            if (!content.Contains(StandardDataFormats.Text))
            {
                return;
            }

            SendText(await content.GetTextAsync());
        }
        catch
        {
        }
    }

    private bool SendKey(KeyAction action, int keycode) =>
        CanInteract &&
        session.Mirror.SendControl(
            ScrcpyControlProtocol.KeycodeMessage(action, keycode));

    private bool SendText(string text) =>
        CanInteract &&
        !string.IsNullOrEmpty(text) &&
        session.Mirror.SendControl(
            ScrcpyControlProtocol.TextMessage(text));

    private bool SendBack(KeyAction action) =>
        CanInteract &&
        session.Mirror.SendControl(
            ScrcpyControlProtocol.BackMessage(action));

    private bool SendTouch(
        TouchAction action,
        ulong pointer,
        double x,
        double y)
    {
        var size = session.Mirror.VideoSize;
        var view = new VideoSize(
            (int)Math.Round(MonitorSurface.ActualWidth),
            (int)Math.Round(MonitorSurface.ActualHeight));
        if (size is null ||
            view.Width <= 0 ||
            view.Height <= 0)
        {
            return false;
        }

        var mapped = ScrcpyGeometry.DevicePoint(
            new ScrcpyPoint(x, y),
            view,
            size,
            clampingToVideo: action == TouchAction.Move ||
                action == TouchAction.Up);
        if (mapped is null)
        {
            return false;
        }

        session.Mirror.SendControl(
            ScrcpyControlProtocol.TouchMessage(
                action,
                pointer,
                mapped.Value.X,
                mapped.Value.Y,
                size.Width,
                size.Height));
        return true;
    }

    private void ReleasePointer(PointerRoutedEventArgs e)
    {
        if (!pointerActive || e.Pointer.PointerId != pointerId)
        {
            return;
        }

        var point = e.GetCurrentPoint(MonitorSurface);
        SendTouch(
            TouchAction.Up,
            pointerId,
            point.Position.X,
            point.Position.Y);
        pointerActive = false;
        MonitorSurface.ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }

    private void UpdateOverlay(
        MirrorSnapshot mirror,
        DeviceScreenState screenState)
    {
        var hasDevice = session.Devices.Count > 0;
        var hasTarget = session.TargetSerial is not null;
        var disconnected =
            mirror.ShowsDisconnectedOverlay ||
            mirror.Phase == MirrorPhase.Failed ||
            (mirror.Phase == MirrorPhase.Idle && firstFrame);

        if (disconnected)
        {
            ShowOverlay("wifiOff", "画面连接已断开", "");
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
        else if (firstFrame)
        {
            MonitorOverlay.Visibility = Visibility.Collapsed;
        }
        else if (!hasDevice)
        {
            ShowOverlay(
                "wifiOff",
                "尚无设备",
                "请在主窗口的连接管理中添加设备。");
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
            var (title, message) = mirror.Phase switch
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
                    ("画面连接失败", mirror.PhaseMessage ?? mirror.StatusText),
                _ => ("等待连接画面", "可在此连接画面。关闭此窗口不会停止投屏。")
            };
            ShowOverlay(
                mirror.Phase is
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
        OverlayIcon.Icon = icon;
        OverlayTitle.Text = title;
        OverlayMessage.Text = message;
        MonitorOverlay.Visibility = Visibility.Visible;
    }

    private void UpdateFooter()
    {
        if (VoiceInput.FocusState == FocusState.Unfocused &&
            VoiceInput.Text != session.VoiceText)
        {
            syncingVoice = true;
            VoiceInput.Text = session.VoiceText;
            syncingVoice = false;
        }

        SendButton.IsEnabled = session.CanSendBroadcast;
        var reason = session.BroadcastBlockingReason;
        FooterHint.Text = reason;
        FooterHint.Visibility = reason.Length > 0
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void MonitorWindow_Closed(
        object sender,
        WindowEventArgs args)
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        session.VideoPacketReceived -= Session_VideoPacketReceived;
        session.PropertyChanged -= Session_PropertyChanged;
        session.Mirror.SnapshotChanged -= Mirror_SnapshotChanged;
        frameQueue.ProbeCompleted -= Queue_ProbeCompleted;
        frameQueue.FirstFrame -= Queue_FirstFrame;
        frameQueue.PipelineFailed -= Queue_PipelineFailed;
        presenter.Failed -= Presenter_Failed;
        _ = frameQueue.DisposeAsync();
    }

    private void Dispatch(Action action)
    {
        if (DispatcherQueue.HasThreadAccess)
        {
            action();
        }
        else
        {
            DispatcherQueue.TryEnqueue(() => action());
        }
    }
}
