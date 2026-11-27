using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using TXZRemote.App.Controls;
using TXZRemote.App.Pages;
using TXZRemote.App.Services;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Navigation;
using TXZRemote.Media.Mirror;
using Windows.ApplicationModel.DataTransfer;

namespace TXZRemote.App;

public sealed partial class ShellPage : UserControl
{
    private AppSession? session;
    private bool mirrorRunning;
    private bool virtualMicRunning;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? copyFeedbackTimer;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? noticeTimer;

    public ShellPage()
    {
        InitializeComponent();
        Loaded += ShellPage_Loaded;
        _ = LoadAppIconAsync();
    }

    public event EventHandler? RefreshRequested;

    public event EventHandler? OpenMonitorRequested;

    public event EventHandler<SectionId>? SectionChanged;

    public event EventHandler<string>? DeviceSelected;

    public SectionId CurrentSection { get; private set; } = SectionId.Pairing;

    public FrameworkElement TitleBarDragRegion => AppTitleBar;

    public TitleBar AppTitleBarControl => AppTitleBar;

    private async Task LoadAppIconAsync()
    {
        try
        {
            AppTitleIcon.Source = await AppIconSource.LoadAsync();
        }
        catch
        {
        }
    }

    private void RefreshAccelerator_Invoked(
        KeyboardAccelerator sender,
        KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        RefreshRequested?.Invoke(this, EventArgs.Empty);
    }

    private void PairingAccelerator_Invoked(
        KeyboardAccelerator sender,
        KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        NavigateTo(SectionId.Pairing);
    }

    private async void SendAccelerator_Invoked(
        KeyboardAccelerator sender,
        KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (session is not null)
        {
            await session.SendBroadcastAsync();
        }
    }

    private async void RunCommandAccelerator_Invoked(
        KeyboardAccelerator sender,
        KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (session is null)
        {
            return;
        }

        if (CurrentSection == SectionId.Mirror)
        {
            var mirror = session.MirrorState;
            if (mirror.Phase is MirrorPhase.Idle or MirrorPhase.Failed)
            {
                await session.StartMirrorAsync();
            }
            else
            {
                await session.StopMirrorAsync();
            }
        }
        else if (CurrentSection == SectionId.Command)
        {
            await session.RunFreeCommandAsync();
        }
    }

    private void MonitorAccelerator_Invoked(
        KeyboardAccelerator sender,
        KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        OpenMonitorRequested?.Invoke(this, EventArgs.Empty);
    }

    private void ExitAccelerator_Invoked(
        KeyboardAccelerator sender,
        KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        App.Instance.MainWindow?.Close();
    }

    private void MenuRefresh_Click(object sender, RoutedEventArgs e)
    {
        RefreshRequested?.Invoke(this, EventArgs.Empty);
    }

    private void MenuPairing_Click(object sender, RoutedEventArgs e)
    {
        NavigateTo(SectionId.Pairing);
    }

    private async void MenuConnect_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (session?.CanConnect == true)
        {
            await session.ConnectAsync();
        }
    }

    private async void MenuDisconnect_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (session is not null)
        {
            await session.DisconnectAllAsync();
        }
    }

    private async void MenuRestartAdb_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (session is not null)
        {
            await session.RestartAdbAsync();
        }
    }

    private async void MenuStopMirror_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (session is not null)
        {
            await session.StopMirrorAsync();
        }
    }

    private void MenuVirtualMic_Click(object sender, RoutedEventArgs e)
    {
        NavigateTo(SectionId.VirtualMic);
    }

    private async void MenuSend_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (session is not null)
        {
            await session.SendBroadcastAsync();
        }
    }

    private async void MenuRunCommand_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (session is not null)
        {
            await session.RunFreeCommandAsync();
        }
    }

    private void MenuMonitor_Click(object sender, RoutedEventArgs e)
    {
        OpenMonitorRequested?.Invoke(this, EventArgs.Empty);
    }

    private void MenuExit_Click(object sender, RoutedEventArgs e)
    {
        App.Instance.MainWindow?.Close();
    }

    private void MenuUndo_Click(object sender, RoutedEventArgs e)
    {
        FocusedTextBox()?.Undo();
    }

    private void MenuRedo_Click(object sender, RoutedEventArgs e)
    {
        FocusedTextBox()?.Redo();
    }

    private void MenuCut_Click(object sender, RoutedEventArgs e)
    {
        FocusedTextBox()?.CutSelectionToClipboard();
    }

    private void MenuCopy_Click(object sender, RoutedEventArgs e)
    {
        FocusedTextBox()?.CopySelectionToClipboard();
    }

    private void MenuPaste_Click(object sender, RoutedEventArgs e)
    {
        FocusedTextBox()?.PasteFromClipboard();
    }

    private void MenuSelectAll_Click(object sender, RoutedEventArgs e)
    {
        FocusedTextBox()?.SelectAll();
    }

    private TextBox? FocusedTextBox()
    {
        return FocusManager.GetFocusedElement(XamlRoot) as TextBox;
    }

    public void NavigateTo(SectionId section)
    {
        var item = FindNavigationItem(section);
        if (item is not null &&
            !ReferenceEquals(Navigation.SelectedItem, item))
        {
            Navigation.SelectedItem = item;
        }
        else
        {
            ApplyNavigation(section);
        }
    }

    public void AttachSession(AppSession appSession)
    {
        session = appSession;
        ApplyNavigation(CurrentSection);
    }

    public void SetRuntimeStatus(string text)
    {
        if (text.Contains("失败", StringComparison.Ordinal))
        {
            ShowNotice(text);
        }
    }

    public void ShowNotice(string message)
    {
        GlobalNotice.Message = message;
        GlobalNotice.IsOpen = true;
        GlobalNotice.Margin = new Thickness(0, 0, 0, 12);
        noticeTimer ??= CreateNoticeTimer();
        noticeTimer.Stop();
        noticeTimer.Start();
    }

    public void SetBusy(bool busy)
    {
        BusyBadge.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }

    public void SetTargetDevice(AdbDevice? device, string? nickname = null)
    {
        if (device is null)
        {
            TargetDeviceText.Text = "尚未连接设备";
            TargetDeviceText.Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TertiaryBrush"];
            TopTargetIcon.Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TertiaryBrush"];
            CurrentDeviceName.Text = "尚无可用设备";
            CurrentDeviceSerial.Text = "";
            CurrentDeviceSerial.Visibility = Visibility.Collapsed;
            CurrentDeviceHint.Text = "连接后自动选择设备";
            CurrentDeviceHint.Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TertiaryBrush"];
            return;
        }

        var display = string.IsNullOrWhiteSpace(nickname)
            ? device.Model ?? device.Device ?? device.Product ?? device.Serial
            : nickname;
        display = display.Replace("_", " ", StringComparison.Ordinal);
        TargetDeviceText.Text = display;
        TargetDeviceText.Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["MutedBrush"];
        TopTargetIcon.Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["MutedBrush"];
        CurrentDeviceName.Text = display;
        CurrentDeviceSerial.Text = device.Serial;
        CurrentDeviceSerial.Visibility = Visibility.Visible;
        var stateText = DeviceStateText(device.State);
        CurrentDeviceHint.Text = stateText;
        CurrentDeviceHint.Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[
            stateText.Length == 0 ? "TertiaryBrush" : "WarningBrush"];
    }

    public void SetMirroring(bool running)
    {
        SetRuntimeBadges(running, virtualMicRunning);
    }

    public void SetRuntimeBadges(bool mirroring, bool injecting)
    {
        mirrorRunning = mirroring;
        virtualMicRunning = injecting;
        OpenMonitorButton.Visibility = mirroring
            ? Visibility.Visible
            : Visibility.Collapsed;
        NavMirrorBadge.Visibility = mirroring && Navigation.IsPaneOpen
            ? Visibility.Visible
            : Visibility.Collapsed;
        NavVirtualMicBadge.Visibility = injecting && Navigation.IsPaneOpen
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void Navigation_PaneOpened(
        NavigationView sender,
        object args)
    {
        UpdatePaneContentVisibility();
        UpdateRuntimeBadges();
    }

    private void Navigation_PaneClosed(
        NavigationView sender,
        object args)
    {
        UpdatePaneContentVisibility();
        UpdateRuntimeBadges();
    }

    private void AppTitleBar_PaneToggleRequested(
        TitleBar sender,
        object args)
    {
        Navigation.IsPaneOpen = !Navigation.IsPaneOpen;
    }

    private void Navigation_DisplayModeChanged(
        NavigationView sender,
        NavigationViewDisplayModeChangedEventArgs args)
    {
        UpdatePaneContentVisibility();
    }

    private void UpdatePaneContentVisibility()
    {
        var compact = Navigation.DisplayMode ==
            NavigationViewDisplayMode.Compact;
        var minimal = Navigation.DisplayMode ==
            NavigationViewDisplayMode.Minimal;
        var hidePaneDetails = (compact || minimal) && !Navigation.IsPaneOpen;

        PaneBottom.Visibility = hidePaneDetails
            ? Visibility.Collapsed
            : Visibility.Visible;
        UpdateRuntimeBadges();
    }

    private void ShellRoot_SizeChanged(
        object sender,
        SizeChangedEventArgs e)
    {
        var width = e.NewSize.Width;
        var narrow = width < 860;
        var horizontal = narrow ? 16.0 : 20.0;
        PageCanvas.Padding = new Thickness(
            horizontal,
            narrow ? 16.0 : 19.0,
            horizontal,
            narrow ? 16.0 : 20.0);
    }

    private void UpdateRuntimeBadges()
    {
        NavMirrorBadge.Visibility = mirrorRunning && Navigation.IsPaneOpen
            ? Visibility.Visible
            : Visibility.Collapsed;
        NavVirtualMicBadge.Visibility = virtualMicRunning && Navigation.IsPaneOpen
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    public void SetDevices(
        IReadOnlyList<ShellDeviceItem> devices,
        string? selectedSerial)
    {
        DeviceList.ItemsSource = devices;
        DeviceSectionCount.Text = devices.Count.ToString(
            System.Globalization.CultureInfo.InvariantCulture);
        var hasDevices = devices.Count > 0;
        DeviceList.Visibility = hasDevices ? Visibility.Visible : Visibility.Collapsed;
        DeviceEmptyState.Visibility = hasDevices ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShellPage_Loaded(object sender, RoutedEventArgs e)
    {
        UpdatePaneContentVisibility();
        if (Navigation.SelectedItem is null)
        {
            Navigation.SelectedItem = PairingNavButton;
            ApplyNavigation(SectionId.Pairing);
        }
    }

    private void Navigation_SelectionChanged(
        NavigationView sender,
        NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not NavigationViewItem { Tag: string tag } ||
            !Enum.TryParse<SectionId>(tag, ignoreCase: true, out var section))
        {
            return;
        }

        ApplyNavigation(section);
        args.SelectedItemContainer?.StartBringIntoView();
    }

    private void Navigation_ItemInvoked(
        NavigationView sender,
        NavigationViewItemInvokedEventArgs args)
    {
        if (ReferenceEquals(
                args.InvokedItemContainer,
                Navigation.SelectedItem))
        {
            return;
        }

        if (args.InvokedItemContainer is not NavigationViewItem { Tag: string tag } ||
            !Enum.TryParse<SectionId>(tag, ignoreCase: true, out var section))
        {
            return;
        }

        ApplyNavigation(section);
    }

    private void ApplyNavigation(SectionId section)
    {
        if (PageFrame is null)
        {
            return;
        }

        var item = NavigationCatalog.Items.First(entry => entry.Id == section);
        CurrentSection = section;
        var parameter = session is null
            ? (object)section
            : new PageNavigationContext(session, section);
        var pageType = section switch
        {
            SectionId.Pairing => typeof(PairingPage),
            SectionId.Broadcast => typeof(BroadcastPage),
            SectionId.VirtualMic => typeof(VirtualMicPage),
            SectionId.Mirror => typeof(MirrorPage),
            SectionId.Location => typeof(LocationPage),
            SectionId.Command => typeof(CommandPage),
            SectionId.Applications => typeof(ApplicationsPage),
            SectionId.Logs => typeof(LogsPage),
            SectionId.Files => typeof(FilesPage),
            SectionId.Tools => typeof(ToolsPage),
            _ => typeof(PlaceholderPage)
        };
        try
        {
            PageFrame.Navigate(pageType, parameter);
        }
        catch (Exception error)
        {
            ShowNotice($"页面加载失败\n{pageType.Name}\n{error.Message}");
        }

        SectionChanged?.Invoke(this, section);
    }

    private NavigationViewItem? FindNavigationItem(SectionId section)
    {
        var tag = section.ToString();
        return Navigation.MenuItems
            .OfType<NavigationViewItem>()
            .FirstOrDefault(item =>
                string.Equals(item.Tag as string, tag, StringComparison.Ordinal));
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        RefreshRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OpenMonitor_Click(object sender, RoutedEventArgs e)
    {
        OpenMonitorRequested?.Invoke(this, EventArgs.Empty);
    }

    private void GlobalNotice_Closed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        GlobalNotice.Margin = new Thickness(0);
        noticeTimer?.Stop();
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer CreateNoticeTimer()
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(8);
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            GlobalNotice.IsOpen = false;
        };
        return timer;
    }

    private void DeviceList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not ShellDeviceItem item)
        {
            return;
        }

        DeviceSelected?.Invoke(this, item.Serial);
    }

    private async void RenameDevice_Click(object sender, RoutedEventArgs e)
    {
        if (session is null
            || sender is not FrameworkElement { Tag: string serial }
            || string.IsNullOrWhiteSpace(serial))
        {
            return;
        }

        var device = session.Devices.FirstOrDefault(
            item => string.Equals(item.Serial, serial, StringComparison.Ordinal));
        if (device is null)
        {
            return;
        }

        var input = new TextBox
        {
            PlaceholderText = "输入设备名称",
            Text = session.NicknameFor(device) ?? "",
            Style = (Style)Application.Current.Resources["CompactTextBoxStyle"]
        };
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock
        {
            FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)Application.Current.Resources["MonoFontFamily"],
            FontSize = 11,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["MutedBrush"],
            Text = serial,
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(input);

        var dialog = new ContentDialog
        {
            Title = "命名设备",
            Content = panel,
            PrimaryButtonText = "保存",
            SecondaryButtonText = "清除昵称",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        dialog.Opened += (_, _) => input.Focus(FocusState.Programmatic);
        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary)
        {
            session.RenameDevice(serial, input.Text.Trim());
        }
        else if (result == ContentDialogResult.Secondary)
        {
            session.RenameDevice(serial, "");
        }
    }

    private void CopySerial_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string serial }
            || string.IsNullOrWhiteSpace(serial))
        {
            return;
        }

        var data = new DataPackage();
        data.SetText(serial);
        Clipboard.SetContent(data);
        Clipboard.Flush();

        UpdateDeviceItems(item => item with
        {
            IsCopied = string.Equals(item.Serial, serial, StringComparison.Ordinal)
        });
        copyFeedbackTimer?.Stop();
        copyFeedbackTimer = DispatcherQueue.CreateTimer();
        copyFeedbackTimer.Interval = TimeSpan.FromMilliseconds(1200);
        copyFeedbackTimer.IsRepeating = false;
        copyFeedbackTimer.Tick += (_, _) =>
        {
            UpdateDeviceItems(item => item with { IsCopied = false });
            copyFeedbackTimer?.Stop();
            copyFeedbackTimer = null;
        };
        copyFeedbackTimer.Start();
    }

    private void UpdateDeviceItems(Func<ShellDeviceItem, ShellDeviceItem> update)
    {
        if (DeviceList.ItemsSource is not IEnumerable<ShellDeviceItem> items)
        {
            return;
        }

        DeviceList.ItemsSource = items.Select(update).ToArray();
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

    private void PageFrame_Navigated(object sender, Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        DispatcherQueue.TryEnqueue(() => PageScrollViewer.ChangeView(null, 0, null, true));
    }

    private void PageFrame_NavigationFailed(
        object sender,
        Microsoft.UI.Xaml.Navigation.NavigationFailedEventArgs e)
    {
        ShowNotice($"页面加载失败\n{e.SourcePageType.Name}\n{e.Exception.Message}");
    }
}
