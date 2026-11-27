using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using TXZRemote.App.Services;
using TXZRemote.Core.Devices;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Lifecycle;
using TXZRemote.Platform.Windows;
using Windows.Graphics;

namespace TXZRemote.App;

public sealed partial class MainWindow : Window
{
    private AppSession? session;
    private bool allowClose;
    private bool cleanupStarted;
    private bool closePromptOpen;
    private bool switchingDevice;
    private MonitorWindow? monitorWindow;

    public MainWindow()
    {
        InitializeComponent();
        Title = "同行者设备测试助手";
        ApplySystemTheme();
        AppWindow.TitleBar.ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption =
            Microsoft.UI.Windowing.TitleBarHeightOption.Tall;
        Shell.AppTitleBarControl.Height = AppWindow.TitleBar.Height;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(Shell.TitleBarDragRegion);
        AppWindow.Resize(new SizeInt32(1120, 760));
        WindowSizing.EnforceMinimumSize(
            WinRT.Interop.WindowNative.GetWindowHandle(this),
            860,
            660);
        AppWindow.Closing += AppWindow_Closing;
        Closed += MainWindow_Closed;

        if (Environment.OSVersion.Version.Build >= 22621 && MicaController.IsSupported())
        {
            try
            {
                SystemBackdrop = new MicaBackdrop();
                WindowRoot.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));
                return;
            }
            catch
            {
            }
        }

        WindowRoot.Background = (Brush)Application.Current.Resources["PageBrush"];
    }

    private void ApplySystemTheme()
    {
        var theme = IsSystemLightTheme() ? ElementTheme.Light : ElementTheme.Dark;
        if (WindowRoot is FrameworkElement root)
        {
            root.RequestedTheme = theme;
        }
        Shell.RequestedTheme = theme;
        Shell.AppTitleBarControl.RequestedTheme = theme;
    }

    private static bool IsSystemLightTheme()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int value)
            {
                return value != 0;
            }
        }
        catch
        {
        }

        return true;
    }

    public void SetRuntimeStatus(string text)
    {
        Shell.SetRuntimeStatus(text);
    }

    public void SetApplicationIcon(string path)
    {
        if (File.Exists(path))
        {
            AppWindow.SetIcon(path);
        }
    }

    public void AttachSession(AppSession appSession)
    {
        session = appSession;
        Shell.AttachSession(appSession);
        Shell.RefreshRequested += Shell_RefreshRequested;
        Shell.SectionChanged += Shell_SectionChanged;
        Shell.DeviceSelected += Shell_DeviceSelected;
        Shell.OpenMonitorRequested += Shell_OpenMonitorRequested;
        session.PropertyChanged += Session_PropertyChanged;
        session.TargetChanged += Session_TargetChanged;
        session.Devices.CollectionChanged += Devices_CollectionChanged;
        UpdateSessionBindings();
    }

    private void Shell_RefreshRequested(object? sender, EventArgs e)
    {
        if (session is not null)
        {
            _ = session.RefreshDevicesAsync();
        }
    }

    private void Shell_SectionChanged(object? sender, SectionId e)
    {
    }

    private async void Shell_DeviceSelected(object? sender, string serial)
    {
        if (session is null || switchingDevice)
        {
            return;
        }

        var device = session.Devices.FirstOrDefault(
            item => string.Equals(item.Serial, serial, StringComparison.Ordinal));
        if (device is not null)
        {
            if (string.Equals(
                    session.SelectedSerial,
                    device.Serial,
                    StringComparison.Ordinal))
            {
                return;
            }

            if (session.VirtualMicActive)
            {
                await ShowBlockedDeviceSwitchAsync(
                    "请先停止语音注入，再切换设备。");
                return;
            }

            var location = session.MockLocationState;
            if (location.CleanupPending)
            {
                await ShowBlockedDeviceSwitchAsync(
                    "定位设置尚未恢复，请在位置模拟中重试恢复。");
                return;
            }
            if (location.Active)
            {
                await ShowBlockedDeviceSwitchAsync(
                    "请先在位置模拟中停止定位，再切换设备。");
                return;
            }

            if (IsMirrorRunning(session.MirrorState.Phase))
            {
                var dialog = new ContentDialog
                {
                    Title = "切换设备",
                    Content = "切换设备将停止当前投屏，并关闭独立查看窗口。",
                    PrimaryButtonText = "确认",
                    CloseButtonText = "取消",
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = Shell.XamlRoot
                };
                if (await dialog.ShowAsync() != ContentDialogResult.Primary)
                {
                    return;
                }

                switchingDevice = true;
                try
                {
                    CloseMonitorWindow();
                    using var timeout = new CancellationTokenSource(
                        TimeSpan.FromSeconds(15));
                    await session.StopMirrorAsync(timeout.Token);
                }
                catch (OperationCanceledException)
                {
                    Shell.ShowNotice("停止投屏超时，未切换设备。");
                    return;
                }
                catch (Exception error)
                {
                    Shell.ShowNotice($"停止投屏失败\n{error.Message}");
                    return;
                }
                finally
                {
                    switchingDevice = false;
                }
            }

            session.SelectDevice(device);
        }
    }

    private void Shell_OpenMonitorRequested(object? sender, EventArgs e)
    {
        OpenMonitorWindow();
    }

    private async Task ShowBlockedDeviceSwitchAsync(string message)
    {
        var dialog = new ContentDialog
        {
            Title = "无法切换设备",
            Content = message,
            PrimaryButtonText = "好",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Shell.XamlRoot
        };
        await dialog.ShowAsync();
    }

    public bool OpenMonitorWindow()
    {
        if (session is null)
        {
            return false;
        }

        if (monitorWindow is not null)
        {
            if (monitorWindow.AppWindow.Presenter is OverlappedPresenter presenter &&
                presenter.State == OverlappedPresenterState.Minimized)
            {
                presenter.Restore();
            }

            monitorWindow.Activate();
            return true;
        }

        monitorWindow = new MonitorWindow(session);
        monitorWindow.Closed += MonitorWindow_Closed;
        monitorWindow.Activate();
        return true;
    }

    private void MonitorWindow_Closed(object sender, WindowEventArgs args)
    {
        if (monitorWindow is not null)
        {
            monitorWindow.Closed -= MonitorWindow_Closed;
        }

        monitorWindow = null;
    }

    private void CloseMonitorWindow()
    {
        var monitor = monitorWindow;
        monitorWindow = null;
        if (monitor is not null)
        {
            monitor.Closed -= MonitorWindow_Closed;
            monitor.Close();
        }
    }

    private void Session_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppSession.IsBusy)
            or nameof(AppSession.TargetDevice)
            or nameof(AppSession.TargetSerial)
            or nameof(AppSession.Nicknames)
            or nameof(AppSession.MirrorState)
            or nameof(AppSession.VirtualMicState))
        {
            UpdateSessionBindings();
            UpdateDeviceList();
        }
    }

    private void Session_TargetChanged(object? sender, EventArgs e)
    {
        UpdateSessionBindings();
    }

    private void UpdateSessionBindings()
    {
        if (session is null)
        {
            return;
        }

        Shell.SetBusy(session.IsBusy);
        Shell.SetTargetDevice(
            session.TargetDevice,
            session.TargetDevice is null ? null : session.NicknameFor(session.TargetDevice));
        var mirrorRunning = session.MirrorState.Phase is
            TXZRemote.Media.Mirror.MirrorPhase.Starting or
            TXZRemote.Media.Mirror.MirrorPhase.WaitingForVideo or
            TXZRemote.Media.Mirror.MirrorPhase.Streaming or
            TXZRemote.Media.Mirror.MirrorPhase.Stopping;
        var injecting =
            session.VirtualMicState.Phase ==
            TXZRemote.Media.VirtualMic.VirtualMicPhase.Streaming;
        Shell.SetRuntimeBadges(mirrorRunning, injecting);
        UpdateDeviceList();
    }

    private void Devices_CollectionChanged(
        object? sender,
        System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        UpdateDeviceList();
    }

    private void UpdateDeviceList()
    {
        if (session is null)
        {
            return;
        }

        var selectedSerial = session.SelectedSerial ?? session.TargetSerial;
        var items = session.Devices.Select(device => new ShellDeviceItem(
            device.Serial,
            session.DisplayName(device),
            DeviceStateText(device.State),
            AdbDeviceModel.IsWireless(device),
            AdbDeviceModel.IsOnline(device),
            string.Equals(device.Serial, selectedSerial, StringComparison.Ordinal),
            false))
            .ToArray();
        Shell.SetDevices(items, selectedSerial);
    }

    private static string DeviceStateText(string state)
    {
        return state switch
        {
            "device" => "",
            "unauthorized" => "请在设备上允许调试",
            "offline" => "连接离线，请重新连接",
            "connecting" => "正在连接",
            "authorizing" => "等待授权",
            _ => $"状态 {(string.IsNullOrEmpty(state) ? "为空" : state)}"
        };
    }

    private async void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (allowClose)
        {
            return;
        }

        args.Cancel = true;
        if (cleanupStarted || closePromptOpen)
        {
            return;
        }

        closePromptOpen = true;
        try
        {
            var mirroring =
                session is not null &&
                IsMirrorRunning(session.MirrorState.Phase);
            if (mirroring || monitorWindow is not null)
            {
                var dialog = new ContentDialog
                {
                    Title = "退出应用",
                    Content = mirroring
                        ? "退出将停止设备投屏并清理会话，独立查看窗口也会关闭。"
                        : "退出将同时关闭独立查看窗口。",
                    PrimaryButtonText = "退出",
                    CloseButtonText = "取消",
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = Shell.XamlRoot
                };
                if (await dialog.ShowAsync() != ContentDialogResult.Primary)
                {
                    return;
                }
            }

            cleanupStarted = true;
            CloseMonitorWindow();
            var participants = new List<IShutdownParticipant>();
            if (session is not null)
            {
                participants.Add(session);
            }

            var coordinator = new ShutdownCoordinator(participants);
            await coordinator.RunAsync(TimeSpan.FromSeconds(8));
            allowClose = true;
            Close();
        }
        finally
        {
            closePromptOpen = false;
            if (cleanupStarted && !allowClose)
            {
                allowClose = true;
                Close();
            }
        }
    }

    private static bool IsMirrorRunning(TXZRemote.Media.Mirror.MirrorPhase phase)
    {
        return phase is
            TXZRemote.Media.Mirror.MirrorPhase.Starting or
            TXZRemote.Media.Mirror.MirrorPhase.WaitingForVideo or
            TXZRemote.Media.Mirror.MirrorPhase.Streaming or
            TXZRemote.Media.Mirror.MirrorPhase.Stopping;
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        Application.Current.Exit();
    }
}
